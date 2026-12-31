using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Tenet.Cli.Tests.GitHubAction;

/// <summary>
/// Runs the steps of <c>action.yml</c> as a GitHub runner does: in order, each with its <c>env:</c> values filled in from
/// the inputs and the earlier steps' outputs, stopping at the first failure. Nothing touches the network (R-TEST-4):
/// <c>curl</c> is a shell function that logs the address and copies the file of that name from a fake release folder.
/// </summary>
internal sealed class ActionRun : IDisposable
{
    public const string Version = "0.1.0";

    private const string FakeCurl =
        """
        curl() {
          printf '%s\n' "$*" >> "$FAKE_CALLS"
          local out= url=
          while [ $# -gt 0 ]; do
            case "$1" in
              --output) out=$2; shift ;;
              https://*) url=$1 ;;
            esac
            shift
          done
          printf '%s\n' "$url" >> "$FAKE_LOG"
          cp "$FAKE_RELEASE/${url##*/}" "$out"
        }
        export -f curl

        """;

    private readonly string folder = Directory.CreateTempSubdirectory("tenet tests action ").FullName;

    public ActionRun()
    {
        Release = Directory.CreateDirectory(Path.Combine(folder, "release")).FullName;
        RunnerTemp = Directory.CreateDirectory(Path.Combine(folder, "runner temp")).FullName;
        File.WriteAllText(Log, string.Empty);
    }

    /// <summary>The fake release folder: what the download address of a version serves.</summary>
    public string Release { get; }

    public string RunnerTemp { get; }

    public string RunnerOs { get; init; } = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";

    public string RunnerArch { get; init; } = RuntimeInformation.OSArchitecture is Architecture.Arm64 ? "ARM64" : "X64";

    /// <summary>What <c>ldd --version</c> prints on the runner.</summary>
    public string Libc { get; init; } = "ldd (GNU libc) 2.35";

    /// <summary>The addresses asked for, in order.</summary>
    public IReadOnlyList<string> Downloads => File.ReadAllLines(Log);

    /// <summary>The arguments of each <c>curl</c> call, in order.</summary>
    public IReadOnlyList<string> CurlCalls => File.ReadAllLines(Calls);

    /// <summary>This machine's archive name without its extension, which is also its one top folder.</summary>
    public string ArchiveName => $"tenet-{Version}-{(RunnerOs == "Windows" ? "win" : RunnerOs == "macOS" ? "osx" : "linux")}-{RunnerArch.ToLowerInvariant()}";

    public string ArchiveFile => ArchiveName + (OperatingSystem.IsWindows() ? ".zip" : ".tar.gz");

    private string Staging => Path.Combine(folder, "staging", ArchiveName);

    private string Log => Path.Combine(folder, "downloads.log");

    private string Calls => Path.Combine(folder, "curl-calls.log");

    public (int ExitCode, string Output) Run(string workingDirectory, string version = "", string tenetPath = "")
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["${{ inputs.version }}"] = version,
            ["${{ inputs.tenet-path }}"] = tenetPath,
        };
        var output = string.Empty;
        foreach (var step in ActionFile.Load().Steps)
        {
            var outputs = Path.Combine(folder, "github-output");
            File.WriteAllText(outputs, string.Empty);
            var (exitCode, text) = RunStep(step, values, outputs, workingDirectory);
            output += text;
            if (exitCode != 0)
            {
                return (exitCode, output);
            }

            foreach (var line in File.ReadAllLines(outputs))
            {
                var split = line.IndexOf('=', StringComparison.Ordinal);
                values[$"${{{{ steps.{step.Id}.outputs.{line[..split]} }}}}"] = line[(split + 1)..];
            }
        }

        return (0, output);
    }

    /// <summary>Packs the <c>tenet</c> built with these tests as a release archive (SPEC.md §7.23) into <paramref name="target"/>; returns its path.</summary>
    public string PackBuild(string target)
    {
        CopyBuild(Staging);
        return Pack(target);
    }

    /// <summary>Packs an archive that holds only <paramref name="file"/>, for the paths that never start Tenet; returns its path.</summary>
    public string PackOnly(string target, string file)
    {
        Directory.CreateDirectory(Staging);
        File.WriteAllText(Path.Combine(Staging, file), "not a program");
        return Pack(target);
    }

    /// <summary>Writes the release's checksum file; each line is one hash and one file name.</summary>
    public void WriteChecksums(params (string Hash, string File)[] lines) =>
        File.WriteAllText(Path.Combine(Release, "SHA256SUMS"), string.Concat(lines.Select(line => $"{line.Hash}  {line.File}\n")));

    public static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string Pack(string target)
    {
        var top = Path.GetDirectoryName(Staging)!;
        var archive = Path.Combine(target, ArchiveFile);
        if (OperatingSystem.IsWindows())
        {
            ZipFile.CreateFromDirectory(top, archive, CompressionLevel.Fastest, includeBaseDirectory: false);
        }
        else
        {
            using var gzip = new GZipStream(File.Create(archive), CompressionLevel.Fastest);
            TarFile.CreateFromDirectory(top, gzip, includeBaseDirectory: false);
        }

        return archive;
    }

    private (int ExitCode, string Output) RunStep(
        ActionStep step, Dictionary<string, string> values, string outputs, string workingDirectory)
    {
        var startInfo = new ProcessStartInfo(Bash())
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory,
        };
        var ldd = $"ldd() {{ echo '{Libc}' >&2; return 1; }}\nexport -f ldd\n";
        foreach (var argument in new[] { "--noprofile", "--norc", "-eo", "pipefail", "-c", FakeCurl.ReplaceLineEndings("\n") + ldd + step.Run })
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in step.Env)
        {
            startInfo.Environment[name] = values[value];
        }

        // Never the real home or user config (R-TEST-4).
        foreach (var home in new[] { "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME" })
        {
            startInfo.Environment[home] = RunnerTemp;
        }

        startInfo.Environment["GITHUB_ACTION_PATH"] = RepositoryRoot.Find();
        startInfo.Environment["GITHUB_OUTPUT"] = outputs;
        startInfo.Environment["RUNNER_TEMP"] = RunnerTemp;
        startInfo.Environment["RUNNER_OS"] = RunnerOs;
        startInfo.Environment["RUNNER_ARCH"] = RunnerArch;
        startInfo.Environment["FAKE_RELEASE"] = Release;
        startInfo.Environment["FAKE_LOG"] = Log;
        startInfo.Environment["FAKE_CALLS"] = Calls;

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("bash did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout.Result + stderr);
    }

    // On Windows the bash of Git for Windows, which GitHub's runners use; plain "bash" could start WSL's.
    private static string Bash()
    {
        if (!OperatingSystem.IsWindows())
        {
            return "bash";
        }

        for (var parent = Directory.GetParent(GitLocators.OnPath().Locate("git").Value); parent is not null; parent = parent.Parent)
        {
            var bash = Path.Combine(parent.FullName, "bin", "bash.exe");
            if (File.Exists(bash) && Directory.Exists(Path.Combine(parent.FullName, "usr")))
            {
                return bash;
            }
        }

        throw new InvalidOperationException("The bash of Git for Windows was not found beside git.");
    }

    // The build output of Tenet.Cli for this configuration: its own files and the native libraries below runtimes/.
    private static void CopyBuild(string target)
    {
        var tests = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var build = Path.Combine(RepositoryRoot.Find(), "src", "Tenet.Cli", "bin", tests.Parent!.Name, tests.Name);
        var runtimes = Path.Combine(build, "runtimes");
        var files = Directory.EnumerateFiles(build)
            .Concat(Directory.Exists(runtimes) ? Directory.EnumerateFiles(runtimes, "*", SearchOption.AllDirectories) : []);
        foreach (var file in files)
        {
            var copy = Path.Combine(target, Path.GetRelativePath(build, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }
}
