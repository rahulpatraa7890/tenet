namespace Tenet.Agent.Corrections;

/// <summary>Lines <paramref name="First"/> to <paramref name="Last"/> (0-based, both included) of a text.</summary>
internal sealed record LineSpan(int First, int Last)
{
    /// <summary>The number of lines in the span.</summary>
    public int Count => Last - First + 1;
}
