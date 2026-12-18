using Tenet.Checks.Targets;

namespace Tenet.Checks.Runs;

/// <summary>
/// One <c>tenet check</c> (SPEC.md §2): its <paramref name="Mode"/>, whether it runs in CI (<c>--ci</c>), and the
/// repo-relative files it is narrowed to (<c>--files</c>; null for no narrowing; DECISIONS W4-d T4.5 (7)).
/// </summary>
public sealed record CheckRequest(CheckMode Mode, bool Ci, IReadOnlyList<string>? Files);
