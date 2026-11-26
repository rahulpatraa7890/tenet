using System.Globalization;
using System.Text;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// Reads the project's <c>.claude/settings.json</c> and finds Tenet's hook entries in it (SPEC.md §3.1, §7.11), for
/// <c>tenet init</c>, which adds the missing ones, and <c>tenet doctor</c>, which reports what is missing or differs
/// (§7.13, §7.14). The exact command string is an entry's Tenet marker, because JSON has no comments (R-SEC-15).
/// </summary>
internal static class ClaudeCodeSettings
{
    /// <summary>The file's path as shown to the developer.</summary>
    public const string Label = ".claude/settings.json";

    // Any command that runs Tenet's hook verb, however it is written.
    private const string TenetHookCommand = "tenet hook";

    /// <summary>The full path of the file in <paramref name="repositoryRoot"/>.</summary>
    public static string PathIn(string repositoryRoot) => Path.Combine(repositoryRoot, ".claude", "settings.json");

    /// <summary>
    /// The settings in <paramref name="text"/>: a JSON object whose <c>hooks</c>, if present, is an object, with no member
    /// name used twice in the root or anywhere below <c>hooks</c>. JSON.parse keeps the last of two equal names, so an
    /// entry in the first would never run; such a file is ambiguous. A failure's message is the reason only.
    /// </summary>
    public static Result<ClaudeCodeSettingsOutline> Parse(string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        var bomLength = utf8.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        var outline = JsonOutline.Parse(utf8, bomLength);
        if (!outline.IsSuccess)
        {
            return Result<ClaudeCodeSettingsOutline>.Failure(outline.Error);
        }

        if (outline.Value is not JsonOutlineObject root)
        {
            return Invalid("it is not a JSON object");
        }

        var hooks = root.Find("hooks")?.Value;
        if ((root.DuplicateName() ?? hooks?.FirstDuplicateName()) is not null)
        {
            // The name is not repeated: it comes from the repository and could carry terminal control text.
            return Invalid("a name appears more than once in one object");
        }

        return hooks is null or JsonOutlineObject
            ? Result<ClaudeCodeSettingsOutline>.Success(new ClaudeCodeSettingsOutline(utf8, root, hooks as JsonOutlineObject))
            : Invalid("its 'hooks' is not an object");
    }

    /// <summary>
    /// Exact: a group with exactly the entry's matcher holds a handler that is exactly what Tenet writes. Different: some
    /// handler of the entry's event runs Tenet's command (ignoring surrounding spaces) but differs in type, timeout,
    /// matcher or spacing, even when an exact one is there too: Claude Code would run both.
    /// </summary>
    public static ClaudeCodeEntryState Find(JsonOutlineObject? hooks, ClaudeCodeHookEntry entry)
    {
        var sawExact = false;
        var sawDifferent = false;
        foreach (var (group, handler, command) in Handlers(hooks?.Find(entry.Event)?.Value))
        {
            if (command.Trim() != entry.Command)
            {
                continue;
            }

            var exact = command == entry.Command
                && handler.Find("type")?.Value is JsonOutlineValue { Text: "command" }
                && handler.Find("timeout")?.Value is JsonOutlineValue { Literal: { } timeout }
                && timeout == HookCommand.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)
                && (group.Find("matcher")?.Value is JsonOutlineValue { Text: var matcher } ? matcher == entry.Matcher : entry.Matcher is null);
            sawExact |= exact;
            sawDifferent |= !exact;
        }

        return sawDifferent ? ClaudeCodeEntryState.Different : sawExact ? ClaudeCodeEntryState.Exact : ClaudeCodeEntryState.Missing;
    }

    /// <summary>
    /// How many handlers run a <c>tenet hook</c> command that is none of <paramref name="entries"/> of their event: an
    /// unknown event word, extra shell text, or Tenet's command under another event. Tenet never writes such an entry.
    /// </summary>
    public static int CountForeignTenetCommands(JsonOutlineObject? hooks, IReadOnlyList<ClaudeCodeHookEntry> entries) =>
        hooks?.Members.Sum(member => Handlers(member.Value).Count(handler =>
            handler.Command.Contains(TenetHookCommand, StringComparison.Ordinal)
            && !entries.Any(entry => entry.Event == member.Name && entry.Command == handler.Command.Trim()))) ?? 0;

    /// <summary>What Tenet writes for <paramref name="entry"/>, said when an entry differs from it.</summary>
    public static string Differs(ClaudeCodeHookEntry entry) =>
        $"the {entry.Event} entry running `{entry.Command}` is not exactly what Tenet writes "
        + $"(type \"command\", \"timeout\": {HookCommand.TimeoutSeconds}"
        + (entry.Matcher is { } matcher ? $", matcher \"{matcher}\"" : ", no matcher") + ")";

    // Every handler object with a string command, in the groups of one event's value. It takes the value, not the event
    // name: looking each name up again would make a scan over every event quadratic in their number.
    private static IEnumerable<(JsonOutlineObject Group, JsonOutlineObject Handler, string Command)> Handlers(JsonOutlineNode? eventValue)
    {
        if (eventValue is not JsonOutlineArray groups)
        {
            yield break;
        }

        foreach (var group in groups.Items.OfType<JsonOutlineObject>())
        {
            if (group.Find("hooks")?.Value is not JsonOutlineArray handlers)
            {
                continue;
            }

            foreach (var handler in handlers.Items.OfType<JsonOutlineObject>())
            {
                if (handler.Find("command")?.Value is JsonOutlineValue { Text: { } command })
                {
                    yield return (group, handler, command);
                }
            }
        }
    }

    private static Result<ClaudeCodeSettingsOutline> Invalid(string reason) =>
        Result<ClaudeCodeSettingsOutline>.Failure(new Error(ErrorCode.FileNotEditable, reason));
}

/// <summary>A parsed <c>.claude/settings.json</c>: its UTF-8 bytes, the root object and its <c>hooks</c> object, if any.</summary>
internal sealed record ClaudeCodeSettingsOutline(byte[] Utf8, JsonOutlineObject Root, JsonOutlineObject? Hooks);

/// <summary>Whether one of Tenet's Claude Code hook entries is in the settings (<see cref="ClaudeCodeSettings.Find"/>).</summary>
internal enum ClaudeCodeEntryState
{
    /// <summary>No handler of the event runs Tenet's command.</summary>
    Missing,

    /// <summary>Exactly what Tenet writes is there, and nothing that differs.</summary>
    Exact,

    /// <summary>A handler runs Tenet's command but differs from what Tenet writes.</summary>
    Different,
}
