namespace Tenet.Cli.Fix;

/// <summary>
/// The options of one <c>tenet fix</c> as written (SPEC.md §2): the <c>--files</c> paths as given (null when the option is
/// left out), the <c>--rule</c> id (null when left out) and <c>--dry-run</c>.
/// </summary>
internal sealed record FixOptions(IReadOnlyList<string>? Files, string? Rule, bool DryRun);
