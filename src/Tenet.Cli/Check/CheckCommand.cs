using System.CommandLine;

namespace Tenet.Cli.Check;

/// <summary>
/// The <c>tenet check [--changed | --staged | --all] [--files &lt;path&gt;…] [--format text|json|github] [--ci]</c> verb
/// (SPEC.md §2; FR-10; R-PAT-5): its options only. Two mode flags at once reach the handler, which reports them with exit 2.
/// </summary>
internal static class CheckCommand
{
    private const string Text = "text";
    private const string Json = "json";
    private const string Github = "github";

    /// <summary>The verb, calling <paramref name="run"/> with the options as written.</summary>
    public static Command Create(Func<CheckOptions, CancellationToken, Task<int>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var changed = new Option<bool>("--changed") { Description = "Check the lines changed in the working tree against HEAD, and untracked files (the default)." };
        var staged = new Option<bool>("--staged") { Description = "Check what the next commit would contain." };
        var all = new Option<bool>("--all") { Description = "Check every line of every file, and report unused tenet-ignore comments." };
        var files = new Option<string[]>("--files")
        {
            Description = "Check only these files (paths relative to the current folder, inside the repository).",
            Arity = ArgumentArity.OneOrMore,
            AllowMultipleArgumentsPerToken = true,
        };
        var format = new Option<string>("--format")
        {
            Description = "Output format: text (default), json or github (GitHub Actions annotations).",
            DefaultValueFactory = _ => Text,
        };
        format.AcceptOnlyFromAmong(Text, Json, Github);
        var ci = new Option<bool>("--ci")
        {
            Description = "Run in CI: --changed checks the last commit (HEAD^1..HEAD), local demotions and marks are ignored, the rule tests run, and any failure exits 3.",
        };
        var command = new Command(
            "check",
            "Run the approved rules on changed code. Exits 1 when a block-mode rule is broken or a rule test fails, 2 for a usage or config error, 3 when the check could not run.");
        command.Options.Add(changed);
        command.Options.Add(staged);
        command.Options.Add(all);
        command.Options.Add(files);
        command.Options.Add(format);
        command.Options.Add(ci);
        command.SetAction((parseResult, cancellationToken) => run(
            new CheckOptions(
                parseResult.GetValue(changed),
                parseResult.GetValue(staged),
                parseResult.GetValue(all),
                parseResult.GetResult(files) is null ? null : parseResult.GetValue(files),
                parseResult.GetValue(format) switch
                {
                    Json => CheckFormat.Json,
                    Github => CheckFormat.Github,
                    _ => CheckFormat.Text,
                },
                parseResult.GetValue(ci)),
            cancellationToken));
        return command;
    }
}
