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
/// The <c>tenet profiles [--model &lt;name&gt;] [--scorecard] [--format text|json]</c> verb (SPEC.md §2, §7.9, §7.21; FR-13,
/// FR-26; R-PAT-5): its arguments only.
/// </summary>
internal static class ProfilesCommand
{
    private const string Text = "text";
    private const string Json = "json";

    /// <summary>
    /// The verb, calling <paramref name="run"/>, or <paramref name="runScorecard"/> with <c>--scorecard</c>, with the model as
    /// written (null when not given) and the format.
    /// </summary>
    public static Command Create(
        Func<string?, ProfilesFormat, CancellationToken, Task<int>> run, Func<string?, ProfilesFormat, CancellationToken, Task<int>> runScorecard)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(runScorecard);
        var model = new Option<string>("--model") { Description = "Show only this model, named exactly as stored." };
        var scorecard = new Option<bool>("--scorecard")
        {
            Description = "Show breaks per 100 live AI edits per model instead, with 95 % intervals. Not with --model.",
        };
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
        command.Options.Add(scorecard);
        command.Options.Add(format);
        command.SetAction((parseResult, cancellationToken) =>
            (parseResult.GetValue(scorecard) ? runScorecard : run)(
                parseResult.GetValue(model), parseResult.GetValue(format) == Json ? ProfilesFormat.Json : ProfilesFormat.Text, cancellationToken));
        return command;
    }
}
