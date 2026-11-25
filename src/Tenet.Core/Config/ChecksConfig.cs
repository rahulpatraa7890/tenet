namespace Tenet.Core.Config;

/// <summary>The <c>checks</c> section of the repo config (SPEC.md §5.2).</summary>
/// <param name="TimeoutMs">Time limit for one check run, in milliseconds.</param>
/// <param name="ChangedLinesOnly">Report only hits on changed lines.</param>
public sealed record ChecksConfig(int TimeoutMs, bool ChangedLinesOnly);
