namespace Tenet.Core.Checks;

/// <summary>
/// Renders the failure message of SPEC.md §4.3 (FR-11; DECISIONS T4.4-a): one block per violation inside a fixed
/// template, at most 10 blocks and under 8,000 characters, the rest summarised. It renders exactly the violations given.
/// </summary>
public interface IFailureMessageRenderer
{
    /// <summary>The message for <paramref name="audience"/>; an empty string when <paramref name="items"/> is empty.</summary>
    string Render(IReadOnlyList<FailureMessageItem> items, FailureAudience audience);
}
