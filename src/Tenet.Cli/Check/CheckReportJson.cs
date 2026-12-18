using System.Text.Json.Serialization;

namespace Tenet.Cli.Check;

/// <summary>
/// The JSON report of <c>tenet check --format json</c>, version 1 (DECISIONS W4-d T4.5 (5), W4-f T4.5-3; public contract,
/// R-VER-2). <c>rule_tests</c> is null unless <c>--ci</c> ran them.
/// </summary>
internal sealed record CheckReportJson(
    int Version,
    IReadOnlyList<CheckViolationJson> Violations,
    IReadOnlyList<CheckUnusedSuppressionJson> UnusedSuppressions,
    IReadOnlyList<CheckNoticeJson> Notices,
    CheckRuleTestsJson? RuleTests);

/// <summary>A warn or block violation: its id (for <c>tenet wrong</c>), rule, effective mode (<c>warn</c> or <c>block</c>), file, line and the rule's message.</summary>
internal sealed record CheckViolationJson(long Id, string RuleId, string Mode, string File, int Line, string Message);

/// <summary>A <c>tenet-ignore</c> comment whose rule no longer matches the next line (under <c>--all</c>).</summary>
internal sealed record CheckUnusedSuppressionJson(string File, int Line, string RuleId);

/// <summary>A notice about a file; line 0 is the whole file. A rule file that did not load is a notice with line 0.</summary>
internal sealed record CheckNoticeJson(string File, int Line, string Message);

/// <summary>The rule tests under <c>--ci</c>: how many rules passed, and the failures.</summary>
internal sealed record CheckRuleTestsJson(int Passed, IReadOnlyList<CheckRuleTestFailureJson> Failed);

/// <summary>A failed rule test: its rule id (null for a test file problem that belongs to no loaded rule) and its problems.</summary>
internal sealed record CheckRuleTestFailureJson(string? RuleId, IReadOnlyList<string> Problems);

/// <summary>Source-generated serialisation of the check report (R-AOT-3).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, WriteIndented = true)]
[JsonSerializable(typeof(CheckReportJson))]
internal sealed partial class CheckJsonContext : JsonSerializerContext;
