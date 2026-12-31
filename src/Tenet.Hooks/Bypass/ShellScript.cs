namespace Tenet.Hooks.Bypass;

/// <summary>
/// The commands found in a shell command line, in the order they end, with those inside substitutions and groups as
/// commands of their own (SPEC.md §7.16). It is only text that was read; nothing is run (R-SEC-9).
/// </summary>
internal sealed class ShellScript
{
    /// <summary>How many substitutions or groups inside one another are read (SPEC.md §7.16).</summary>
    public const int MaxNesting = 16;

    /// <summary>What stands in a word for a substitution or group, whose own commands are read separately.</summary>
    public const string Placeholder = "$()";

    private readonly List<SimpleCommand> commands = [];

    /// <summary>The commands that have at least one word.</summary>
    public IReadOnlyList<SimpleCommand> Commands => commands;

    /// <summary>True when the text nests deeper than <see cref="MaxNesting"/>, so its commands are not all known.</summary>
    public bool IsTooDeep { get; private set; }

    /// <summary>Adds a finished command.</summary>
    public void Add(SimpleCommand command) => commands.Add(command);

    /// <summary>Marks the text as nested too deep to read.</summary>
    public void MarkTooDeep() => IsTooDeep = true;
}
