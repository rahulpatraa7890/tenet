namespace Tenet.Hooks.Bypass;

/// <summary>One command: its words without quoting, redirections left out, and the text given to it as input.</summary>
internal sealed class SimpleCommand
{
    /// <summary>The program and its arguments, with what comes before the program (<c>NAME=value</c>, <c>if</c>).</summary>
    public List<string> Words { get; } = [];

    /// <summary>The body of the command's here-document or its here-string, or null when it has none.</summary>
    public string? Input { get; set; }
}
