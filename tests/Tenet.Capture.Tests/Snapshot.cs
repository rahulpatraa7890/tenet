using System.Globalization;
using System.Text;
using Tenet.Core.Capture;

namespace Tenet.Capture.Tests;

/// <summary>Renders a parse result as plain text for a Verify snapshot, one block per event, in transcript order.</summary>
internal static class Snapshot
{
    public static string Of(TranscriptParseResult result, bool withOffsets)
    {
        var text = new StringBuilder();
        foreach (var transcriptEvent in result.Events)
        {
            text.Append(CultureInfo.InvariantCulture, $"{transcriptEvent.Kind} at {transcriptEvent.Timestamp:O}\n");
            AppendFields(text, transcriptEvent);
            text.Append('\n');
        }

        foreach (var warning in result.Warnings)
        {
            text.Append(CultureInfo.InvariantCulture, $"Warning: {warning.Reason} at byte {warning.LineOffset}\n");
        }

        if (withOffsets)
        {
            text.Append(CultureInfo.InvariantCulture, $"Next offset: {result.NextOffset}\n");
        }

        return text.ToString();
    }

    private static void AppendFields(StringBuilder text, TranscriptEvent transcriptEvent)
    {
        switch (transcriptEvent)
        {
            case UserMessageEvent user:
                AppendBlock(text, "Text", user.Text);
                break;
            case AiMessageEvent ai:
                text.Append(CultureInfo.InvariantCulture, $"  Model: {ai.Model}\n");
                AppendBlock(text, "Text", ai.Text);
                break;
            case ToolCallEvent call:
                text.Append(CultureInfo.InvariantCulture, $"  Model: {call.Model}\n  Tool: {call.ToolName}\n");
                AppendBlock(text, "Input", call.InputJson);
                break;
            case AiEditEvent edit:
                text.Append(CultureInfo.InvariantCulture, $"  Model: {edit.Model}\n  Tool: {edit.ToolName}\n  File: {edit.FilePath}\n");
                AppendBlock(text, "Replaced", edit.ReplacedText ?? "(whole file)");
                AppendBlock(text, "Written", edit.WrittenText);
                break;
            default:
                throw new InvalidOperationException($"No snapshot format for {transcriptEvent.GetType().Name}.");
        }
    }

    // Line endings inside the text are shown, so a snapshot can tell CRLF content from LF content.
    private static void AppendBlock(StringBuilder text, string label, string value)
    {
        text.Append(CultureInfo.InvariantCulture, $"  {label}:\n");
        foreach (var line in value.Replace("\r", "\\r", StringComparison.Ordinal).Split('\n'))
        {
            text.Append(line.Length == 0 ? "    |\n" : $"    | {line}\n");
        }
    }
}
