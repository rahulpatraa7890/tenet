using Tenet.Core.Redaction;

namespace Tenet.Core.Generation;

/// <summary>
/// What <c>tenet learn --rule</c> was given (SPEC.md §7.17 step 1): the statement and the developer's optional invalid
/// (<c>--bad</c>) and valid (<c>--good</c>) example, each redacted and within its limits.
/// </summary>
/// <param name="Statement">The rule in words, at most 500 characters.</param>
/// <param name="Bad">The developer's invalid example, or null.</param>
/// <param name="Good">The developer's valid example, or null.</param>
public sealed record WordsRuleRequest(Redacted<string> Statement, Redacted<string>? Bad, Redacted<string>? Good);
