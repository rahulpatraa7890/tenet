using Tenet.Core.Capture;
using Tenet.Core.Redaction;

namespace Tenet.Capture.Ingest;

/// <summary>
/// The <c>events.payload_json</c> of each event kind (ARCHITECTURE.md §5): a JSON object of that kind's fields. Each
/// field is redacted on its own, so a secret is found in its own text, line breaks included, before JSON escapes them;
/// <see cref="RedactedJson"/> then assembles the object without a second pass (SPEC.md §7.1 step 6, R-SEC-1).
/// </summary>
internal static class EventPayload
{
    /// <summary><c>{text}</c></summary>
    public static Redacted<string> UserMessage(IRedactor redactor, UserMessageEvent user) =>
        new RedactedJson().Add("text", redactor.Redact(user.Text)).Build();

    /// <summary><c>{model,text}</c></summary>
    public static Redacted<string> AiMessage(IRedactor redactor, AiMessageEvent ai) =>
        new RedactedJson().Add("model", redactor.Redact(ai.Model)).Add("text", redactor.Redact(ai.Text)).Build();

    /// <summary><c>{model,tool,input}</c>; the input is the tool's input JSON, each of its strings redacted on its own.</summary>
    public static Redacted<string> ToolCall(IRedactor redactor, ToolCallEvent call) => ToolCall(
        redactor.Redact(call.Model), redactor.Redact(call.ToolName), RedactedJson.RedactEachString(redactor, call.InputJson));

    /// <summary>
    /// The tool call kept for an edit outside the repository (SPEC.md §7.1 step 6): its model and tool only, with an
    /// empty input, so neither the outside path nor the text written there is stored.
    /// </summary>
    public static Redacted<string> OutsideEdit(IRedactor redactor, AiEditEvent edit) =>
        ToolCall(redactor.Redact(edit.Model), redactor.Redact(edit.ToolName), redactor.Redact("{}"));

    /// <summary><c>{model,tool,file,replaced|null,written,replace_all}</c>, from the edit's already redacted fields.</summary>
    public static Redacted<string> Edit(RedactedEdit edit) => new RedactedJson()
        .Add("model", edit.Model)
        .Add("tool", edit.ToolName)
        .Add("file", edit.File)
        .Add("replaced", edit.ReplacedText)
        .Add("written", edit.WrittenText)
        .Add("replace_all", edit.ReplaceAll)
        .Build();

    private static Redacted<string> ToolCall(Redacted<string> model, Redacted<string> tool, Redacted<string> input) =>
        new RedactedJson().Add("model", model).Add("tool", tool).Add("input", input).Build();
}
