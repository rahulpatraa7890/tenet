using Tenet.Cli.Init;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Init;

// The YAML hook configs come from the repository: shapes Tenet cannot edit safely are refused with a clear reason.
public sealed class YamlOutlineTests
{
    [Fact]
    public void Parse_TooDeep_IsRefusedWithTheDepthInTheMessage()
    {
        var text = string.Concat(Enumerable.Repeat("- ", 80)) + "x\n";

        var result = YamlOutline.Parse(text, "lefthook.yml");

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileNotEditable, result.Error.Code);
        Assert.Contains("nested more than 64 levels", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_ExplicitDocumentEnd_IsRefused()
    {
        var result = YamlOutline.Parse("a: 1\n...\n", "lefthook.yml");

        Assert.False(result.IsSuccess);
        Assert.Contains("document end marker", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_NonTextKey_IsRefusedWithItsReason()
    {
        var result = YamlOutline.Parse("? [a, b]\n: 1\n", "lefthook.yml");

        Assert.False(result.IsSuccess);
        Assert.Contains("key that is not plain text", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pre-commit: 1\npre-commit: 2\n")]
    [InlineData("a:\n  b: 1\n  b: 2\n")]
    [InlineData("- {x: 1, x: 2}\n")]
    public void Parse_DuplicateKeyInAMapping_IsRefused(string text)
    {
        var result = YamlOutline.Parse(text, "lefthook.yml");

        Assert.False(result.IsSuccess);
        Assert.Contains("appears more than once", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_RecordsAnchorsAliasesAndMergeKeys()
    {
        var result = YamlOutline.Parse("a: &x\n  b: 1\nc:\n  <<: *x\n", "lefthook.yml");

        var root = Assert.IsType<YamlOutlineMapping>(result.Value);
        Assert.True(Assert.IsType<YamlOutlineMapping>(root.Find("a")!.Value).HasAnchor);
        var c = Assert.IsType<YamlOutlineMapping>(root.Find("c")!.Value);
        Assert.True(c.SharesContent);
        Assert.True(Assert.IsType<YamlOutlineScalar>(c.Entries[0].Value).IsAlias);
    }
}
