using System.Text.Json;
using Tenet.Core.Checks;

namespace Tenet.Core.Tests.Checks;

// SPEC.md §7.6 (DECISIONS P3-6 (c), (d)): a file belongs to a rule when one of its globs matches the whole path and the
// file's extension has the rule's language. The glob semantics themselves are proved against ast-grep in
// Tenet.Checks.Tests (RuleFileMatcherContractTests).
public sealed class RuleFileMatcherTests
{
    [Theory]
    [InlineData("src/a.ts", true)]
    [InlineData("a.ts", true)]
    [InlineData("src/a.tsx", false)]
    [InlineData("src/a.js", false)]
    [InlineData("src/a", false)]
    public void FR08_AFileMustMatchAGlob_AndHaveTheRulesLanguage(string path, bool expected) =>
        Assert.Equal(expected, RuleFileMatcher.For(Rule("typescript", "**")).Matches(path));

    [Fact]
    public void FR08_AnyOfTheGlobs_IsEnough() =>
        Assert.True(RuleFileMatcher.For(Rule("typescript", "lib/*.ts", "src/*.ts")).Matches("src/a.ts"));

    [Theory]
    [InlineData("[a")]
    [InlineData("{a")]
    public void FR08_AGlobTenetCannotRead_MatchesNothing(string glob)
    {
        var matcher = RuleFileMatcher.For(Rule("typescript", glob, "src/*.ts"));

        Assert.False(matcher.Matches("a.ts"));
        Assert.True(matcher.Matches("src/a.ts"));
    }

    [Fact]
    public void FR08_RegexCharactersInAGlob_AreLiteral()
    {
        var matcher = RuleFileMatcher.For(Rule("typescript", "a.(b)|c+.ts"));

        Assert.True(matcher.Matches("a.(b)|c+.ts"));
        Assert.False(matcher.Matches("aX(b)|c+.ts"));
    }

    [Fact]
    public void FR08_ALineBreakInAPath_IsMatchedLikeAnyCharacter() =>
        Assert.True(RuleFileMatcher.For(Rule("typescript", "a?b.ts")).Matches("a\nb.ts"));

    // ast-grep 0.51.3, measured (DECISIONS P3-6 (d)): an empty alternative is dropped, so `a{b,}.ts` is `a{b}.ts` and
    // `a{}.ts` is `a.ts`; `**/` at the start of an alternative matches zero or more folders.
    [Theory]
    [InlineData("a{b,}.ts", "ab.ts", true)]
    [InlineData("a{b,}.ts", "a.ts", false)]
    [InlineData("a{}.ts", "a.ts", true)]
    [InlineData("{,x}a.ts", "a.ts", false)]
    [InlineData("{**/a,b}.ts", "a.ts", true)]
    [InlineData("{**/a,b}.ts", "x/y/a.ts", true)]
    [InlineData("{b,**/a}.ts", "x/a.ts", true)]
    [InlineData("{b,**/a}.ts", "xa.ts", false)]
    public void FR08_Alternatives_FollowAstGrep(string glob, string path, bool expected) =>
        Assert.Equal(expected, RuleFileMatcher.For(Rule("typescript", glob)).Matches(path));

    // DECISIONS P3-6 (d): a backslash is a literal character, never an escape.
    [Fact]
    public void FR08_ABackslash_IsLiteral()
    {
        var matcher = RuleFileMatcher.For(Rule("typescript", @"a\*.ts"));

        Assert.True(matcher.Matches(@"a\b.ts"));
        Assert.False(matcher.Matches("a*.ts"));
    }

    private static RuleCheck Rule(string language, params string[] globs)
    {
        using var document = JsonDocument.Parse("""{"pattern": "foo()"}""");
        return new RuleCheck("r", language, globs, document.RootElement.Clone());
    }
}
