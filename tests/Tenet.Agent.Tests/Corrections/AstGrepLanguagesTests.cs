using Tenet.Agent.Corrections;

namespace Tenet.Agent.Tests.Corrections;

/// <summary>A silent correction's language: ast-grep 0.51.3's built-in language for the file extension (DECISIONS P2-29).</summary>
public sealed class AstGrepLanguagesTests
{
    [Theory]
    [InlineData("src/a.ts", "typescript")]
    [InlineData("src/a.mts", "typescript")]
    [InlineData("src/a.cts", "typescript")]
    [InlineData("src/a.tsx", "tsx")]
    [InlineData("src/a.js", "javascript")]
    [InlineData("src/a.jsx", "javascript")]
    [InlineData("src/a.mjs", "javascript")]
    [InlineData("src/a.cjs", "javascript")]
    [InlineData("app/main.py", "python")]
    [InlineData("app/types.pyi", "python")]
    [InlineData("BUILD.bazel", "python")]
    [InlineData("src/A.cs", "csharp")]
    [InlineData("main.go", "go")]
    [InlineData("lib.rs", "rust")]
    [InlineData("a.h", "c")]
    [InlineData("a.c++", "cpp")]
    [InlineData("run.sh", "bash")]
    [InlineData("main.tf", "hcl")]
    [InlineData("conf.yml", "yaml")]
    [InlineData("README.md", "markdown")]
    [InlineData("Token.sol", "solidity")]
    [InlineData("a.zig", "zig")]
    public void FR04_AKnownExtension_GivesItsAstGrepLanguage(string file, string language)
    {
        Assert.Equal(language, AstGrepLanguages.ForFile(file));
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("Makefile")]
    [InlineData("src/a.TS")]
    [InlineData("archive.tar.gz")]
    [InlineData("dir.ts/file")]
    public void AFileWithNoAstGrepLanguage_HasNone(string file)
    {
        Assert.Null(AstGrepLanguages.ForFile(file));
    }

    [Fact]
    public void TheTable_HasEveryBuiltInLanguageOfThePinnedAstGrep()
    {
        string[] expected =
        [
            "bash", "c", "cpp", "csharp", "css", "dart", "elixir", "go", "haskell", "hcl", "html", "java", "javascript",
            "json", "kotlin", "lua", "markdown", "nix", "php", "python", "ruby", "rust", "scala", "solidity", "swift",
            "tsx", "typescript", "yaml", "zig",
        ];

        Assert.Equal(expected, AstGrepLanguages.Names);
    }
}
