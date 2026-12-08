namespace Tenet.Core.Init;

/// <summary>One line of the report of <c>tenet init</c> or <c>tenet uninstall</c>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Text">The line shown to the developer.</param>
public sealed record InitMessage(InitOutcome Outcome, string Text)
{
    /// <summary>What this part created that <c>.tenet/installed.yml</c> records (SPEC.md §7.11); empty when it created nothing listed there.</summary>
    public IReadOnlyList<InstalledItem> Created { get; init; } = [];

    /// <summary>
    /// What this part of <c>tenet uninstall</c> removed, or found already gone, that <c>.tenet/installed.yml</c> records,
    /// so its flag is cleared (SPEC.md §7.15); empty when it removed nothing listed there.
    /// </summary>
    public IReadOnlyList<InstalledItem> Removed { get; init; } = [];
}
