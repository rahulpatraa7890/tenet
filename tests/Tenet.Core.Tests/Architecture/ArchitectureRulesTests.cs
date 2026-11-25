namespace Tenet.Core.Tests.Architecture;

public sealed class ArchitectureRulesTests
{
    private static ProjectFile Project(string name, string[]? projects = null, string[]? packages = null) =>
        new(name, projects ?? [], packages ?? []);

    [Fact]
    public void AllowedReference_HasNoViolation()
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Agent", ["Tenet.Core", "Tenet.Checks"])]);

        Assert.Empty(violations);
    }

    [Fact]
    public void RArch1_ForbiddenProjectReference_IsAViolation()
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Checks", ["Tenet.Core", "Tenet.Capture"])]);

        var violation = Assert.Single(violations);
        Assert.Contains("Tenet.Checks", violation);
        Assert.Contains("Tenet.Capture", violation);
    }

    [Fact]
    public void RArch1_CoreReferencesNothing()
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Core", ["Tenet.Capture"])]);

        Assert.Single(violations);
    }

    [Fact]
    public void RArch1_UnknownProject_IsAViolation()
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Mcp")]);

        Assert.Contains("Tenet.Mcp", Assert.Single(violations));
    }

    [Fact]
    public void RArch1_TestProject_MayReferenceProjectUnderTestAndCore()
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Capture.Tests", ["Tenet.Capture", "Tenet.Core"])]);

        Assert.Empty(violations);
    }

    [Fact]
    public void RArch1_TestProject_ReferencingAnotherProject_IsAViolation()
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Capture.Tests", ["Tenet.Capture", "Tenet.Agent"])]);

        Assert.Contains("Tenet.Agent", Assert.Single(violations));
    }

    [Theory]
    [InlineData("Microsoft.Extensions.AI")]
    [InlineData("Microsoft.Extensions.AI.OpenAI")]
    [InlineData("Anthropic.SDK")]
    [InlineData("OpenAI")]
    [InlineData("Azure.AI.OpenAI")]
    [InlineData("OllamaSharp")]
    public void RArch2_LlmPackageInDeterministicProject_IsAViolation(string package)
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Hooks", ["Tenet.Core"], [package])]);

        Assert.Contains(package, Assert.Single(violations));
    }

    [Fact]
    public void RArch2_LlmPackageInAgent_IsAllowed()
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Agent", ["Tenet.Core"], ["Microsoft.Extensions.AI"])]);

        Assert.Empty(violations);
    }

    [Fact]
    public void RArch2_PackageThatOnlySharesAPrefixWord_IsNotAViolation()
    {
        var violations = ArchitectureRules.Check([Project("Tenet.Core", [], ["OpenAIish.Tools"])]);

        Assert.Empty(violations);
    }
}
