using Tenet.Core.Hooks;

namespace Tenet.Hooks.Bypass;

/// <summary>Text that a shell wrapper runs as commands.</summary>
/// <param name="Text">The text; untrusted, only read.</param>
/// <param name="Syntax">The shell that reads it.</param>
internal sealed record WrappedText(string Text, ShellSyntax Syntax);
