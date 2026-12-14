using System.Text.Json;
using Tenet.Core.Doctor;
using Tenet.Core.Text;

namespace Tenet.Cli.Doctor;

/// <summary>
/// Runs <see cref="DoctorService"/> and prints its report on stdout: one line per check, <c>ok</c>, <c>warn</c> or
/// <c>fail</c> with the fix hint, or the JSON report. Exit codes per SPEC.md §7.14: 0 when no check fails, 1 otherwise.
/// </summary>
internal sealed class DoctorHandler(DoctorService service, TextWriter output)
{
    private const int NothingFailed = 0;
    private const int SomethingFailed = 1;

    /// <summary>Runs doctor and returns the exit code.</summary>
    public async Task<int> RunAsync(DoctorFormat format, CancellationToken cancellationToken)
    {
        var checks = await service.RunAsync(cancellationToken).ConfigureAwait(false);
        if (format == DoctorFormat.Json)
        {
            var report = new DoctorReportJson([.. checks.Select(check =>
                new DoctorCheckJson(check.Name, Word(check.Result.Status), check.Result.Message, check.Result.FixHint))]);
            await output.WriteLineAsync(JsonSerializer.Serialize(report, DoctorJsonContext.Default.DoctorReportJson)).ConfigureAwait(false);
        }
        else
        {
            foreach (var check in checks)
            {
                var hint = check.Result.FixHint is { } fix ? " Fix: " + TerminalText.Escape(fix) : "";
                await output.WriteLineAsync($"{Word(check.Result.Status),-4} {check.Name}: {TerminalText.Escape(check.Result.Message)}{hint}").ConfigureAwait(false);
            }
        }

        return checks.Any(check => check.Result.Status == DiagnosticStatus.Fail) ? SomethingFailed : NothingFailed;
    }

    // ok, warn, fail: the status words of SPEC.md §7.14.
    private static string Word(DiagnosticStatus status) => status.ToString().ToLowerInvariant();
}
