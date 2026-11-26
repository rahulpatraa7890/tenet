using System.CommandLine;
using Microsoft.Extensions.Logging;
using Tenet.Cli.Logging;
using Tenet.Cli.Sync;
using Tenet.Core.Logging;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Time;

namespace Tenet.Cli;

/// <summary>Builds the <c>tenet</c> command tree and its object graph (R-PAT-11); the only place that wires objects together.</summary>
internal static class CompositionRoot
{
    private const string Description =
        "Tenet learns a project's rules from AI coding sessions and git history and enforces them on every AI model's edits.";

    public static RootCommand CreateRootCommand(TextWriter output, TextWriter error, Func<string> workingDirectory)
    {
        var root = new RootCommand(Description);
        root.Subcommands.Add(SyncCommand.Create(new SyncHandler(output, error, workingDirectory)));
        return root;
    }

    /// <summary>
    /// Runs a verb and returns its exit code (SPEC.md §4, R-ERR-3): a usage error is 2, and a failure nothing else caught
    /// is 3 with a one-line message on stderr.
    /// </summary>
    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error, Func<string> workingDirectory)
    {
        var parsed = CreateRootCommand(output, error, workingDirectory).Parse(args);
        if (parsed.Errors.Count > 0)
        {
            foreach (var parseError in parsed.Errors)
            {
                error.WriteLine($"tenet: {parseError.Message}");
            }

            return VerbExitCode.UsageOrConfigError;
        }

        try
        {
            return parsed.Invoke(new InvocationConfiguration { Output = output, Error = error, EnableDefaultExceptionHandler = false });
        }
        catch (Exception exception)
        {
            // R-CODE-6: the CLI's top-level catch-all applies SPEC.md §4 (internal failure, exit 3). Only the kind of
            // failure is shown: an exception message can quote repository or transcript text (R-ERR-5).
            error.WriteLine($"tenet: internal error ({exception.GetType().Name}).");
            return VerbExitCode.InternalFailure;
        }
    }

    /// <summary>The loggers of the CLI and every hook: redacted lines into <c>.tenet/logs/</c> (SPEC.md §5.9, R-ERR-4).</summary>
    public static ILoggerFactory CreateLoggerFactory(string repoRoot, IRedactor redactor, IClock clock)
    {
        var factory = new LoggerFactory([], new LoggerFilterOptions { MinLevel = LogLevel.Information });

        // Added after construction, so disposing the factory disposes the provider and closes the log file.
        factory.AddProvider(new RedactingLoggerProvider(redactor, clock, new LinkRefusingLogSink(repoRoot, new SerilogLogSink(repoRoot))));
        return factory;
    }
}
