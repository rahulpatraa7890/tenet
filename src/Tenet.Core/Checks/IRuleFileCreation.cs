using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// What approval in <c>tenet review</c> needs of the rule folder (SPEC.md §6, §7.7; DECISIONS P3-9 (w), (x), (y)): whether a
/// rule id is already used by a file, and the creation of a new rule file that never replaces one. A separate small
/// interface beside <see cref="IRuleFileStore"/>, implemented by the same store (R-SOLID-I).
/// </summary>
public interface IRuleFileCreation
{
    /// <summary>
    /// Whether <c>.tenet/rules/&lt;id&gt;.yml</c> or <c>.tenet/rules/tests/&lt;id&gt;.test.yml</c> exists, its name compared
    /// ignoring letter case and whether or not it loads. Fails when either folder cannot be listed (a link, an unreadable
    /// folder).
    /// </summary>
    Task<Result<RuleIdUse>> IdInUseAsync(string ruleId, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="rule"/> to a new rule file with the checks of <see cref="IRuleFileStore.SaveAsync"/>; fails with
    /// RuleIdInUse, writing nothing, when the file exists.
    /// </summary>
    Task<Result> CreateAsync(RuleFile rule, CancellationToken cancellationToken);
}

/// <summary>Which file already uses a rule id (DECISIONS P3-9 (x), (y)).</summary>
public enum RuleIdUse
{
    /// <summary>No file uses the id.</summary>
    None,

    /// <summary>A rule file <c>.tenet/rules/&lt;id&gt;.yml</c> exists.</summary>
    RuleFile,

    /// <summary>A rule test file <c>.tenet/rules/tests/&lt;id&gt;.test.yml</c> exists.</summary>
    TestFile,
}
