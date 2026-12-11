namespace Tenet.Core.Checks;

/// <summary>Imported from a rule pack (<c>{kind: imported, pack, source_rule}</c>, SPEC.md §5.3, §7.20).</summary>
public sealed record ImportedOrigin(string Pack, string SourceRule) : RuleOrigin
{
    /// <summary>The kind text of this origin.</summary>
    public const string KindText = "imported";

    /// <inheritdoc />
    public override string Kind => KindText;
}
