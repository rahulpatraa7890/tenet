using Tenet.Cli.Init;

namespace Tenet.Cli.Tests.Init;

// SPEC.md §7.11: an existing hook script is kept and Tenet's call is appended, with the `# tenet` marker and LF line
// ends. The way lines are added lets `tenet uninstall` (T1.17) restore the file byte for byte by removing marked lines.
public sealed class MarkedLinesTests
{
    private const string Line = "tenet hook git pre-commit # tenet";

    [Theory]
    [InlineData("#!/bin/sh\nnpm test\n", "#!/bin/sh\nnpm test\ntenet hook git pre-commit # tenet\n")]
    [InlineData("#!/bin/sh\nnpm test", "#!/bin/sh\nnpm test\ntenet hook git pre-commit # tenet")]
    [InlineData("#!/bin/sh\r\nnpm test\r\n", "#!/bin/sh\r\nnpm test\r\ntenet hook git pre-commit # tenet\n")]
    [InlineData("", "tenet hook git pre-commit # tenet\n")]
    public void FR16_Append_KeepsWhatWasThereAndAddsOneLfLine(string existing, string expected)
    {
        Assert.Equal(expected, MarkedLines.Append(existing, [Line]));
    }

    [Theory]
    [InlineData("#!/bin/sh\nnpm test\n")]
    [InlineData("#!/bin/sh\nnpm test")]
    [InlineData("#!/bin/sh\r\nnpm test\r\n")]
    [InlineData("")]
    [InlineData("\n\n")]
    public void FR20_AppendThenRemoveMarkedLines_RestoresTheExactText(string existing)
    {
        var appended = MarkedLines.Append(existing, [Line, "tenet hook git post-commit # tenet"]);

        Assert.Equal(existing, TextAssert.RemoveMarkedLines(appended));
    }

    [Fact]
    public void FR20_InsertedLinesInTheMiddle_RemoveToTheExactText()
    {
        const string text = "a:\n  b: 1\nc: 2\n";

        var inserted = MarkedLines.Insert(text, text.IndexOf("c:", StringComparison.Ordinal), ["  d: 3 # tenet"], "\n");

        Assert.Equal("a:\n  b: 1\n  d: 3 # tenet\nc: 2\n", inserted);
        Assert.Equal(text, TextAssert.RemoveMarkedLines(inserted));
    }

    [Fact]
    public void Insert_AtTheEndOfTextWithoutAFinalLineBreak_StartsANewLine()
    {
        const string text = "a: 1";

        var inserted = MarkedLines.Insert(text, text.Length, ["b: 2 # tenet"], "\r\n");

        Assert.Equal("a: 1\r\nb: 2 # tenet", inserted);
        Assert.Equal(text, TextAssert.RemoveMarkedLines(inserted));
    }

    [Theory]
    [InlineData("#!/bin/sh\ntenet hook git pre-commit # tenet\n", true)]
    [InlineData("#!/bin/sh\n  tenet hook git pre-commit   # tenet  \r\n", true)]
    [InlineData("#!/bin/sh\ntenet hook git pre-commit\n", false)]
    [InlineData("#!/bin/sh\ntenet hook git post-commit # tenet\n", false)]
    [InlineData("#!/bin/sh\necho tenet hook git pre-commit # tenets\n", false)]
    public void HasMarkedLine_FindsOnlyAMarkedLineWithTheCommand(string text, bool expected)
    {
        Assert.Equal(expected, MarkedLines.HasMarkedLine(text, "tenet hook git pre-commit"));
    }

    [Theory]
    [InlineData("#!/bin/sh\n", true)]
    [InlineData("#!/usr/bin/env bash\n", true)]
    [InlineData("#!/usr/bin/env -S bash -e\n", true)]
    [InlineData("#!/bin/zsh -e\n", true)]
    [InlineData("npm test\n", true)]
    [InlineData("", true)]
    [InlineData("#!/usr/bin/env python3\nimport sys\n", false)]
    [InlineData("#!/usr/bin/node\n", false)]
    [InlineData("#!/usr/bin/env pwsh\n", false)]
    public void IsShellScript_AcceptsPosixShellsAndScriptsWithoutAnInterpreterLine(string text, bool expected)
    {
        Assert.Equal(expected, MarkedLines.IsShellScript(text));
    }
}
