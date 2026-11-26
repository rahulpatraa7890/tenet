using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Takes Tenet's lines out of a YAML hook config (lefthook, the pre-commit framework) for <c>tenet uninstall</c> (SPEC.md
/// §7.15). Every line init adds there ends with Tenet's marker, so removing the marked lines gives the file as it was,
/// but only if nobody changed those lines since. So the result is checked the other way round: adding Tenet's lines to
/// it again, the way init does, must give exactly the current file. Otherwise the file is reported and left as it is.
/// </summary>
internal static class MarkedYamlRemoval
{
    /// <summary>
    /// Removes Tenet's lines from the file at <paramref name="path"/>. <paramref name="add"/> is init's own edit: the text
    /// with Tenet's lines for the given hooks added, or null when init would not edit that text.
    /// </summary>
    public static IReadOnlyList<InitMessage> Remove(
        GuardedFiles files, string repositoryRoot, string path, string label, IReadOnlyList<string> hookNames, Func<string, IReadOnlyList<string>, string?> add)
    {
        var read = files.ReadText(repositoryRoot, path);
        if (!read.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, read.Error.Message)];
        }

        if (read.Value is not { } text)
        {
            return [];
        }

        if (MarkedLines.MarkedLinesOf(text).Count == 0)
        {
            return [new InitMessage(InitOutcome.Unchanged, $"{label} does not run Tenet.")];
        }

        var original = MarkedLines.RemoveMarkedLines(text);

        // init adds only the hooks the repo config turns on, so any of them may be there alone.
        if (!Subsets(hookNames).Any(hooks => add(original, hooks) == text))
        {
            return
            [
                new InitMessage(
                    InitOutcome.Refused,
                    $"{label}: the lines that end in `# tenet` are not exactly what tenet init added (they changed since), so Tenet "
                    + "did not change the file. Remove Tenet's lines yourself."),
            ];
        }

        var written = files.WriteText(repositoryRoot, path, original, executable: false);
        return written.IsSuccess
            ? [new InitMessage(InitOutcome.Changed, $"Removed Tenet's lines from {label}.")]
            : [new InitMessage(InitOutcome.Refused, written.Error.Message)];
    }

    // Every non-empty subset, keeping the order init uses.
    private static IEnumerable<IReadOnlyList<string>> Subsets(IReadOnlyList<string> hookNames) =>
        Enumerable.Range(1, (1 << hookNames.Count) - 1)
            .Select(mask => (IReadOnlyList<string>)[.. hookNames.Where((_, index) => (mask & (1 << index)) != 0)]);
}
