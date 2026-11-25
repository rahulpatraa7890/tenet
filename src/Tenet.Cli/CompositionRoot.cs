using System.CommandLine;

namespace Tenet.Cli;

/// <summary>Builds the <c>tenet</c> command tree and its object graph (R-PAT-11); the only place that wires objects together.</summary>
internal static class CompositionRoot
{
    private const string Description =
        "Tenet learns a project's rules from AI coding sessions and git history and enforces them on every AI model's edits.";

    public static RootCommand CreateRootCommand() => new(Description);
}
