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

    // A UTF-8 byte order mark before #! is not part of the interpreter line Tenet looks at.
    private const char ByteOrderMark = (char)0xFEFF;

    [Fact]
    public void FR16_ByteOrderMarkBeforeInterpreterLine_IsSkipped()
    {
        var script = ByteOrderMark + "#!/bin/sh\nnpm test\n";

        var inserted = MarkedLines.InsertAfterInterpreterLine(script, Line);

        Assert.Equal(ByteOrderMark + "#!/bin/sh\n" + Line + "\nnpm test\n", inserted);
        Assert.Equal(script, TextAssert.RemoveMarkedLines(inserted));
        Assert.True(MarkedLines.IsShellScript(script));
    }

    [Fact]
    public void FR16_ByteOrderMarkBeforeAPythonInterpreterLine_IsNotAShellScript()
    {
        Assert.False(MarkedLines.IsShellScript(ByteOrderMark + "#!/usr/bin/env python3\nimport sys\n"));
    }

    [Fact]
    public void FR16_Husky8LoaderLine_TenetGoesAfterIt()
    {
        const string script = "#!/usr/bin/env sh\n. \"$(dirname -- \"$0\")/_/husky.sh\"\n\nnpx lint-staged\n";

        Assert.Equal(
            "#!/usr/bin/env sh\n. \"$(dirname -- \"$0\")/_/husky.sh\"\n" + Line + "\n\nnpx lint-staged\n",
            MarkedLines.InsertAfterHuskyLoaderLine(script, Line));
        Assert.Equal("#!/bin/sh\n" + Line + "\nnpm test\n", MarkedLines.InsertAfterHuskyLoaderLine("#!/bin/sh\nnpm test\n", Line));
    }

    // Only a line that sources husky's own runner (`…/_/husky.sh`) is the loader; any other sourced script is not.
    [Theory]
    [InlineData("#!/bin/sh\n. ./not-husky.sh\nnpm test\n")]
    [InlineData("#!/bin/sh\n. ./husky.sh\nnpm test\n")]
    [InlineData("#!/bin/sh\n. \"$(dirname -- \"$0\")/_/husky.sh.bak\"\nnpm test\n")]
    [InlineData("#!/bin/sh\necho . \"$(dirname -- \"$0\")/_/husky.sh\"\nnpm test\n")]
    [InlineData("#!/bin/sh\n# . \"$(dirname -- \"$0\")/_/husky.sh\"\nnpm test\n")]
    public void FR16_OtherSourcedScripts_AreNotTheHuskyLoader(string script)
    {
        Assert.Equal(MarkedLines.InsertAfterInterpreterLine(script, Line), MarkedLines.InsertAfterHuskyLoaderLine(script, Line));
    }

    [Theory]
    [InlineData("#!/usr/bin/env sh\n. \"$(dirname -- \"$0\")/_/husky.sh\"\n")]
    [InlineData("#!/bin/sh\n. \"$(dirname \"$0\")/_/husky.sh\"\n")]
    [InlineData("#!/bin/sh\n  . '.husky/_/husky.sh'\n")]
    [InlineData("#!/bin/sh\n. .husky/_/husky.sh\n")]
    public void FR16_HuskyLoaderShapes_AreRecognised(string script)
    {
        // The loader is the script's last line, so Tenet's line comes right after it, at the end.
        Assert.Equal(script + Line + "\n", MarkedLines.InsertAfterHuskyLoaderLine(script, Line));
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

    // SPEC.md §7.15: uninstall removes exactly the line init inserted, whatever the script looked like.
    [Theory]
    [InlineData("#!/bin/sh\nnpm test\n")]
    [InlineData("#!/bin/sh\nnpm test")]
    [InlineData("#!/bin/sh\r\nnpm test\r\n")]
    [InlineData("#!/bin/sh")]
    [InlineData("#!/bin/sh\r")]
    [InlineData("﻿#!/bin/sh\nnpm test\n")]
    [InlineData("echo a \\")]
    [InlineData("")]
    [InlineData("\n\n")]
    public void FR20_RemoveLine_UndoesInsertAfterInterpreterLine(string existing)
    {
        var inserted = MarkedLines.InsertAfterInterpreterLine(existing, Line);

        Assert.Equal(existing, MarkedLines.RemoveExactLines(inserted, Line));
    }

    [Theory]
    [InlineData("#!/bin/sh\n. \"$(dirname -- \"$0\")/_/husky.sh\"\n\nnpx lint-staged\n")]
    [InlineData("#!/bin/sh\n. \"$(dirname \"$0\")/_/husky.sh\"")]
    public void FR20_RemoveLine_UndoesInsertAfterHuskyLoaderLine(string existing)
    {
        var inserted = MarkedLines.InsertAfterHuskyLoaderLine(existing, Line);

        Assert.Equal(existing, MarkedLines.RemoveExactLines(inserted, Line));
    }

    // Owner decision 2026-12-18 (DECISIONS T4.13-a1): a CR right before the LF is part of the line break, so init's line
    // in a hook script checked out with CRLF is still init's line. A CR anywhere else still makes the line differ (below).
    [Theory]
    [InlineData(Line + "\r\n", "")]
    [InlineData("#!/bin/sh\r\n" + Line + "\r\nnpm test\r\n", "#!/bin/sh\r\nnpm test\r\n")]
    [InlineData("#!/bin/sh\r\n" + Line + "\r\n" + Line + "\n", "#!/bin/sh\r\n")]
    public void FR20_RemoveLine_TakesAnExactLineEndingInCrlf(string script, string expected)
    {
        Assert.Equal(expected, MarkedLines.RemoveExactLines(script, Line));
    }

    // doctor compares init's line checked out with CRLF as the LF line init wrote; nothing else changes.
    [Theory]
    [InlineData("#!/bin/sh\r\n" + Line + "\r\nnpm test\r\n", "#!/bin/sh\r\n" + Line + "\nnpm test\r\n")]
    [InlineData("  " + Line + "\r\n", "  " + Line + "\r\n")]
    [InlineData(Line + " \r\n", Line + " \r\n")]
    [InlineData(Line + "\r", Line + "\r")]
    [InlineData("x" + Line + "\r\n", "x" + Line + "\r\n")]
    public void FR20_WithLfAfterExactLines_ChangesOnlyTheCrlfOfAnExactLine(string script, string expected)
    {
        Assert.Equal(expected, MarkedLines.WithLfAfterExactLines(script, Line));
    }

    [Theory]
    [InlineData("  " + Line + "\n")]
    [InlineData(Line + " \r\n")]
    [InlineData(Line + "\r\r\n")]
    [InlineData("\r" + Line + "\n")]
    [InlineData(Line + "\r")]
    [InlineData(Line + " \n")]
    [InlineData("tenet hook git pre-commit # tenet\n")]
    public void FR20_RemoveLine_KeepsALineThatDiffersInAnyByte(string script)
    {
        Assert.Equal(script, MarkedLines.RemoveExactLines(script, Line));
        Assert.Single(MarkedLines.MarkedLinesOf(script));
    }

    [Theory]
    [InlineData("a: 1\nb: 2\n")]
    [InlineData("a: 1\r\nb: 2")]
    [InlineData("a: 1\nb: 2")]
    [InlineData("")]
    public void FR20_RemoveMarkedLines_UndoesAnInsertionInTheFilesOwnLineBreaks(string existing)
    {
        var lineBreak = TextLines.LineBreakOf(existing);
        var atEnd = MarkedLines.Insert(existing, existing.Length, ["x: # tenet", "  y: 1 # tenet"], lineBreak);
        var atStart = MarkedLines.Insert(existing, 0, ["x: # tenet"], lineBreak);

        Assert.Equal(existing, MarkedLines.RemoveMarkedLines(atEnd));
        Assert.Equal(existing, MarkedLines.RemoveMarkedLines(atStart));
    }
}
