namespace Tenet.Core.Checks;

/// <summary>A rule pack that was read (SPEC.md §5.8): its name and one entry per item of its <c>rules</c> list, in order.</summary>
public sealed record RulePackContents(string Name, IReadOnlyList<RulePackEntry> Entries);
