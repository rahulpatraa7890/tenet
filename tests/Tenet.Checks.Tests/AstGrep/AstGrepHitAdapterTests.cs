using Tenet.Checks.AstGrep;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.AstGrep;

/// <summary>
/// The adapter's path handling on both OS settings (SPEC.md §1, §7.8; DECISIONS P3-2 i): backslashes are separators
/// only on Windows; elsewhere a backslash is part of a file name and is kept.
/// </summary>
public sealed class AstGrepHitAdapterTests
{
    [Fact]
    public void OnWindows_ABackslashPath_IsTheRequestedFileWithForwardSlashes()
    {
        var result = AstGrepHitAdapter.ReadFiles(HitLine("src\\\\routes\\\\a.ts"), ["src/routes/a.ts"], windowsPaths: true);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("r", "src/routes/a.ts", 1)], result.Value);
    }

    [Fact]
    public void OnWindows_ARequestedBackslashPath_IsReportedWithForwardSlashes()
    {
        var result = AstGrepHitAdapter.ReadFiles(HitLine("src\\\\a.ts"), ["src\\a.ts"], windowsPaths: true);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("r", "src/a.ts", 1)], result.Value);
    }

    [Fact]
    public void ElsewhereABackslash_IsPartOfTheFileName()
    {
        var result = AstGrepHitAdapter.ReadFiles(HitLine("odd\\\\name.ts"), ["odd\\name.ts"], windowsPaths: false);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("r", "odd\\name.ts", 1)], result.Value);
    }

    [Fact]
    public void ElsewhereABackslashPath_IsNotTheForwardSlashFile()
    {
        var result = AstGrepHitAdapter.ReadFiles(HitLine("src\\\\a.ts"), ["src/a.ts"], windowsPaths: false);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    [Fact]
    public void SnippetHits_HaveNoFile()
    {
        var result = AstGrepHitAdapter.ReadSnippet(HitLine("STDIN"));

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("r", string.Empty, 1)], result.Value);
    }

    // SPEC.md §7.8 step 2; DECISIONS W4-f T4.15-1, T4.3-6: a hit of a rule run with its fix carries ast-grep's replacement.
    [Fact]
    public void FR24_AHitWithAReplacement_CarriesIt()
    {
        var line = """{"range":{"start":{"line":0,"column":0}},"file":"a.ts","ruleId":"r","replacement":"logger.info(x)"}""" + "\n";

        var result = AstGrepHitAdapter.ReadFiles(line, ["a.ts"], windowsPaths: false);

        Assert.True(result.IsSuccess);
        Assert.Equal([new Hit("r", "a.ts", 1, "logger.info(x)")], result.Value);
    }

    [Fact]
    public void FR24_AReplacementThatIsNotText_IsCheckEngineFailed()
    {
        var line = """{"range":{"start":{"line":0,"column":0}},"file":"a.ts","ruleId":"r","replacement":42}""" + "\n";

        var result = AstGrepHitAdapter.ReadFiles(line, ["a.ts"], windowsPaths: false);

        Assert.Equal(ErrorCode.CheckEngineFailed, result.Error.Code);
    }

    private static string HitLine(string file) =>
        $$$"""{"range":{"start":{"line":0,"column":0}},"file":"{{{file}}}","ruleId":"r"}""" + "\n";
}
