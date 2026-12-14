using Tenet.Checks.FailureMessages;
using Tenet.Core.Checks;
using Tenet.Core.Redaction;
using static VerifyXunit.Verifier;

namespace Tenet.Checks.Tests.FailureMessages;

// SPEC.md §4.3 and DECISIONS T4.4-a: the failure message shown to the model (agent hooks) and to a developer
// (pre-commit, tenet check), its fixed template and its cap of 10 blocks and under 8,000 characters.
public sealed class FailureMessageRendererTests
{
    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    private readonly FailureMessageRenderer renderer = new();

    [Fact]
    public void FR11_ModelMessage_IsTheSpecExample()
    {
        var message = renderer.Render([Example()], FailureAudience.Model);

        Assert.Equal(
            "tenet: 1 rule broken\n" +
            "[db-via-repository] src/routes/payments.ts:14\n" +
            "  Database access belongs in src/repositories/. Move this call into a repository\n" +
            "  function and call that from the route.\n",
            message);
    }

    [Fact]
    public void FR11_DeveloperMessage_EndsEachBlockWithTheFalseAlarmLine()
    {
        var message = renderer.Render([Example(), Item(7, "no-console-log", "src/a.ts", 3, "Use the logger.")], FailureAudience.Developer);

        Assert.Equal(
            "tenet: 2 rules broken\n" +
            "[no-console-log] src/a.ts:3\n" +
            "  Use the logger.\n" +
            "  False alarm? tenet wrong 7 --reason mismatch|not-wanted\n" +
            "[db-via-repository] src/routes/payments.ts:14\n" +
            "  Database access belongs in src/repositories/. Move this call into a repository\n" +
            "  function and call that from the route.\n" +
            "  False alarm? tenet wrong 42 --reason mismatch|not-wanted\n",
            message);
    }

    // Only a developer marks a violation wrong, so the line never reaches a model.
    [Fact]
    public void FR11_ModelMessage_NeverHasTheFalseAlarmLine()
    {
        var items = Enumerable.Range(1, 12).Select(i => Item(i, "rule-" + i, "src/f.ts", i, "Write it this way.")).ToList();

        var message = renderer.Render(items, FailureAudience.Model);

        Assert.DoesNotContain("False alarm", message, StringComparison.Ordinal);
        Assert.DoesNotContain("tenet wrong", message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR11_NoViolations_GiveAnEmptyMessage()
    {
        Assert.Equal(string.Empty, renderer.Render([], FailureAudience.Model));
        Assert.Equal(string.Empty, renderer.Render([], FailureAudience.Developer));
    }

    // R-CODE-12: by file, then line, then rule id, ordinal; the mode plays no part.
    [Fact]
    public void FR11_Blocks_AreOrderedByFileThenLineThenRuleId()
    {
        var items = new[]
        {
            Item(1, "b-rule", "src/b.ts", 2, "m"),
            Item(2, "a-rule", "src/b.ts", 2, "m"),
            Item(3, "a-rule", "src/b.ts", 10, "m"),
            Item(4, "z-rule", "src/B.ts", 99, "m"),
            Item(5, "a-rule", "src/a.ts", 5, "m"),
        };

        var message = renderer.Render(items, FailureAudience.Model);

        var heads = message.Split('\n').Where(line => line.StartsWith('[')).ToList();
        Assert.Equal(["[z-rule] src/B.ts:99", "[a-rule] src/a.ts:5", "[a-rule] src/b.ts:2", "[b-rule] src/b.ts:2", "[a-rule] src/b.ts:10"], heads);
    }

    [Fact]
    public void FR11_AtMostTenBlocks_TheRestAreSummarised()
    {
        var items = Enumerable.Range(1, 12).Select(i => Item(i, "rule-" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture), "src/f.ts", 1, "Write it this way.")).ToList();

        var message = renderer.Render(items, FailureAudience.Developer);

        Assert.StartsWith("tenet: 12 rules broken\n", message, StringComparison.Ordinal);
        Assert.Equal(10, message.Split('\n').Count(line => line.StartsWith('[')));
        Assert.Contains("[rule-10] src/f.ts:1\n", message, StringComparison.Ordinal);
        Assert.DoesNotContain("[rule-11]", message, StringComparison.Ordinal);
        Assert.EndsWith("  False alarm? tenet wrong 10 --reason mismatch|not-wanted\n… and 2 more (run tenet check)\n", message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR11_ExactlyTenBlocks_HaveNoSummary()
    {
        var items = Enumerable.Range(1, 10).Select(i => Item(i, "rule", "src/f.ts", i, "Write it this way.")).ToList();

        var message = renderer.Render(items, FailureAudience.Model);

        Assert.DoesNotContain("more (run tenet check)", message, StringComparison.Ordinal);
        Assert.Equal(10, message.Split('\n').Count(line => line.StartsWith('[')));
    }

    // R-SEC-12: the whole message stays under 8,000 characters, whole blocks only.
    [Theory]
    [InlineData(FailureAudience.Model)]
    [InlineData(FailureAudience.Developer)]
    public void FR11_LongBlocks_StayUnder8000Characters_AndAreNeverCut(FailureAudience audience)
    {
        var message500 = string.Concat(Enumerable.Repeat("Use the repository. ", 25));
        var items = Enumerable.Range(1, 15)
            .Select(i => Item(i, "rule-" + i.ToString("D2", System.Globalization.CultureInfo.InvariantCulture), "src/" + new string('d', 900) + "/f.ts", 1, message500))
            .ToList();

        var message = renderer.Render(items, audience);

        Assert.True(message.Length < 8000, $"length {message.Length}");
        var shown = message.Split('\n').Count(line => line.StartsWith('['));
        Assert.InRange(shown, 1, 9);
        Assert.Equal(shown, message.Split('\n').Count(line => line == "  " + message500));
        Assert.EndsWith($"… and {15 - shown} more (run tenet check)\n", message, StringComparison.Ordinal);
        Assert.Contains($"[rule-{shown:D2}]", message, StringComparison.Ordinal);
        Assert.DoesNotContain($"[rule-{shown + 1:D2}]", message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR11_FirstBlockTooLong_GivesTheHeaderAndTheSummaryOnly()
    {
        var items = new[] { Item(1, "a-rule", "src/" + new string('d', 9000) + ".ts", 1, "m"), Item(2, "b-rule", "src/z.ts", 1, "m") };

        var message = renderer.Render(items, FailureAudience.Model);

        Assert.Equal("tenet: 2 rules broken\n… and 2 more (run tenet check)\n", message);
    }

    // "Under 8,000": a message of 7,999 characters is shown whole; one more character and its block goes into the summary.
    [Theory]
    [InlineData(7999, false)]
    [InlineData(8000, true)]
    public void FR11_Cap_IsStrictlyUnder8000Characters(int fullLength, bool summarised)
    {
        var fixedPart = "tenet: 1 rule broken\n".Length + "[r] src/".Length + ".ts:1\n".Length + "  m\n".Length;
        var item = Item(1, "r", "src/" + new string('d', fullLength - fixedPart) + ".ts", 1, "m");

        var message = renderer.Render([item], FailureAudience.Model);

        if (summarised)
        {
            Assert.Equal("tenet: 1 rule broken\n… and 1 more (run tenet check)\n", message);
        }
        else
        {
            Assert.Equal(fullLength, message.Length);
        }
    }

    // The room kept for the summary line counts: a block that fits alone does not fit when a summary must follow it.
    [Fact]
    public void FR11_RoomIsKeptForTheSummaryLine()
    {
        const string summary = "… and 1 more (run tenet check)\n";
        var header = "tenet: 2 rules broken\n";
        var fixedPart = header.Length + "[a] src/".Length + ".ts:1\n".Length + "  m\n".Length;
        var first = Item(1, "a", "src/" + new string('d', 7999 - fixedPart - summary.Length + 1) + ".ts", 1, "m");
        var second = Item(2, "b", "src/z.ts", 1, "m");

        var message = renderer.Render([first, second], FailureAudience.Model);

        Assert.Equal(header + "… and 2 more (run tenet check)\n", message);
    }

    // DECISIONS T4.4-a (3): a file name cannot forge a block or hide text; it is escaped the doctor way.
    [Theory]
    [InlineData(FailureAudience.Model)]
    [InlineData(FailureAudience.Developer)]
    public void FR11_FilePath_IsEscapedLikeDoctor(FailureAudience audience)
    {
        var item = Item(1, "r", "src/x.ts\n[evil] y.ts:1\u202E\u001B[2J", 4, "m");

        var message = renderer.Render([item], audience);

        Assert.Contains("[r] src/x.ts\\x0A[evil] y.ts:1\\u{202E}\\x1B[2J:4\n", message, StringComparison.Ordinal);
        Assert.Single(message.Split('\n'), line => line.StartsWith('['));
    }

    [Fact]
    public void FR11_MessageLines_AreIndented_EmptyLinesStayEmpty_TrailingLineFeedsDropped()
    {
        var message = renderer.Render([Item(1, "r", "src/a.ts", 1, "First line.\n\n\tThen this.\n")], FailureAudience.Model);

        Assert.Equal("tenet: 1 rule broken\n[r] src/a.ts:1\n  First line.\n\n  \tThen this.\n", message);
    }

    // DECISIONS T4.4-b: a `message: |` block scalar ends with a line feed; it leaves no empty line between blocks and
    // the message still ends with exactly one line feed.
    [Theory]
    [InlineData(FailureAudience.Model)]
    [InlineData(FailureAudience.Developer)]
    public void FR11_YamlBlockScalarMessage_LeavesNoEmptyLine(FailureAudience audience)
    {
        const string blockScalar = "Use the repository.\nNever call the database from a route.\n";
        var items = new[] { Item(1, "a", "src/a.ts", 1, blockScalar), Item(2, "b", "src/b.ts", 2, blockScalar) };

        var message = renderer.Render(items, audience);

        Assert.DoesNotContain("\n\n", message, StringComparison.Ordinal);
        Assert.EndsWith(audience == FailureAudience.Model ? "  Never call the database from a route.\n" : "not-wanted\n", message, StringComparison.Ordinal);
    }

    // DECISIONS T4.4-b: every trailing line feed is dropped (a `|+` block scalar keeps them all).
    [Fact]
    public void FR11_SeveralTrailingLineFeeds_AreAllDropped()
    {
        var message = renderer.Render([Item(1, "r", "src/a.ts", 1, "Use the logger.\n\n\n")], FailureAudience.Model);

        Assert.Equal("tenet: 1 rule broken\n[r] src/a.ts:1\n  Use the logger.\n", message);
    }

    // R-TEST-5: both variants are kept as Verify snapshots.
    [Theory]
    [InlineData(FailureAudience.Model)]
    [InlineData(FailureAudience.Developer)]
    public Task FR11_Message_MatchesTheSnapshot(FailureAudience audience)
    {
        var items = Enumerable.Range(1, 11)
            .Select(i => Item(100 + i, i % 2 == 0 ? "no-console-log" : "db-via-repository", "src/routes/r" + (i % 3) + ".ts", i, i % 2 == 0 ? "Use logger.info from src/log.ts instead of console.log." : "Database access belongs in src/repositories/. Move this call into a repository\nfunction and call that from the route."))
            .ToList();

        return Verify(renderer.Render(items, audience)).UseFileName("FailureMessage." + audience.ToString().ToLowerInvariant());
    }

    private static FailureMessageItem Example() =>
        Item(42, "db-via-repository", "src/routes/payments.ts", 14, "Database access belongs in src/repositories/. Move this call into a repository\nfunction and call that from the route.");

    private static FailureMessageItem Item(long id, string ruleId, string file, int line, string message) =>
        new(id, ruleId, Redactor.Redact(file), line, Redactor.Redact(message));
}
