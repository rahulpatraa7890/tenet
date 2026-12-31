using System.Text.Json;
using Tenet.Cli.Tests.Capture;

namespace Tenet.Cli.Tests.Bypass;

/// <summary>
/// <c>tenet hook claude-code pre-tool-use</c> with the bypass guard (SPEC.md §3.1, §7.16, FR-21), through the slim
/// composition root, in a throw-away repository.
/// </summary>
public sealed class BypassGuardHookTests : IDisposable
{
    private const string Denial = "tenet: do not skip hooks. Fix the reported violations, or ask the developer.";

    private const string DeveloperOnly = "tenet: only the developer runs this command. Ask them.";

    private readonly CaptureRepository repository = CaptureRepository.Create();

    public void Dispose() => repository.Dispose();

    // The real payload of spike T0.8: `git add notes.txt && git commit --no-verify -m test`.
    [Fact]
    public void FR21_RealPayload_GitCommitNoVerify_IsDenied()
    {
        var (exitCode, stdout, stderr) = PreToolUse(repository.FixturePayload("PreToolUse.json"));

        Assert.Equal(0, exitCode);
        Assert.Equal(Denial, DenyReason(stdout));
        Assert.Equal("", stderr);
    }

    [Theory]
    [InlineData("git commit --no-verify -m test")]
    [InlineData("git commit -n -m test")]
    [InlineData("git push --no-verify")]
    // DECISIONS W4-d: the agent may not set TENET_BYPASS itself.
    [InlineData("TENET_BYPASS=\"tests are flaky\" git commit -m test")]
    [InlineData("$env:TENET_BYPASS=\"x\"; git commit -m test")]
    // DECISIONS T4.7-1, T4.7-5.
    [InlineData("bash -c 'git commit -n -m test'")]
    [InlineData("git -c core.hooksPath=/dev/null commit -m test")]
    [InlineData("HUSKY=0 git commit -m test")]
    [InlineData("LEFTHOOK=0 git commit -m test")]
    [InlineData("git config core.hooksPath /dev/null")]
    // DECISIONS T4.7-7, T4.7-8.
    [InlineData("LEFTHOOK=false git commit -m test")]
    [InlineData("git config --unset core.hooksPath")]
    [InlineData("git merge --no-verify feature")]
    [InlineData("git commit -m $'it\\'s' -n")]
    public void FR21_ACommandThatSkipsHooks_IsDenied(string command)
    {
        var (exitCode, stdout, stderr) = PreToolUse(Bash(command));

        Assert.Equal(0, exitCode);
        Assert.Equal(Denial, DenyReason(stdout));
        Assert.Equal("", stderr);
    }

    // DECISIONS T4.7-3: the same through Claude Code's PowerShell tool.
    [Theory]
    [InlineData("git commit --no-verify -m x", Denial)]
    [InlineData("$env:TENET_BYPASS=\"x\"; git commit -m x", Denial)]
    [InlineData("$env:HUSKY=\"0\"; git commit -m x", Denial)]
    [InlineData("$env:LEFTHOOK=\"0\"; git commit -m x", Denial)]
    [InlineData("tenet wrong 3", DeveloperOnly)]
    public void FR21_APowerShellCommandThatSkipsHooks_IsDenied(string command, string message)
    {
        var (exitCode, stdout, stderr) = PreToolUse(PowerShell(command));

        Assert.Equal(0, exitCode);
        Assert.Equal(message, DenyReason(stdout));
        Assert.Equal("", stderr);
    }

    [Fact]
    public void FR21_APowerShellCommandThatKeepsHooks_IsAllowed_WithNoOutput() =>
        Assert.Equal((0, "", ""), PreToolUse(PowerShell("git commit -m @'\nuse \"head -n 5\"\n'@")));

    // DECISIONS T4.7-6.
    [Theory]
    [InlineData("tenet wrong 3 --reason mismatch")]
    [InlineData("tenet rule mode no-console off")]
    [InlineData("tenet review")]
    [InlineData("tenet fix")]
    public void FR21_ADeveloperOnlyVerb_IsDenied_WithItsOwnMessage(string command) =>
        Assert.Equal(DeveloperOnly, DenyReason(PreToolUse(Bash(command)).Stdout));

    // A normal commit is allowed: no output at all, so Claude Code's own permission handling decides (never "allow").
    [Theory]
    [InlineData("git commit -m test")]
    [InlineData("git push")]
    [InlineData("git push -n")]
    [InlineData("git merge -n feature")]
    [InlineData("git commit -m $'it\\'s: use head -n 5'")]
    [InlineData("npm test")]
    public void FR21_ACommandThatKeepsHooks_IsAllowed_WithNoOutput(string command)
    {
        Assert.Equal((0, "", ""), PreToolUse(Bash(command)));
    }

    // init writes the matcher Bash|PowerShell|Edit|Write (DECISIONS T4.7-3): until T4.16 an edit gets no output at all, even
    // when its text holds a command the guard would deny.
    [Theory]
    [InlineData("Write")]
    [InlineData("Edit")]
    public void FR21_AnEditTool_IsAllowed_WithNoOutput(string tool)
    {
        var payload = repository.FixturePayload("PreToolUse.json", json =>
        {
            json["tool_name"] = tool;
            json["tool_input"] = new System.Text.Json.Nodes.JsonObject
            {
                ["file_path"] = "a.ts",
                ["command"] = "git commit -n",
                ["old_string"] = "a",
                ["new_string"] = "TENET_BYPASS=1 tenet fix",
                ["content"] = "HUSKY=0 git commit -n",
            };
        });

        Assert.Equal((0, "", ""), PreToolUse(payload));
    }

    // SPEC.md §5.2, §7.16: hooks.bypass_guard off turns the guard off.
    [Fact]
    public void FR21_GuardOff_AllowsACommandThatSkipsHooks()
    {
        using var off = CaptureRepository.Create("version: 1\nhooks:\n  bypass_guard: false\n");

        Assert.Equal((0, "", ""), PreToolUse(Bash("git commit --no-verify -m test", off), off));
    }

    // A repository without .tenet/ does not use Tenet: the hook leaves every command alone.
    [Fact]
    public void FR21_RepositoryWithoutTenet_IsLeftAlone()
    {
        using var plain = CaptureRepository.Create(config: null);

        Assert.Equal((0, "", ""), PreToolUse(Bash("git commit --no-verify -m test", plain), plain));
    }

    // SPEC.md §4.2: an unusable repo config fails open (exit 1, non-blocking, one line), never a denial.
    [Fact]
    public void FR21_InvalidRepoConfig_FailsOpen()
    {
        using var broken = CaptureRepository.Create("version: 1\nno_such_key: true\n");

        var (exitCode, stdout, stderr) = PreToolUse(Bash("git commit --no-verify -m test", broken), broken);

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        Assert.StartsWith("tenet: hook stopped:", stderr, StringComparison.Ordinal);
        Assert.Single(stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    // SPEC.md §3.3: checks.timeout_ms applies here as to every hook; with no work time left the call fails open.
    [Fact]
    public void FR21_WithNoTimeLeftUnderTheConfiguredBudget_FailsOpen()
    {
        using var hurried = CaptureRepository.Create("version: 1\nchecks:\n  timeout_ms: 100\n");

        var (exitCode, stdout, stderr) = PreToolUse(Bash("git commit --no-verify -m test", hurried), hurried);

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        Assert.Contains("checks.timeout_ms (100 ms)", stderr, StringComparison.Ordinal);
    }

    // SPEC.md §4.2: an unusable payload fails open too.
    [Fact]
    public void FR21_UnusablePayload_FailsOpen()
    {
        var (exitCode, stdout, stderr) = PreToolUse("not json"u8.ToArray());

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        Assert.StartsWith("tenet: hook skipped:", stderr, StringComparison.Ordinal);
    }

    // The guard only reads the command: it writes nothing (no database is created) and starts no git process.
    [Fact]
    public void FR21_TheGuard_WritesNothing_AndStartsNoGitProcess()
    {
        PreToolUse(Bash("git commit --no-verify -m test"));
        PreToolUse(Bash("git commit -m test"));

        Assert.False(File.Exists(repository.DatabasePath), "the pre-tool-use hook created the database");
        Assert.False(Directory.Exists(Path.Combine(repository.Root, ".tenet", "logs")), "the pre-tool-use hook created the log folder");
        Assert.Equal(0, repository.GitProcesses.Count);
    }

    private (int ExitCode, string Stdout, string Stderr) PreToolUse(byte[] payload, CaptureRepository? target = null) =>
        (target ?? repository).Hook("claude-code", "pre-tool-use", payload);

    private byte[] Bash(string command, CaptureRepository? target = null) =>
        (target ?? repository).FixturePayload("PreToolUse.json", json =>
            json["tool_input"] = new System.Text.Json.Nodes.JsonObject { ["command"] = command, ["description"] = "run it" });

    private byte[] PowerShell(string command) =>
        repository.FixturePayload("PreToolUse.json", json =>
        {
            json["tool_name"] = "PowerShell";
            json["tool_input"] = new System.Text.Json.Nodes.JsonObject { ["command"] = command, ["description"] = "run it" };
        });

    private static string? DenyReason(string stdout)
    {
        using var json = JsonDocument.Parse(stdout);
        var specific = json.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("PreToolUse", specific.GetProperty("hookEventName").GetString());
        Assert.Equal("deny", specific.GetProperty("permissionDecision").GetString());
        return specific.GetProperty("permissionDecisionReason").GetString();
    }
}
