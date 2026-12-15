using System.CommandLine;

namespace Tenet.Cli.Learn;

/// <summary>
/// <c>tenet learn [--detach] [--rule "&lt;statement&gt;" [--bad &lt;file&gt;] [--good &lt;file&gt;]]</c> (SPEC.md §2, §7.17;
/// R-PAT-5): finds corrections and clusters them (T2.8: find and cluster only), or turns a rule stated in words into a
/// candidate. <c>--bad</c> and <c>--good</c> are given at most once each and only with <c>--rule</c>, which cannot be
/// combined with <c>--detach</c> (DECISIONS P3-11 (j)); a usage error is exit 2.
/// </summary>
internal static class LearnCommand
{
    public const string Name = "learn";

    public static Command Create(LearnHandler handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var detach = new Option<bool>("--detach")
        {
            Description = "Start tenet learn in the background and return at once; its output goes to .tenet/logs/.",
        };
        var rule = new Option<string>("--rule")
        {
            Description = "A rule stated in words (at most 500 characters) to turn into a rule candidate.",
        };
        var bad = new Option<string>("--bad")
        {
            Description = "With --rule: a file holding a short snippet of code that breaks the rule.",
        };
        var good = new Option<string>("--good")
        {
            Description = "With --rule: a file holding a short snippet of code that follows the rule.",
        };
        var command = new Command(Name, "Find corrections in this repository's AI sessions and commits and cluster them into rule proposals.");
        command.Options.Add(detach);
        command.Options.Add(rule);
        command.Options.Add(bad);
        command.Options.Add(good);
        command.Validators.Add(result =>
        {
            var hasRule = result.GetResult(rule) is not null;
            if (!hasRule && (result.GetResult(bad) is not null || result.GetResult(good) is not null))
            {
                result.AddError("--bad and --good need --rule.");
            }

            if (hasRule && result.GetValue(detach))
            {
                result.AddError("--rule cannot be combined with --detach.");
            }
        });
        command.SetAction((parseResult, cancellationToken) => parseResult.GetResult(rule) is not null
            ? handler.RunRuleAsync(parseResult.GetValue(rule)!, parseResult.GetValue(bad), parseResult.GetValue(good), cancellationToken)
            : handler.RunAsync(parseResult.GetValue(detach), cancellationToken));
        return command;
    }
}
