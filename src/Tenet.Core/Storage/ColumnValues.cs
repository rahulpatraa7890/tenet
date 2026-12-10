using Tenet.Core.Domain;

namespace Tenet.Core.Storage;

/// <summary>The stored text of every enum column of ARCHITECTURE.md §5, matching the CHECK constraints of the migrations.</summary>
internal static class ColumnValues
{
    public static readonly EnumColumn<AiTool> AiTool = new(
        (Domain.AiTool.ClaudeCode, "claude-code"),
        (Domain.AiTool.Cursor, "cursor"));

    public static readonly EnumColumn<SessionStatus> SessionStatus = new(
        (Domain.SessionStatus.Active, "active"),
        (Domain.SessionStatus.Ended, "ended"));

    public static readonly EnumColumn<EventKind> EventKind = new(
        (Domain.EventKind.UserMessage, "user_msg"),
        (Domain.EventKind.AiMessage, "ai_msg"),
        (Domain.EventKind.ToolCall, "tool_call"),
        (Domain.EventKind.Edit, "edit"));

    public static readonly EnumColumn<AiEditSource> AiEditSource = new(
        (Domain.AiEditSource.Live, "live"),
        (Domain.AiEditSource.History, "history"));

    public static readonly EnumColumn<CorrectionSource> CorrectionSource = new(
        (Domain.CorrectionSource.Chat, "chat"),
        (Domain.CorrectionSource.SilentGit, "silent_git"));

    public static readonly EnumColumn<ClusterStatus> ClusterStatus = new(
        (Domain.ClusterStatus.Open, "open"),
        (Domain.ClusterStatus.Proposed, "proposed"),
        (Domain.ClusterStatus.Closed, "closed"));
}
