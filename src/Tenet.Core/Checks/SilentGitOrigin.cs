namespace Tenet.Core.Checks;

/// <summary>Learned from silent corrections in these commits (<c>{kind: silent_git, commits}</c>, SPEC.md §5.3).</summary>
public sealed record SilentGitOrigin(IReadOnlyList<string> Commits) : RuleOrigin
{
    /// <summary>The kind text of this origin.</summary>
    public const string KindText = "silent_git";

    /// <inheritdoc />
    public override string Kind => KindText;
}
