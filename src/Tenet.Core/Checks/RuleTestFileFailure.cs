using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// A rule test file that did not load (SPEC.md §5.4): its rule id when the file name is a valid <c>&lt;id&gt;.test.yml</c>,
/// else null, and the error, which names the file and a position but never a value (R-ERR-5).
/// </summary>
public sealed record RuleTestFileFailure(string? RuleId, Error Error);
