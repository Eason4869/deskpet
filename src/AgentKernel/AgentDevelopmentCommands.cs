using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class AgentDevelopmentBuild
    {
        internal AgentCommand Command;
        internal string OutputDirectory;
        internal string BuildInputPath;
    }

    internal static class AgentDevelopmentCommands
    {
        enum BuildKind { None, Ambiguous, DeskPet, PowerShell, DotNet, Npm }

        const int MetadataLimit = 128 * 1024;
        static readonly string NpmCli = Path.Combine("node_modules", "npm", "bin", "npm-cli.js");
        static readonly string[] WindowsPackages =
        {
            "Git.Git", "GitHub.cli", "Microsoft.PowerShell", "Microsoft.DotNet.SDK.10", "OpenJS.NodeJS.LTS", "JRSoftware.InnoSetup"
        };

        internal static object Inspect(string directory)
        {
            string buildEntry, testEntry;
            var build = DetectEntry(directory, false, out buildEntry);
            var test = DetectEntry(directory, true, out testEntry);
            return new
            {
                directory,
                build = DescribeEntry(build, buildEntry, DefaultOutputDirectory(build, directory)), build_status = EntryStatus(build),
                test = DescribeEntry(test, testEntry, null), test_status = EntryStatus(test),
                local_runtimes = new { powershell = BuildTool(BuildKind.PowerShell) != null,
                    dotnet_sdk = BuildTool(BuildKind.DotNet) != null, node_with_npm = BuildTool(BuildKind.Npm) != null },
                install = new { available = WinGetPath() != null, packages = (string[])WindowsPackages.Clone() }
            };
        }

        static object DescribeEntry(BuildKind kind, string entry, string defaultOutput)
        {
            if (entry == null) return null;
            string[] configurations = kind == BuildKind.DotNet ? new[] { "Debug", "Release" }
                : kind == BuildKind.DeskPet ? new[] { "Release" } : new string[0];
            return new
            {
                kind = kind.ToString().ToLowerInvariant(), entry = Path.GetFileName(entry), configurations,
                default_output_directory = defaultOutput, tool_available = BuildTool(kind) != null
            };
        }

        static string EntryStatus(BuildKind kind)
        {
            if (kind == BuildKind.None) return "not_detected";
            return kind == BuildKind.Ambiguous ? "ambiguous" : "detected";
        }

        internal static AgentDevelopmentBuild Build(string directory, string configuration, string outputDirectory)
        {
            string entry;
            var kind = DetectEntry(directory, false, out entry);
            if (kind == BuildKind.None || kind == BuildKind.Ambiguous)
                throw new InvalidOperationException(kind == BuildKind.None
                    ? TextResources.Get("workDevice.development.noBuild") : TextResources.Get("workDevice.development.ambiguousBuild"));

            configuration = NormalizeConfiguration(configuration);
            if (configuration != null && kind != BuildKind.DotNet && !(kind == BuildKind.DeskPet && configuration == "Release"))
                throw new ArgumentException(TextResources.Get("workDevice.development.configurationUnsupported"));

            string defaultOutput = DefaultOutputDirectory(kind, directory);
            if (outputDirectory != null && defaultOutput == null)
                throw new ArgumentException(TextResources.Get("workDevice.development.outputUnsupported"));
            string output = outputDirectory ?? defaultOutput;
            if (output != null) RequireOutputDirectory(directory, output);

            AgentCommand command;
            switch (kind)
            {
                case BuildKind.DotNet:
                    // MSBuild interprets these characters inside property values passed by the CLI.
                    if (output.IndexOfAny(new[] { ';', ',', '%', '$' }) >= 0)
                        throw new ArgumentException(TextResources.Get("workDevice.development.unsafePath"));
                    command = Command(DotNetPath(), directory, "build", entry, "--configuration", configuration ?? "Release",
                        "--artifacts-path", output, "--disable-build-servers", "--nologo");
                    break;
                case BuildKind.Npm:
                    command = NpmCommand(directory, "build");
                    break;
                case BuildKind.DeskPet:
                    RequireOutputDirectory(directory, Path.Combine(directory, "work"));
                    command = PowerShellCommand(directory, entry, "-Target", "App", "-OutputDirectory", output);
                    break;
                default:
                    command = PowerShellCommand(directory, entry);
                    break;
            }
            return new AgentDevelopmentBuild { Command = command, OutputDirectory = output, BuildInputPath = entry };
        }

        internal static AgentCommand Test(string directory, string configuration)
        {
            string entry;
            var kind = DetectEntry(directory, true, out entry);
            if (kind == BuildKind.None || kind == BuildKind.Ambiguous)
                throw new InvalidOperationException(kind == BuildKind.None
                    ? TextResources.Get("workDevice.development.noTest") : TextResources.Get("workDevice.development.ambiguousTest"));

            configuration = NormalizeConfiguration(configuration);
            if (kind == BuildKind.DotNet)
                return Command(DotNetPath(), directory, "test", entry, "--configuration", configuration ?? "Debug", "--nologo");
            if (configuration != null)
                throw new ArgumentException(TextResources.Get("workDevice.development.testConfigurationUnsupported"));
            if (kind == BuildKind.Npm) return NpmCommand(directory, "test");
            return PowerShellCommand(directory, entry);
        }

        internal static AgentCommand Install(string directory, string package)
        {
            string id = WindowsPackages.FirstOrDefault(value => String.Equals(value, package, StringComparison.OrdinalIgnoreCase));
            if (id == null) throw new ArgumentException(TextResources.Get("workDevice.development.invalidPackage"));
            string winget = WinGetPath();
            if (winget == null) throw new InvalidOperationException(TextResources.Get("workDevice.development.wingetUnavailable"));

            return Command(winget, Environment.GetFolderPath(Environment.SpecialFolder.System),
                "install", "--id", id, "--exact", "--source", "winget", "--dependency-source", "winget",
                "--no-upgrade", "--silent", "--disable-interactivity", "--accept-package-agreements", "--accept-source-agreements");
        }

        static BuildKind DetectEntry(string directory, bool testing, out string entry)
        {
            entry = null;
            string scriptName = testing ? "Test.ps1" : "Build.ps1";
            string[] found = Entries(directory, scriptName, name => String.Equals(name, scriptName, StringComparison.OrdinalIgnoreCase));
            if (found.Length > 1) return BuildKind.Ambiguous;
            if (found.Length == 1)
            {
                entry = found[0];
                RequireProjectFile(entry);
                if (!testing && File.Exists(Path.Combine(directory, "src", "ReleaseInfo.cs")) && File.Exists(Path.Combine(directory, "app.manifest")))
                {
                    string script = ReadSmallFile(entry);
                    if (script != null && script.Contains("[string]$OutputDirectory") && script.Contains("[string]$Target = 'App'"))
                        return BuildKind.DeskPet;
                }
                return BuildKind.PowerShell;
            }

            found = Entries(directory, "*.sln", name => HasExtension(name, ".sln"));
            if (found.Length == 0) found = Entries(directory, "*.csproj", name => HasExtension(name, ".csproj"));
            if (found.Length > 1) return BuildKind.Ambiguous;
            if (found.Length == 1)
            {
                entry = found[0];
                RequireProjectFile(entry);
                return BuildKind.DotNet;
            }

            found = Entries(directory, "package.json", name => String.Equals(name, "package.json", StringComparison.OrdinalIgnoreCase));
            if (found.Length > 1) return BuildKind.Ambiguous;
            if (found.Length == 0) return BuildKind.None;
            RequireProjectFile(found[0]);
            if (!HasNpmScript(ReadSmallFile(found[0]), testing ? "test" : "build")) return BuildKind.None;
            entry = found[0];
            return BuildKind.Npm;
        }

        static string[] Entries(string directory, string pattern, Func<string, bool> matches)
        {
            return Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly)
                .Where(path => matches(Path.GetFileName(path))).Take(2).ToArray();
        }

        static bool HasExtension(string name, string extension)
        {
            return String.Equals(Path.GetExtension(name), extension, StringComparison.OrdinalIgnoreCase);
        }

        static bool HasNpmScript(string json, string name)
        {
            if (json == null) return false;
            try
            {
                var package = new JavaScriptSerializer { MaxJsonLength = MetadataLimit, RecursionLimit = 32 }.DeserializeObject(json) as Dictionary<string, object>;
                object raw;
                if (package == null || !package.TryGetValue("scripts", out raw)) return false;
                var scripts = raw as Dictionary<string, object>;
                return scripts != null && scripts.TryGetValue(name, out raw) && !String.IsNullOrWhiteSpace(raw as string);
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        static string ReadSmallFile(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new StreamReader(file))
                return file.Length > MetadataLimit ? null : reader.ReadToEnd();
        }

        static void RequireProjectFile(string path)
        {
            if (!OrdinaryName(Path.GetFileName(path)) || (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.unsafePath"));
            AgentSandboxDirectories.ValidateFile(path);
        }

        static void RequireOutputDirectory(string directory, string output)
        {
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string child = output.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Path.IsPathRooted(output) || !String.Equals(output, Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase)
                || !child.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.unsafePath"));

            for (var current = new DirectoryInfo(child); !String.Equals(root, current.FullName, StringComparison.OrdinalIgnoreCase); current = current.Parent)
            {
                if (!OrdinaryName(current.Name)) throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.unsafePath"));
                FileAttributes attributes;
                try { attributes = File.GetAttributes(current.FullName); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.unsafePath"));
            }
        }

        static bool OrdinaryName(string name)
        {
            if (name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal)
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            string stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" || stem == "CONIN$" || stem == "CONOUT$") return false;
            return stem.Length != 4 || !(stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                || "123456789¹²³".IndexOf(stem[3]) < 0;
        }

        static string DefaultOutputDirectory(BuildKind kind, string directory)
        {
            if (kind == BuildKind.DeskPet) return Path.Combine(directory, "work", "agent-build");
            return kind == BuildKind.DotNet ? Path.Combine(directory, "artifacts") : null;
        }

        static string NormalizeConfiguration(string value)
        {
            if (value == null) return null;
            if (String.Equals(value, "Release", StringComparison.OrdinalIgnoreCase)) return "Release";
            if (String.Equals(value, "Debug", StringComparison.OrdinalIgnoreCase)) return "Debug";
            throw new ArgumentException(TextResources.Get("workDevice.development.invalidConfiguration"));
        }

        static string BuildTool(BuildKind kind)
        {
            if (kind == BuildKind.DotNet) return InstalledProgram("dotnet", "dotnet.exe", "sdk", true);
            if (kind == BuildKind.Npm) return InstalledProgram("nodejs", "node.exe", NpmCli, false);
            try { return AgentCommandExecutor.PowerShellPath(); }
            catch (PlatformNotSupportedException) { return null; }
        }

        static string InstalledProgram(string folder, string executable, string companion, bool companionIsDirectory)
        {
            foreach (var specialFolder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            {
                string programs = Environment.GetFolderPath(specialFolder);
                if (String.IsNullOrEmpty(programs)) continue;
                string root = Path.Combine(programs, folder);
                string program = Path.Combine(root, executable);
                string required = Path.Combine(root, companion);
                if (File.Exists(program) && (companionIsDirectory ? Directory.Exists(required) : File.Exists(required))) return program;
            }
            return null;
        }

        static string WinGetPath()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(home)) return null;
            string path = Path.Combine(home, "Microsoft", "WindowsApps", "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe", "winget.exe");
            if(File.Exists(path))return path;
            path=Path.Combine(home,"Microsoft","WindowsApps","winget.exe");
            return File.Exists(path) ? path : null;
        }

        internal static bool CanInstallPackages {get{return WinGetPath()!=null;}}

        static string DotNetPath()
        {
            string path = BuildTool(BuildKind.DotNet);
            if (path == null) throw new InvalidOperationException(TextResources.Get("workDevice.development.dotnetUnavailable"));
            return path;
        }

        static AgentCommand NpmCommand(string directory, string task)
        {
            string node = BuildTool(BuildKind.Npm);
            if (node == null) throw new InvalidOperationException(TextResources.Get("workDevice.development.npmUnavailable"));
            return Command(node, directory, Path.Combine(Path.GetDirectoryName(node), NpmCli), "run", task);
        }

        static AgentCommand PowerShellCommand(string directory, string entry, params string[] scriptArguments)
        {
            var arguments = new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned", "-File", entry };
            return Command(AgentCommandExecutor.PowerShellPath(), directory, arguments.Concat(scriptArguments).ToArray());
        }

        static AgentCommand Command(string executable, string directory, params string[] arguments)
        {
            return new AgentCommand { Id = Guid.NewGuid().ToString("N"), Executable = executable, Workspace = directory, Arguments = arguments };
        }
    }
}
