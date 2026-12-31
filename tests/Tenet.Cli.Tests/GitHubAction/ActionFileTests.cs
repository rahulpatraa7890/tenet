using System.Text.RegularExpressions;

namespace Tenet.Cli.Tests.GitHubAction;

/// <summary>
/// The structure of the GitHub Action at the repository root (SPEC.md §7.23; DECISIONS T4.11-1 … T4.11-4): a composite
/// action of bash steps only, whose inputs never reach a script as an expression, and what README tells its users.
/// </summary>
public sealed partial class ActionFileTests
{
    private readonly ActionFile action = ActionFile.Load();

    [Fact]
    public void TheAction_IsComposite_WithBashStepsOnly()
    {
        Assert.Equal("composite", ActionFile.Text(action.Root["runs"]["using"]));
        Assert.NotEmpty(action.Steps);
        Assert.All(action.Steps, step =>
        {
            Assert.Equal("bash", step.Shell);
            Assert.NotEmpty(step.Run);
            Assert.DoesNotContain("uses", step.Keys);
        });
    }

    [Fact]
    public void TheInputs_AreOnlyVersionAndTenetPath() => Assert.Equal(["version", "tenet-path"], action.Inputs);

    [Fact]
    public void TheLastStep_RunsExactlyTheCiCheck() =>
        Assert.Equal("\"$TENET\" check --changed --ci --format github", action.Steps[^1].Run.Trim());

    // Expression injection: an expression is pasted into the script before bash parses it.
    [Fact]
    public void RSec9_NoScriptHoldsAnExpression() =>
        Assert.All(action.Steps, step => Assert.DoesNotContain("${{", step.Run, StringComparison.Ordinal));

    [Fact]
    public void RSec9_TheInputs_ReachTheStepsOnlyThroughEnv()
    {
        var expressions = action.Steps.SelectMany(step => step.Env.Values).Order(StringComparer.Ordinal);

        Assert.Equal(["${{ inputs.tenet-path }}", "${{ inputs.version }}", "${{ steps.install.outputs.tenet }}"], expressions);
    }

    // Fail closed: nothing lets a step be skipped or its failure be ignored.
    [Fact]
    public void NoStep_CanBeSkippedOrFailSilently() =>
        Assert.All(action.Steps, step => Assert.Empty(step.Keys.Except(["name", "id", "shell", "env", "run"])));

    [Fact]
    public void TheReadme_RequiresFetchDepth2_ReadOnlyPermissions_AndPinnedActions()
    {
        var readme = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "README.md"));

        Assert.Contains("fetch-depth: 2", readme, StringComparison.Ordinal);
        Assert.Matches(@"permissions:\r?\n\s+contents: read", readme);
        var used = UsesLine().Matches(readme).Select(match => match.Groups["ref"].Value).ToList();
        Assert.Equal(2, used.Count);
        Assert.All(used, reference => Assert.Matches("^([0-9a-f]{40}|<commit sha>)$", reference));
    }

    // Both would give a green job without checking what the reader expects.
    [Fact]
    public void TheReadme_SaysWhatOtherTriggersDoNotCheck_AndWhatAContainerNeeds()
    {
        var readme = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "README.md"));

        Assert.Contains("only the last one is checked", readme, StringComparison.Ordinal);
        Assert.Contains("`pull_request_target`", readme, StringComparison.Ordinal);
        Assert.Contains("`bash`, `curl` and `git`", readme, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"uses: [^@\s]+@(?<ref><[^>]+>|\S+)")]
    private static partial Regex UsesLine();
}
