using System.CommandLine;

namespace Tenet.Cli.Doctor;

/// <summary>The output formats of <c>tenet doctor</c> (SPEC.md §2).</summary>
internal enum DoctorFormat
{
    /// <summary>One line per check, for people.</summary>
    Text,

    /// <summary>The stable, source-generated JSON report.</summary>
    Json,
}

/// <summary>The <c>tenet doctor [--format text|json]</c> verb (SPEC.md §2; R-PAT-5): its arguments only.</summary>
internal static class DoctorCommand
{
    private const string Text = "text";
    private const string Json = "json";

    /// <summary>The verb, calling <paramref name="run"/> with the chosen format.</summary>
    public static Command Create(Func<DoctorFormat, CancellationToken, Task<int>> run)
    {
        var format = new Option<string>("--format")
        {
            Description = "Output format: text (default) or json.",
            DefaultValueFactory = _ => Text,
        };
        format.AcceptOnlyFromAmong(Text, Json);
        var command = new Command(
            "doctor",
            "Check the installation: git, the configs, the hooks and the database. Prints one line per check with a fix "
            + "hint; exits 1 when a check fails. Reads only; writes nothing.");
        command.Options.Add(format);
        command.SetAction((parseResult, cancellationToken) =>
            run(parseResult.GetValue(format) == Json ? DoctorFormat.Json : DoctorFormat.Text, cancellationToken));
        return command;
    }
}
