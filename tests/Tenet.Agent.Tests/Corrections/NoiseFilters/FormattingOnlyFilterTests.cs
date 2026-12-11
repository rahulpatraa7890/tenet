using Tenet.Agent.Corrections.NoiseFilters;

namespace Tenet.Agent.Tests.Corrections.NoiseFilters;

/// <summary>
/// <c>FormattingOnlyFilter</c>: equal after removing all whitespace, unifying quote characters, and comparing import lines
/// as a sorted set (SPEC.md §7.2; DECISIONS P2-5, P2-28).
/// </summary>
public sealed class FormattingOnlyFilterTests
{
    private readonly FormattingOnlyFilter filter = new();

    [Fact]
    public void FR04_WhitespaceOnlyChange_IsDropped()
    {
        var hunk = Hunks.Of(["if(a){", "return b;}"], ["if (a) {", "    return b;", "}", ""]);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void FR04_QuoteOnlyChange_IsDropped()
    {
        var hunk = Hunks.Of(["const s = 'x' + `y`;"], ["const s = \"x\" + \"y\";"]);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void FR04_ARealChange_IsKept()
    {
        var hunk = Hunks.Of(["const s = 'x';"], ["const s = 'y';"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void FR04_ReorderedTypeScriptImports_AreDropped()
    {
        var hunk = Hunks.Of(
            ["import { b } from 'b';", "import { a } from 'a';", "export { c } from 'c';", "run();"],
            ["export { c } from \"c\";", "import { a } from \"a\";", "import {b} from \"b\";", "run();"]);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void AnAddedImport_IsKept()
    {
        var hunk = Hunks.Of(["import a from 'a';"], ["import a from 'a';", "import b from 'b';"]);

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void ARepeatedImportLine_CountsOnce()
    {
        var hunk = Hunks.Of(["import a from 'a';"], ["import a from 'a';", "import a from 'a';"]);

        Assert.True(filter.Drops(hunk));
    }

    [Theory]
    [InlineData("const a = require('a');", "const b = require('b');")]
    [InlineData("let a = require('a');", "var b = require('b');")]
    [InlineData("require('a');", "require('b');")]
    public void ReorderedRequireLines_AreDropped(string first, string second)
    {
        var hunk = Hunks.Of([first, second, "run();"], [second, first, "run();"], file: "src/a.js");

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void ARequireCallInsideAnExpression_IsNotAnImportLine()
    {
        var hunk = Hunks.Of(["use(require('a'));", "use(require('b'));"], ["use(require('b'));", "use(require('a'));"], file: "src/a.js");

        Assert.False(filter.Drops(hunk));
    }

    [Fact]
    public void ReorderedPythonImports_AreDropped()
    {
        var hunk = Hunks.Of(
            ["import os", "from typing import List", "x = 1"],
            ["from typing import List", "import os", "x = 1"],
            file: "app/main.py");

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void ReorderedImportLines_InAFileWithNoImportRule_AreKept()
    {
        var hunk = Hunks.Of(["import a;", "import b;"], ["import b;", "import a;"], file: "src/A.java");

        Assert.False(filter.Drops(hunk));
    }

    [Theory]
    [InlineData("src/a.ts")]
    [InlineData("src/a.tsx")]
    [InlineData("src/a.js")]
    [InlineData("src/a.jsx")]
    [InlineData("src/a.mjs")]
    [InlineData("src/a.cjs")]
    public void EveryTypeScriptOrJavaScriptExtension_GetsTheImportRule(string file)
    {
        var hunk = Hunks.Of(["import a from 'a';", "import b from 'b';"], ["import b from 'b';", "import a from 'a';"], file);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void AnImportMovedBelowCode_IsDropped_BecauseImportLinesAreASet()
    {
        var hunk = Hunks.Of(["import a from 'a';", "run();"], ["run();", "import a from 'a';"]);

        Assert.True(filter.Drops(hunk));
    }

    // DECISIONS P2-28 (f): `import(` and `import.meta` are expressions, not import lines; so is `export … from` where
    // `from` is a name, not followed by a quote.
    [Theory]
    [InlineData("import('a');", "import('b');")]
    [InlineData("import.meta.a();", "import.meta.b();")]
    [InlineData("export const from = 1;", "export const to = 2;")]
    public void ExpressionsThatLookLikeImports_AreNotImportLines(string first, string second)
    {
        var hunk = Hunks.Of([first, second], [second, first]);

        Assert.False(filter.Drops(hunk));
    }

    [Theory]
    [InlineData("import 'side-effect';", "import a from 'a';")]
    [InlineData("import{a} from 'a';", "import * as b from 'b';")]
    [InlineData("import\"x\";", "export * from 'y';")]
    public void ImportKeywordFollowedByWhitespaceQuoteBraceOrStar_IsAnImportLine(string first, string second)
    {
        var hunk = Hunks.Of([first, second], [second, first]);

        Assert.True(filter.Drops(hunk));
    }

    // DECISIONS P2-28 (g): whitespace removal is literal, newlines included.
    [Fact]
    public void JoiningTwoLinesIntoOne_IsFormattingOnly()
    {
        var hunk = Hunks.Of(["call(a,", "  b);"], ["call(a, b);"]);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void AnIdentifierStartingWithImport_IsNotAnImportLine()
    {
        var hunk = Hunks.Of(["importer();", "other();"], ["other();", "importer();"]);

        Assert.False(filter.Drops(hunk));
    }
}
