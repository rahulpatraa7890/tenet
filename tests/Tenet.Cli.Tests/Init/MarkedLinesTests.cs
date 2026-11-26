using Tenet.Cli.Init;

namespace Tenet.Cli.Tests.Init;

// SPEC.md §7.11 (owner decision 2026-11-26): an existing hook script is kept and Tenet's line is inserted right after
// its `#!` line (at the top when it has none), never appended, with the `# tenet` marker and an LF line end. Only
// whole lines are inserted, so `tenet uninstall` (T1.17) restores the file byte for byte by removing marked lines.
public sealed class MarkedLinesTests
{
    private const string Line = "tenet hook git pre-commit || exit $? # tenet";

    [Theory]
    [InlineData("#!/bin/sh\nnpm test\n", "#!/bin/sh\ntenet hook git pre-commit || exit $? # tenet\nnpm test\n")]
    [InlineData("#!/bin/sh\nnpm test\nexit 0", "#!/bin/sh\ntenet hook git pre-commit || exit $? # tenet\nnpm test\nexit 0")]
    [InlineData("#!/bin/sh\r\nnpm test\r\n", "#!/bin/sh\r\ntenet hook git pre-commit || exit $? # tenet\nnpm test\r\n")]
    [InlineData("npm test\n", "tenet hook git pre-commit || exit $? # tenet\nnpm test\n")]
    [InlineData("#!/bin/sh", "#!/bin/sh\ntenet hook git pre-commit || exit $? # tenet")]
    [InlineData("", "tenet hook git pre-commit || exit $? # tenet\n")]
    public void FR16_InsertAfterInterpreterLine_PutsTenetFirstAndKeepsEverything(string existing, string expected)
    {
        Assert.Equal(expected, MarkedLines.InsertAfterInterpreterLine(existing, Line));
    }

    [Theory]
    [InlineData("#!/bin/sh\nnpm test\n")]
    [InlineData("#!/bin/sh\nnpm test")]
    [InlineData("#!/bin/sh\r\nnpm test\r\n")]
    [InlineData("#!/bin/sh")]
    [InlineData("echo a \\")]
    [InlineData("")]
    [InlineData("\n\n")]
    public void FR20_InsertThenRemoveMarkedLines_RestoresTheExactText(string existing)
    {
        var inserted = MarkedLines.InsertAfterInterpreterLine(existing, Line);

        Assert.Equal(existing, TextAssert.RemoveMarkedLines(inserted));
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
    [InlineData("#!/bin/sh\n# tenet hook git pre-commit # tenet\n", false)]
    [InlineData("#!/bin/sh\n  #tenet hook git pre-commit || exit $? # tenet\n", false)]
    [InlineData("#!/bin/sh\necho x; tenet hook git pre-commit # tenet\n", false)]
    [InlineData("#!/bin/sh\ntenet hook git pre-commit || exit $? # tenet\n", true)]
    public void HasMarkedLine_FindsOnlyAMarkedLineThatRunsTheCommand(string text, bool expected)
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
