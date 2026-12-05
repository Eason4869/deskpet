using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// The published app checks and downloads through its real update client. The handler
// supplies staged release metadata and bytes at the exact official URLs the client validates.
class LegacyWindowsCompatibilitySmoke
{
    const string Repository = "https://github.com/Eason4869/deskpet";
    const string ApiRepository = "https://api.github.com/repos/Eason4869/deskpet";
    const string AppName = "桌面伙伴.exe";
    const string WorkerName = "DeskPet.Update.exe";

    sealed class Asset
    {
        internal readonly string Path, Name, Url, Digest, Version;
        internal readonly long Size;
        internal bool IsPreview { get { return Version.Contains("-dev."); } }

        internal Asset(string path, string version)
        {
            Path = path;
            Name = System.IO.Path.GetFileName(path);
            Version = version;
            Url = Repository + "/releases/download/v" + Version + "/" + Name;
            Digest = Hash(path);
            Size = new FileInfo(path).Length;
        }

        internal object Metadata()
        {
            return new { name = Name, browser_download_url = Url, size = Size, digest = "sha256:" + Digest };
        }
    }

    sealed class Fixture : HttpMessageHandler
    {
        readonly string feed, reference;
        readonly Asset expected;
        internal int FeedRequests, TagRequests, Downloads;

        internal Fixture(Asset[] assets, Asset expected, string commit)
        {
            this.expected = expected;
            var json = new JavaScriptSerializer();
            var metadata = Array.ConvertAll(assets, asset => asset.Metadata());
            feed = json.Serialize(new[] { new {
                draft = false, prerelease = expected.IsPreview, tag_name = "v" + expected.Version,
                html_url = Repository + "/releases/tag/v" + expected.Version, assets = metadata
            } });
            reference = json.Serialize(new { @object = new { type = "commit", sha = commit } });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var url = request.RequestUri.AbsoluteUri;
            HttpContent content;
            if (url == ApiRepository + "/releases?per_page=100&page=1")
            {
                FeedRequests++;
                content = new StringContent(feed);
            }
            else if (url == ApiRepository + "/git/ref/tags/v" + expected.Version)
            {
                TagRequests++;
                content = new StringContent(reference);
            }
            else if (url == expected.Url)
            {
                Downloads++;
                content = new StreamContent(File.OpenRead(expected.Path));
                content.Headers.ContentLength = expected.Size;
            }
            else
            {
                Console.Error.WriteLine("Unexpected local fixture request: " + url);
                throw new InvalidOperationException("Unexpected local fixture request: " + url);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    static string Hash(string path)
    {
        using (var input = File.OpenRead(path))
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    static string BuildId(string path)
    {
        return FileVersionInfo.GetVersionInfo(path).ProductVersion;
    }

    static object Await(object value)
    {
        var task = (Task)value;
        task.GetAwaiter().GetResult();
        return task.GetType().GetProperty("Result").GetValue(task, null);
    }

    static object Field(object instance, string name)
    {
        return instance.GetType().GetField(name).GetValue(instance);
    }

    static object CheckAndDownload(Assembly app, Asset[] assets, Asset expected, string commit,
        string version, string work, bool portable, out string downloaded)
    {
        var type = app.GetType("Dafeiyu.GitHubUpdates", true);
        var channel = app.GetType("Dafeiyu.UpdateChannel", true);
        var constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
            new[] { typeof(Uri), typeof(HttpMessageHandler) }, null);
        var fixture = new Fixture(assets, expected, commit);
        var check = type.GetMethod("CheckAsync", new[] { typeof(string), typeof(bool), typeof(string),
            typeof(bool), channel, typeof(CancellationToken) });
        var download = type.GetMethod("DownloadAsync", new[] { check.ReturnType.GetGenericArguments()[0],
            typeof(string), typeof(bool), typeof(string), typeof(IProgress<double>), typeof(CancellationToken) });

        using (var feed = (IDisposable)constructor.Invoke(new object[] { new Uri("https://api.github.com/"), fixture }))
        {
            string channelName = expected.IsPreview || version.Contains("-dev.") ? "Preview" : "Stable";
            var release = Await(check.Invoke(feed, new object[] { Repository, false, "", portable,
                Enum.Parse(channel, channelName), CancellationToken.None }));
            var isNewer = release.GetType().GetMethod("IsNewerThan", new[] { typeof(string) });
            Require((bool)isNewer.Invoke(release, new object[] { version }), "Published client did not offer the upgrade on " + channelName + ".");
            Require((string)Field(release, "VersionTag") == "v" + expected.Version
                && (string)Field(release, "AssetName") == expected.Name
                && (string)Field(release, "AssetUrl") == expected.Url
                && (string)Field(release, "Digest") == "sha256:" + expected.Digest
                && (long)Field(release, "Size") == expected.Size
                && (string)Field(release, "CommitSha") == commit
                && (string)Field(release, "TargetAssemblyVersion") == expected.Version.Split('-')[0] + ".0",
                "Published client chose the wrong asset or release identity.");

            downloaded = (string)Await(download.Invoke(feed,
                new object[] { release, work, false, "", null, CancellationToken.None }));
            Require(Path.GetFileName(downloaded) == expected.Name && Hash(downloaded) == expected.Digest,
                "Published client downloaded unexpected bytes.");
            Require(fixture.FeedRequests == 1 && fixture.TagRequests == 1 && fixture.Downloads == 1,
                "Published client did not make one release, tag, and selected asset request.");
            return release;
        }
    }

    static void Apply(Assembly app, string originalWorker, object release, string install,
        string work, string package, string version, bool portable)
    {
        var appEngine = app.GetType("Dafeiyu.UpdateInstall", true);
        var jobType = app.GetType("Dafeiyu.UpdateJob", true);
        var job = Activator.CreateInstance(jobType);
        var oldApp = Path.Combine(install, AppName);
        string targetVersion = ((string)Field(release, "VersionTag")).Substring(1);
        // Match the published coordinator's protocol-2 handoff, including the preview series identity.
        var values = new Dictionary<string, object> {
            { "InstallationDirectory", install }, { "WorkDirectory", work }, { "PackagePath", package },
            { "Mode", portable ? "portable" : "installed" }, { "InstalledVersion", version },
            { "TargetVersion", targetVersion },
            { "Size", Field(release, "Size") }, { "Digest", ((string)Field(release, "Digest")).Substring(7) },
            { "AssetUrl", Field(release, "AssetUrl") }, { "ProtocolVersion", 2 },
            { "InstalledAssemblyVersion", AssemblyName.GetAssemblyName(oldApp).Version.ToString() },
            { "InstalledBuildId", BuildId(oldApp) }, { "TargetAssemblyVersion", Field(release, "TargetAssemblyVersion") },
            { "TargetBuildId", targetVersion + "+" + (string)Field(release, "CommitSha") }
        };
        foreach (var value in values)
            jobType.GetField(value.Key).SetValue(job, value.Value);

        var handoff = Path.Combine(work, "job.json");
        appEngine.GetMethod("Validate").Invoke(null, new[] { job });
        appEngine.GetMethod("CheckWorker").Invoke(null, new[] { job, originalWorker });
        appEngine.GetMethod("Write").MakeGenericMethod(jobType).Invoke(null, new[] { handoff, job });

        // Use the genuine worker's deserializer and application engine in the harness so
        // applying the real payload does not launch the pet or load the runner's user profile.
        var worker = Assembly.LoadFile(originalWorker);
        var workerEngine = worker.GetType("Dafeiyu.UpdateInstall", true);
        var workerJob = workerEngine.GetMethod("Read").MakeGenericMethod(worker.GetType("Dafeiyu.UpdateJob", true))
            .Invoke(null, new object[] { handoff });
        workerEngine.GetMethod("CheckInstalled").Invoke(null, new[] { workerJob });
        if (portable)
            workerEngine.GetMethod("ApplyPortable").Invoke(null, new[] { workerJob, null });
        else
            workerEngine.GetMethod("ApplyInstaller").Invoke(null, new[] { workerJob });
    }

    static int Main(string[] args)
    {
        try
        {
            string version = args[0], targetVersion = args[1], install = args[2], original = args[3], target = args[4];
            string mode = args[5];
            bool portable = mode == "portable";
            var assets = new[] { new Asset(args[6], targetVersion), new Asset(args[7], targetVersion),
                new Asset(args[8], targetVersion) };
            Asset expected = portable ? assets[0] : assets[1];
            string originalApp = Path.Combine(original, AppName), originalWorker = Path.Combine(original, WorkerName);
            string oldAppHash = Hash(originalApp), oldWorkerHash = Hash(originalWorker);
            string targetApp = Path.Combine(target, AppName), targetWorker = Path.Combine(target, WorkerName);
            string targetBuild = BuildId(targetApp);
            Require(Regex.IsMatch(targetBuild ?? "", @"\A" + Regex.Escape(targetVersion) + @"\+[a-f0-9]{40}\z")
                && BuildId(targetWorker) == targetBuild, "Staged app and worker need the same complete build identity.");
            string sourceBuild = BuildId(originalApp);
            Require(Regex.IsMatch(sourceBuild ?? "", @"\A" + Regex.Escape(version) + @"\+[a-f0-9]{40}\z")
                && BuildId(originalWorker) == sourceBuild, "Published source app and worker have the wrong release identity.");
            Require(Hash(Path.Combine(install, AppName)) == oldAppHash
                && Hash(Path.Combine(install, WorkerName)) == oldWorkerHash,
                "Source installation does not match the pinned ZIP's published binaries.");

            var app = Assembly.LoadFile(originalApp);
            var engine = app.GetType("Dafeiyu.UpdateInstall", true);
            Require((bool)engine.GetMethod("IsInstalledDirectory").Invoke(null, new object[] { install }) == !portable,
                "Published app detected the wrong installation mode.");

            string data = Path.Combine(install, "data"), work = Path.Combine(data, "updates", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var sentinels = new Dictionary<string, string>();
            foreach (var entry in new[] {
                new KeyValuePair<string, string>("settings.json", "{\"skinId\":\"e-bao\",\"autoUpdate\":false}"),
                new KeyValuePair<string, string>("holiday-state.json", "{\"fixture\":\"owned outfit\"}"),
                new KeyValuePair<string, string>("history/keep.history", "private conversation"),
                new KeyValuePair<string, string>("skins/personal/pet.json", "{\"fixture\":\"custom skin\"}")
            })
            {
                string path = Path.Combine(data, entry.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, entry.Value);
                sentinels.Add(path, Hash(path));
            }

            string downloaded;
            var release = CheckAndDownload(app, assets, expected, targetBuild.Substring(targetVersion.Length + 1),
                version, work, portable, out downloaded);
            Console.WriteLine("PASS v" + version + " " + mode + " selected " + expected.Name
                + " and verified " + expected.Size + " bytes against SHA-256.");
            Apply(app, originalWorker, release, install, work, downloaded, version, portable);

            if (portable)
            {
                // The portable and installed packages can carry different build variants.
                Require(Hash(Path.Combine(install, AppName)) == Hash(targetApp)
                    && Hash(Path.Combine(install, WorkerName)) == Hash(targetWorker),
                    "Portable application or worker differs from the staged update ZIP.");
            }
            else
            {
                Require(BuildId(Path.Combine(install, AppName)) == targetBuild
                    && BuildId(Path.Combine(install, WorkerName)) == targetBuild,
                    "Installed application and worker did not reach the staged release identity.");
                Require((bool)engine.GetMethod("IsInstalledDirectory").Invoke(null, new object[] { install }),
                    "Upgrade did not retain the installed registration.");
            }
            string backup = Path.Combine(work, portable ? "backup" : "installer-backup");
            Require(Hash(Path.Combine(backup, AppName)) == oldAppHash
                && Hash(Path.Combine(backup, WorkerName)) == oldWorkerHash,
                "Worker did not retain a byte-identical backup of the original runtime.");
            foreach (var sentinel in sentinels)
                Require(Hash(sentinel.Key) == sentinel.Value, "Update changed user data: " + sentinel.Key);
            Console.WriteLine("PASS v" + version + " " + mode + " worker applied v" + targetVersion
                + "; runtime backup and settings, wardrobe, history, and skin bytes were preserved.");
            return 0;
        }
        catch (Exception error)
        {
            while (error is TargetInvocationException && error.InnerException != null)
                error = error.InnerException;
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
