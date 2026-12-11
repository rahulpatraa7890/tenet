namespace Tenet.Core.Checks;

/// <summary>A rule a developer stated in words (<c>{kind: words, by}</c>, SPEC.md §5.3, §7.17).</summary>
public sealed record WordsOrigin(string By) : RuleOrigin
{
    /// <summary>The kind text of this origin.</summary>
    public const string KindText = "words";

    /// <inheritdoc />
    public override string Kind => KindText;
}
