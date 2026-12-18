using System.CommandLine;

namespace Tenet.Cli.Profiles;

/// <summary>The output formats of <c>tenet profiles</c> (SPEC.md §2).</summary>
internal enum ProfilesFormat
{
    /// <summary>One block per model, for people.</summary>
    Text,

    /// <summary>The stable, source-generated JSON version 1 (public contract, R-VER-2).</summary>
    Json,
}

/// <summary>
/// The <c>tenet profiles [--model &lt;name&gt;] [--format text|json]</c> verb (SPEC.md §2, §7.9; FR-13; R-PAT-5): its
/// arguments only. <c>--scorecard</c> is added by task T5.6, so until then the parser refuses it (DECISIONS T5.2-12).
/// </summary>
internal static class ProfilesCommand
{
    private const string Text = "text";
    private const string Json = "json";

    /// <summary>The verb, calling <paramref name="run"/> with the model as written (null when not given) and the format.</summary>
    public static Command Create(Func<string?, ProfilesFormat, CancellationToken, Task<int>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var model = new Option<string>("--model") { Description = "Show only this model, named exactly as stored." };
        var format = new Option<string>("--format")
        {
            Description = "Output format: text (default) or json.",
            DefaultValueFactory = _ => Text,
        };
        format.AcceptOnlyFromAmong(Text, Json);
        var command = new Command(
            "profiles",
            "Show breaks and fixes per model per rule over the last rules.health_window_days days. Reads only; writes nothing.");
        command.Options.Add(model);
        command.Options.Add(format);
        command.SetAction((parseResult, cancellationToken) =>
            run(parseResult.GetValue(model), parseResult.GetValue(format) == Json ? ProfilesFormat.Json : ProfilesFormat.Text, cancellationToken));
        return command;
    }
}
