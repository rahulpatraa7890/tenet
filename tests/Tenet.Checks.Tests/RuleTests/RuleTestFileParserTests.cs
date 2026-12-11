using Tenet.Checks.RuleTests;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.RuleTests;

// SPEC.md §5.4 and DECISIONS P3-3 (a): a rule test file is data only (FR-18, FR-19). Every hostile fixture is refused with
// a config error that names the file and no value (R-ERR-5).
public sealed class RuleTestFileParserTests
{
    private const string Id = "db-via-repository";
    private const string Secret = "sk-ant-api03-SECRETVALUE0123456789";

    private const string Valid =
        """
        id: db-via-repository
        valid:        # code the rule must NOT match
          - |
            import { orderRepository } from "../repositories/orders";
        invalid:      # code the rule MUST match
          - |
            import { db } from "../db";
          - "db.query(1);"

        """;

    [Fact]
    public void FR18_TheSpecExample_Loads()
    {
        var tests = Parse(Valid).Value;

        Assert.Equal(Id, tests.Id);
        Assert.Equal(["import { orderRepository } from \"../repositories/orders\";\n"], tests.Valid);
        Assert.Equal(["import { db } from \"../db\";\n", "db.query(1);"], tests.Invalid);
    }

    [Fact]
    public void FR18_AnEmptyValidList_Loads()
    {
        var tests = Parse("id: db-via-repository\nvalid: []\ninvalid: [\"db.query(1);\"]\n").Value;

        Assert.Empty(tests.Valid);
        Assert.Single(tests.Invalid);
    }

    [Fact]
    public void FR18_AByteOrderMarkAndCrlfLineEnds_Load()
    {
        var tests = Parse("﻿" + Valid.ReplaceLineEndings("\r\n")).Value;

        Assert.Equal(2, tests.Invalid.Count);
    }

    [Fact]
    public void FR18_ACaseWithACarriageReturnAndATab_Loads()
    {
        var tests = Parse("id: db-via-repository\nvalid: []\ninvalid: [\"db.query(1);\\r\\n\\tx();\"]\n").Value;

        Assert.Equal("db.query(1);\r\n\tx();", Assert.Single(tests.Invalid));
    }

    [Theory]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: []\n", "'invalid'")]
    [InlineData("id: db-via-repository\ninvalid: [\"x\"]\n", "'valid'")]
    [InlineData("id: db-via-repository\nvalid: []\n", "'invalid'")]
    [InlineData("valid: []\ninvalid: [\"x\"]\n", "'id'")]
    [InlineData("id: other-rule\nvalid: []\ninvalid: [\"x\"]\n", "'id'")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [\"x\"]\nfix: y\n", "unknown key")]
    [InlineData("id: db-via-repository\nvalid: x\ninvalid: [\"x\"]\n", "'valid'")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [\"\"]\n", "'invalid'")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [42]\n", "'invalid'")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [null]\n", "'invalid'")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [[\"x\"]]\n", "'invalid'")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [\"a\\u0007b\"]\n", "control character")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [\"a\\u001bb\"]\n", "control character")]
    public void FR19_AMalformedTestFile_IsRefused_WithAReason(string text, string reason)
    {
        var parsed = Parse(text);

        Assert.False(parsed.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, parsed.Error.Code);
        Assert.StartsWith(".tenet/rules/tests/db-via-repository.test.yml:", parsed.Error.Message, StringComparison.Ordinal);
        Assert.Contains(reason, parsed.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("id: &a db-via-repository\nvalid: []\ninvalid: [\"x\"]\n")]
    [InlineData("id: db-via-repository\nvalid: &v []\ninvalid: *v\n")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [!!str x]\n")]
    [InlineData("id: db-via-repository\nvalid: []\ninvalid: [\"x\"]\n---\nid: db-via-repository\n")]
    [InlineData("- db-via-repository\n")]
    [InlineData("id: db-via-repository\nid: db-via-repository\nvalid: []\ninvalid: [\"x\"]\n")]
    public void FR19_AnchorsAliasesTagsAndOtherShapes_AreRefused(string text) =>
        Assert.Equal(ErrorCode.ConfigInvalid, Parse(text).Error.Code);

    // P3-3 (a): 1–100 invalid and 0–100 valid cases.
    [Fact]
    public void FR19_MoreThan100Cases_AreRefused()
    {
        var hundred = string.Join(", ", Enumerable.Repeat("\"x\"", 100));
        var more = string.Join(", ", Enumerable.Repeat("\"x\"", 101));

        Assert.True(Parse($"id: {Id}\nvalid: [{hundred}]\ninvalid: [{hundred}]\n").IsSuccess);
        Assert.Contains("'valid'", Parse($"id: {Id}\nvalid: [{more}]\ninvalid: [\"x\"]\n").Error.Message, StringComparison.Ordinal);
        Assert.Contains("'invalid'", Parse($"id: {Id}\nvalid: []\ninvalid: [{more}]\n").Error.Message, StringComparison.Ordinal);
    }

    // P3-3 (a): a case is at most 64 KiB of UTF-8 (here 'é' is two bytes, so the limit is counted in bytes).
    [Fact]
    public void FR19_ACaseOver64KiB_IsRefused()
    {
        var limit = new string('é', 32 * 1024);

        Assert.True(Parse($"id: {Id}\nvalid: []\ninvalid: [\"{limit}\"]\n").IsSuccess);
        Assert.Contains("65536", Parse($"id: {Id}\nvalid: []\ninvalid: [\"{limit}x\"]\n").Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR19_NestingDeeperThan32Levels_IsRefused()
    {
        var deep = new string('[', 40) + new string(']', 40);

        Assert.Equal(ErrorCode.ConfigInvalid, Parse($"id: {Id}\nvalid: []\ninvalid: {deep}\n").Error.Code);
    }

    // R-ERR-5: a refused value is never echoed, not even a key.
    [Fact]
    public void FR19_ARefusedFile_DoesNotEchoTheValue()
    {
        Assert.DoesNotContain(Secret, Parse($"id: {Id}\nvalid: []\ninvalid: [\"{Secret}\\u0007\"]\n").Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, Parse($"id: {Id}\nvalid: []\ninvalid: [\"x\"]\n{Secret}: 1\n").Error.Message, StringComparison.Ordinal);
    }

    private static Result<RuleTestFile> Parse(string text) => RuleTestFileParser.Parse(text, Id);
}
