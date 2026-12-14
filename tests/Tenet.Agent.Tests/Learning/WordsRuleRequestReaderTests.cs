using Tenet.Agent.Learning;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Learning;

// SPEC.md §7.17 step 1 and DECISIONS P3-11 (j), (n): the statement (not blank, at most 500 characters) and each example
// file (at most learning.max_correction_lines lines and 4,000 characters, read with a 64 KiB cap through the guarded
// reader, which refuses links) are redacted first and checked on the redacted text. A refusal is ExampleInvalid or the
// reader's own error, and never echoes the text.
public sealed class WordsRuleRequestReaderTests
{
    private const int MaxLines = 3;
    private const string Key = "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWx-0123456789AB";

    private static readonly string Folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tenet-words"));
    private static readonly string Bad = Path.Combine(Folder, "bad.ts");
    private static readonly string Good = Path.Combine(Folder, "good.ts");

    private readonly FakeFiles files = new();
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    [Fact]
    public void FR22_TheStatementAndTheExampleFiles_AreRead_AndRedacted()
    {
        files.Add(Bad, "const key = '" + Key + "';\n");
        files.Add(Good, "orders.list();\n");

        var read = Reader().Read("Never hard-code " + Key, Bad, Good);

        Assert.DoesNotContain(Key, read.Value.Statement.Value, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, read.Value.Bad!.Value, StringComparison.Ordinal);
        Assert.Equal("orders.list();\n", read.Value.Good!.Value);
        Assert.All(files.Reads, read => Assert.Equal((Folder, 64 * 1024), (read.BaseFolder, read.MaxBytes)));
    }

    [Fact]
    public void FR22_WithoutExampleFiles_OnlyTheStatementIsRead()
    {
        var read = Reader().Read("Use the repository layer.", null, null);

        Assert.Equal(("Use the repository layer.", (Redacted<string>?)null, (Redacted<string>?)null), (read.Value.Statement.Value, read.Value.Bad, read.Value.Good));
        Assert.Empty(files.Reads);
    }

    public static TheoryData<string> BadStatements() => new() { "", "   ", new string('x', 501) };

    [Theory]
    [MemberData(nameof(BadStatements))]
    public void FR22_ABlankOrOverLongStatement_IsRefused(string statement)
    {
        var read = Reader().Read(statement, null, null);

        Assert.Equal(ErrorCode.ExampleInvalid, read.Error.Code);
    }

    public static TheoryData<string> BadExamples() => new() { "1\n2\n3\n4", new string('x', 4001), " \n", "" };

    // SPEC.md §10 FR-22: an example file over the line cap is refused.
    [Theory]
    [MemberData(nameof(BadExamples))]
    public void FR22_AnExampleFileOverItsLimits_OrBlank_IsRefused(string text)
    {
        files.Add(Good, text);

        var read = Reader().Read("Use the repository layer.", null, Good);

        Assert.Equal(ErrorCode.ExampleInvalid, read.Error.Code);
        Assert.DoesNotContain("xxxx", read.Error.Message, StringComparison.Ordinal);
    }

    // The limits apply to the redacted text: exactly MaxLines lines with a trailing line break fit.
    [Fact]
    public void FR22_AnExampleOfExactlyTheLineLimit_Fits()
    {
        files.Add(Bad, "1\r\n2\r\n3\r\n");

        Assert.True(Reader().Read("Use the repository layer.", Bad, null).IsSuccess);
    }

    [Fact]
    public void FR22_AMissingExampleFile_IsRefused()
    {
        var read = Reader().Read("Use the repository layer.", Bad, null);

        Assert.Equal(ErrorCode.FileNotFound, read.Error.Code);
    }

    [Fact]
    public void FR22_AnExampleFileTheGuardedReaderRefuses_IsRefused()
    {
        files.Refuse(Bad);

        var read = Reader().Read("Use the repository layer.", Bad, null);

        Assert.Equal(ErrorCode.PathIsLink, read.Error.Code);
    }

    private WordsRuleRequestReader Reader() => new(files, redactor, MaxLines);

    private sealed class FakeFiles : IGuardedFiles
    {
        private readonly Dictionary<string, string> texts = new(StringComparer.Ordinal);
        private readonly HashSet<string> refused = new(StringComparer.Ordinal);

        public List<(string BaseFolder, string Path, int MaxBytes)> Reads { get; } = [];

        public void Add(string path, string text) => texts[path] = text;

        public void Refuse(string path) => refused.Add(path);

        public Result<string?> ReadText(string baseFolder, string path, int maxBytes)
        {
            Reads.Add((baseFolder, path, maxBytes));
            return refused.Contains(path)
                ? Result<string?>.Failure(new Error(ErrorCode.PathIsLink, "a link"))
                : Result<string?>.Success(texts.GetValueOrDefault(path));
        }

        public Result WriteText(string baseFolder, string path, string text, bool executable) =>
            throw new InvalidOperationException("The reader never writes.");

        public Result CreateText(string baseFolder, string path, string text) =>
            throw new InvalidOperationException("The reader never writes.");
    }
}
