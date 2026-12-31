using System.Collections.Frozen;
using System.Globalization;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Parses and validates the text of one rule file (SPEC.md §5.3; FR-19, R-SEC-11; DECISIONS P3-1). The file is data
/// only: exactly the fields of §5.3, each in its format, a built-in ast-grep language and a rule object made only of
/// ast-grep's own keys. Anything else is a config error and the rule is not loaded.
/// </summary>
internal static class RuleFileParser
{
    private const string Engine = "ast-grep";
    private const string DateFormat = "yyyy-MM-dd";

    private static readonly FrozenSet<string> TopKeys = new[]
    {
        "id", "summary", "rationale", "mode", "learned_from", "backtest", "approved_by", "approved_at", "check", "message",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> CheckKeys = new[] { "engine", "language", "files", "rule", "fix" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> BacktestKeys = new[] { "past_catches", "current_hits" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The rule in <paramref name="text"/>, read from <c>.tenet/rules/&lt;<paramref name="id"/>&gt;.yml</c>; the
    /// file's <c>id</c> must equal <paramref name="id"/>, a slug the caller has checked.
    /// </summary>
    public static Result<RuleFile> Parse(string text, string id)
    {
        var label = new RuleFileLabel(id);

        // Some Windows editors start UTF-8 files with a byte order mark; one at the very start is dropped (P3-1 p).
        var document = RuleYamlDocument.Load(text.StartsWith('﻿') ? text[1..] : text, label);
        if (!document.IsSuccess)
        {
            return Result<RuleFile>.Failure(document.Error);
        }

        var root = document.Value;
        var reader = new RuleFieldReader(label);
        var top = reader.Fields(root, "the rule file", TopKeys);
        if (reader.Error is null && !(top.ContainsKey("approved_by") && top.ContainsKey("approved_at")))
        {
            reader.Fail(root.Start, "'approved_by' and 'approved_at' are both required: a rule is loaded only once a developer approved it (R-SEC-7).");
        }

        var fileId = reader.Scalar(reader.Required(top, root, "id"), "id");
        if (reader.Error is null && fileId != id)
        {
            reader.Fail(top["id"].Start, "'id' must equal the file name without '.yml'.");
        }

        var summary = reader.Prose(reader.Required(top, root, "summary"), "summary", RuleTextRules.OneLine(RuleFileLimits.MaxSummary));
        var rationale = reader.Prose(reader.Required(top, root, "rationale"), "rationale", RuleTextRules.LongText(RuleFileLimits.MaxRationale));
        var mode = reader.Text(reader.Required(top, root, "mode"), "mode", text => RuleModes.Parse(text) is null ? "must be off, shadow, warn or block." : null);
        var origins = RuleOriginReader.Read(reader, reader.Required(top, root, "learned_from"));
        var backtest = ReadBacktest(reader, reader.Required(top, root, "backtest"));
        var approvedBy = reader.Prose(reader.Required(top, root, "approved_by"), "approved_by", RuleTextRules.OneLine(RuleFileLimits.MaxName));
        var approvedAt = reader.Text(reader.Required(top, root, "approved_at"), "approved_at", text => ParseDate(text) is null ? "must be a date written yyyy-MM-dd." : null);
        var (check, fix) = ReadCheck(reader, reader.Required(top, root, "check"), id);
        var message = reader.Prose(reader.Required(top, root, "message"), "message", RuleTextRules.LongText(RuleFileLimits.MaxMessage));

        return reader.Error is { } error
            ? Result<RuleFile>.Failure(error)
            : Result<RuleFile>.Success(new RuleFile(
                id, summary, rationale, RuleModes.Parse(mode)!.Value, origins, backtest, approvedBy, ParseDate(approvedAt)!.Value, check!, fix, message));
    }

    private static RuleBacktest ReadBacktest(RuleFieldReader reader, YamlNode? node)
    {
        var fields = reader.Fields(node, "backtest", BacktestKeys);
        return new RuleBacktest(
            reader.Integer(reader.Required(fields, node, "past_catches"), "past_catches", 0, RuleFileLimits.MaxBacktestCount),
            reader.Integer(reader.Required(fields, node, "current_hits"), "current_hits", 0, RuleFileLimits.MaxBacktestCount));
    }

    /// <summary>The <c>check</c> mapping of a rule file or a rule pack (SPEC.md §5.3, §5.8), with the optional fix.</summary>
    internal static (RuleCheck? Check, string? Fix) ReadCheck(RuleFieldReader reader, YamlNode? node, string id)
    {
        var fields = reader.Fields(node, "check", CheckKeys);
        reader.Text(reader.Required(fields, node, "engine"), "engine", text => text == Engine ? null : "must be ast-grep, the only check engine of v1.");
        var language = reader.Text(
            reader.Required(fields, node, "language"),
            "language",
            text => AstGrepLanguages.Names.Contains(text, StringComparer.Ordinal) ? null : "must be one of ast-grep's built-in languages, by its canonical lowercase name.");
        var files = reader.List(reader.Required(fields, node, "files"), "files", 1, RuleFileLimits.MaxGlobs)
            .Select(glob => reader.Text(glob, "files", RuleGlobs.Check))
            .ToList();
        var fix = fields.TryGetValue("fix", out var fixNode)
            ? reader.Prose(fixNode, "fix", RuleTextRules.LongText(RuleFileLimits.MaxFix))
            : null;
        var ruleNode = reader.Required(fields, node, "rule");
        if (reader.Error is not null || ruleNode is null)
        {
            return (null, fix);
        }

        if (RuleObjectSchema.Check(ruleNode, reader.Label) is { } invalid)
        {
            reader.Fail(invalid);
            return (null, fix);
        }

        var rule = RuleObjectJson.ToJson(ruleNode, reader.Label);
        if (!rule.IsSuccess)
        {
            reader.Fail(rule.Error);
            return (null, fix);
        }

        return (new RuleCheck(id, language, files, rule.Value), fix);
    }

    private static DateOnly? ParseDate(string text) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}
