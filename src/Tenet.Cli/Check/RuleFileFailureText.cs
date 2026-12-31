using Tenet.Core.Checks;

namespace Tenet.Cli.Check;

/// <summary>
/// Where a rule file that did not load is reported (DECISIONS W4-f T4.5-3: a notice with line 0): its file
/// <c>.tenet/rules/&lt;id&gt;.yml</c> when its name is a valid <c>&lt;id&gt;.yml</c>, else the rules folder.
/// </summary>
internal static class RuleFileFailureText
{
    /// <summary>The repo-relative file the failure is about.</summary>
    public static string File(RuleFileFailure failure) => failure.RuleId is { } id ? $".tenet/rules/{id}.yml" : ".tenet/rules";
}
