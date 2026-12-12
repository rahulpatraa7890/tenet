namespace Tenet.Core.Handoff;

/// <summary>
/// What <see cref="IAgentsBlockWriter"/> did, and how many rule files did not load (so are not listed). Only the count is
/// given: file names are repository text, and <c>tenet doctor</c> names them.
/// </summary>
/// <param name="Outcome">What happened to <c>AGENTS.md</c>.</param>
/// <param name="RuleFilesNotLoaded">The number of rule files that did not load.</param>
public sealed record AgentsBlockWrite(AgentsBlockOutcome Outcome, int RuleFilesNotLoaded);
