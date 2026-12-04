using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace Dafeiyu
{
    internal sealed class VerifiedCodexRuntime : IDisposable
    {
        readonly FileStream image;
        internal string Path { get { return image.Name; } }
        internal VerifiedCodexRuntime(FileStream image) { this.image = image; }
        public void Dispose() { image.Dispose(); }
    }

    internal static class CodexRuntimeLocator
    {
        const string Publisher = "OpenAI OpCo, LLC";
        const string PackageFamily = "OpenAI.Codex_2p2nqsd0c76g0";
        const int InsufficientBuffer = 122;
        static readonly Version MinimumVersion = new Version(0, 171, 0);

        internal static VerifiedCodexRuntime FindVerified()
        {
#if PORTABLE
            if (OperatingSystem.IsMacOS()) return FindMacRuntime();
#endif
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            var packaged = new HashSet<string>(InstalledPackageRoots().Select(root =>
                Path.Combine(root, "app", "resources", "codex.exe")), StringComparer.OrdinalIgnoreCase);
            foreach (var path in Candidates(packaged).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                FileStream image = null;
                try
                {
                    if (!File.Exists(path)) continue;
                    // Windows can mount a Store package at a reparse point. Only the OS-registered
                    // package path receives this exception; all candidates still require signature verification.
                    if (!packaged.Contains(path)) AgentInstructions.RejectLinks(path);
                    image = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (!HasTrustedPublisher(image) || !HasCompatibleVersion(image.Name)) continue;
                    var verified = new VerifiedCodexRuntime(image);
                    image = null; // The caller holds the write/delete exclusion through CreateProcess.
                    return verified;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (CryptographicException) { }
                catch (SecurityException) { }
                catch (Win32Exception) { }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                finally { if (image != null) image.Dispose(); }
            }
            return null;
        }

#if PORTABLE
        static VerifiedCodexRuntime FindMacRuntime()
        {
            var candidates = new List<string> {
                "/Applications/Codex.app/Contents/Resources/codex",
                "/Applications/Codex.app/Contents/Resources/CodexCLI.app/Contents/MacOS/codex",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Applications/Codex.app/Contents/Resources/codex")
            };
            foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
                if (Path.IsPathFullyQualified(directory)) candidates.Add(Path.Combine(directory,"codex"));
            foreach (var candidate in candidates.Distinct(StringComparer.Ordinal))
            {
                FileStream image = null;
                try
                {
                    var file=new FileInfo(candidate);
                    if (!file.Exists) continue;
                    var resolved=file.ResolveLinkTarget(true);
                    string path=resolved==null?file.FullName:resolved.FullName;
                    image=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                    var start=new ProcessStartInfo("/usr/bin/codesign") { UseShellExecute=false,
                        RedirectStandardOutput=true,RedirectStandardError=true };
                    foreach (string argument in new[] { "--verify","--strict","-R=anchor apple generic and certificate leaf[subject.OU] = \"2DC432GLL2\"",path })
                        start.ArgumentList.Add(argument);
                    using (var check=Process.Start(start))
                    {
                        if (check==null) continue;
                        var stdout=check.StandardOutput.ReadToEndAsync();
                        var stderr=check.StandardError.ReadToEndAsync();
                        if (!check.WaitForExit(5000)) { check.Kill(); continue; }
                        if (check.ExitCode!=0 || !HasCompatibleVersion(path)) continue;
                    }
                    var verified=new VerifiedCodexRuntime(image);
                    image=null;
                    return verified;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (Win32Exception) { }
                finally { if (image!=null) image.Dispose(); }
            }
            return null;
        }
#endif

        static IEnumerable<string> Candidates(IEnumerable<string> packaged)
        {
            yield return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runtime", "codex", "codex.exe");
            foreach (var path in packaged) yield return path;
            foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                string directory = entry.Trim().Trim('"');
                if (directory.Length >= 3 && Char.IsLetter(directory[0]) && directory[1] == ':' && directory[2] == '\\' &&
                    directory.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                    yield return Path.Combine(directory, "codex.exe");
            }
        }

        static List<string> InstalledPackageRoots()
        {
            var roots = new List<string>();
            int count = 0, characters = 0;
            try
            {
                if (GetPackagesByPackageFamily(PackageFamily, ref count, null, ref characters, IntPtr.Zero) != InsufficientBuffer ||
                    count < 1 || count > 128 || characters < 1 || characters > 65536) return roots;
                var names = new IntPtr[count];
                var buffer = Marshal.AllocHGlobal(characters * sizeof(char));
                try
                {
                    if (GetPackagesByPackageFamily(PackageFamily, ref count, names, ref characters, buffer) != 0) return roots;
                    foreach (var pointer in names.Take(count))
                    {
                        int length = 0;
                        string name = Marshal.PtrToStringUni(pointer);
                        if (GetPackagePathByFullName(name, ref length, null) != InsufficientBuffer || length < 1 || length > 32768) continue;
                        var directory = new StringBuilder(length);
                        if (GetPackagePathByFullName(name, ref length, directory) == 0) roots.Add(directory.ToString());
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            catch (EntryPointNotFoundException) { } // Windows without the package API can still use a local CLI.
            return roots;
        }

        static bool HasTrustedPublisher(FileStream image)
        {
            var file = new TrustFile { Size = Marshal.SizeOf(typeof(TrustFile)), Handle = image.SafeFileHandle.DangerousGetHandle() };
            file.Name = Marshal.StringToCoTaskMemUni(image.Name);
            try
            {
                var data = new TrustData { Size = Marshal.SizeOf(typeof(TrustData)), UiChoice = 2, UnionChoice = 1,
                    ProviderFlags = 0x1000 /* WTD_CACHE_ONLY_URL_RETRIEVAL */ };
                data.File = Marshal.AllocHGlobal(file.Size);
                try
                {
                    Marshal.StructureToPtr(file, data.File, false);
                    var policy = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
                    if (WinVerifyTrust(new IntPtr(-1), ref policy, ref data) != 0) return false;
                }
                finally { Marshal.FreeHGlobal(data.File); }
            }
            finally { Marshal.FreeCoTaskMem(file.Name); }

            using (var signature = X509Certificate.CreateFromSignedFile(image.Name))
            using (var signer = new X509Certificate2(signature))
            {
                var fields = signer.SubjectName.Decode(X500DistinguishedNameFlags.UseNewLines |
                    X500DistinguishedNameFlags.DoNotUseQuotes).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                return fields.Contains("CN=" + Publisher, StringComparer.Ordinal) &&
                    fields.Contains("O=" + Publisher, StringComparer.Ordinal);
            }
        }

        static bool HasCompatibleVersion(string path)
        {
            var start = new ProcessStartInfo(path, "--version")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(path),
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.EnvironmentVariables.Clear();
            foreach (var name in new[] { "SystemRoot", "WINDIR", "TEMP", "TMP", "USERPROFILE", "LOCALAPPDATA" })
            {
                string value = Environment.GetEnvironmentVariable(name);
                if (!String.IsNullOrEmpty(value)) start.EnvironmentVariables[name] = value;
            }
            start.EnvironmentVariables["CODEX_HOME"] = Path.Combine(Path.GetTempPath(), "DeskPet-Codex-Version");
            using (var process = Process.Start(start))
            {
                var stdout = process.StandardOutput.ReadToEndAsync();
                process.BeginErrorReadLine();
                if (!process.WaitForExit(7000))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    return false;
                }
                return process.ExitCode == 0 && stdout.Wait(1000) && SupportsVersionBanner(stdout.Result.Trim());
            }
        }

        internal static bool SupportsVersionBanner(string banner)
        {
            var match = Regex.Match(banner ?? "", @"\Acodex-cli (\d+\.\d+\.\d+)(?:[-+][0-9A-Za-z.+-]+)?\z",
                RegexOptions.CultureInvariant);
            Version version;
            return match.Success && Version.TryParse(match.Groups[1].Value, out version) && version >= MinimumVersion;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TrustFile { public int Size; public IntPtr Name, Handle, KnownSubject; }
        [StructLayout(LayoutKind.Sequential)]
        struct TrustData
        {
            public int Size;
            public IntPtr PolicyCallback, SipClient;
            public int UiChoice, RevocationChecks, UnionChoice;
            public IntPtr File;
            public int StateAction;
            public IntPtr State, Url;
            public int ProviderFlags, UiContext;
            public IntPtr SignatureSettings;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("wintrust.dll", ExactSpelling = true)]
        static extern int WinVerifyTrust(IntPtr window, ref Guid policy, ref TrustData data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetPackagesByPackageFamily(string family, ref int count, [Out] IntPtr[] names, ref int length, IntPtr buffer);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetPackagePathByFullName(string name, ref int length, StringBuilder path);
    }
}
