namespace Tenet.Core.Tests.Architecture;

/// <summary>R-ARCH-8: every project file in the repository obeys R-ARCH-1 and R-ARCH-2.</summary>
public sealed class ArchitectureTests
{
    [Fact]
    public void RArch8_EveryProjectFile_FollowsReferenceRules()
    {
        var root = RepositoryRoot.Find();
        var projects = ProjectFileReader.ReadAll(root);

        Assert.NotEmpty(projects);
        Assert.Empty(ArchitectureRules.Check(projects));
    }
}
