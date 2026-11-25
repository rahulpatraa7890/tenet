namespace Tenet.Core.Init;

/// <summary>One line of the report of <c>tenet init</c>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Text">The line shown to the developer.</param>
public sealed record InitMessage(InitOutcome Outcome, string Text);
