namespace Tenet.Cli.Check;

/// <summary>
/// The options of one <c>tenet check</c> as written (SPEC.md §2): the three mode flags (at most one may be set; none means
/// <c>--changed</c>), the <c>--files</c> paths as given (null when the option is left out), the format and <c>--ci</c>.
/// </summary>
internal sealed record CheckOptions(bool Changed, bool Staged, bool All, IReadOnlyList<string>? Files, CheckFormat Format, bool Ci);
