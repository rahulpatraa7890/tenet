using Tenet.Checks.Runs;

namespace Tenet.Cli.Check;

/// <summary>Prints a <c>tenet check</c> report in one format (SPEC.md §2; DECISIONS W4-d T4.5 (4), (5), W4-f T4.5-3; R-PAT-1).</summary>
internal interface ICheckReportWriter
{
    /// <summary>Writes <paramref name="report"/> to <paramref name="output"/> and <paramref name="error"/>.</summary>
    Task WriteAsync(CheckReport report, TextWriter output, TextWriter error);
}
