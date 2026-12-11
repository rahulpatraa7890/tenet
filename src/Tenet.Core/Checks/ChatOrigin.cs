namespace Tenet.Core.Checks;

/// <summary>Learned from a chat correction in this session (<c>{kind: chat, session}</c>, SPEC.md §5.3).</summary>
public sealed record ChatOrigin(string Session) : RuleOrigin
{
    /// <summary>The kind text of this origin.</summary>
    public const string KindText = "chat";

    /// <inheritdoc />
    public override string Kind => KindText;
}
