using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Config;

// git checks symbolic links out on Linux and macOS, so a repository can make `.tenet/config.yml` (or `.tenet`)
// point anywhere: /dev/zero, /dev/stdin, another user's file. A repo config path that is a link is refused (FR-19);
// the user config, which the user owns, may be a link.
// Creating a link needs developer mode or admin rights on Windows; where the OS refuses, the test is skipped with
// that reason, never passed silently.
public sealed class ConfigLinkTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void FR19_RepoConfigThatIsASymlink_IsRefused()
    {
        var target = folder.Write("elsewhere.yml", "version: 1\n");
        Directory.CreateDirectory(Path.Combine(folder.Path, ".tenet"));
        CreateLinkOrSkip(Path.Combine(folder.Path, ".tenet", "config.yml"), target, directory: false);

        AssertRefusedAsLink(new YamlRepoConfig(folder.Path).Load());
    }

    [Fact]
    public void FR19_RepoConfigFolderThatIsASymlink_IsRefused()
    {
        folder.Write(Path.Combine("elsewhere", "config.yml"), "version: 1\n");
        CreateLinkOrSkip(Path.Combine(folder.Path, ".tenet"), Path.Combine(folder.Path, "elsewhere"), directory: true);

        AssertRefusedAsLink(new YamlRepoConfig(folder.Path).Load());
    }

    // The user config is the user's own file, not repository data (SPEC.md §5.1). Dotfile managers (GNU stow,
    // chezmoi, Nix home-manager) often make it a link, so a link is followed there; the read is still bounded.
    [Fact]
    public void UserConfigThatIsASymlink_IsRead()
    {
        var target = folder.Write("elsewhere.yml", "version: 1\nllm:\n  provider: none\n");
        var path = Path.Combine(folder.Path, "config.yml");
        CreateLinkOrSkip(path, target, directory: false);

        var result = new YamlUserConfig(path).Load();

        Assert.Equal(LlmProvider.None, result.Value.Llm.Provider);
    }

    // A link that points at itself cannot be resolved: the user config cannot be read, and Load never throws.
    [Fact]
    public void UserConfigThatIsASelfLoopLink_CannotBeRead()
    {
        var path = Path.Combine(folder.Path, "config.yml");
        CreateLinkOrSkip(path, path, directory: false);

        var result = new YamlUserConfig(path).Load();

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains("cannot be read", result.Error.Message, StringComparison.Ordinal);
    }

    // A link whose target does not exist is a missing user config, not an empty (invalid) one.
    [Fact]
    public void UserConfigThatIsADanglingLink_IsMissing()
    {
        var path = Path.Combine(folder.Path, "config.yml");
        CreateLinkOrSkip(path, Path.Combine(folder.Path, "nothing-here.yml"), directory: false);

        var result = new YamlUserConfig(path).Load();

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.FileNotFound, result.Error.Code);
    }

    // The attack the review found: a committed link to an endless device. Refused before a single byte is read.
    [Fact]
    public void FR19_RepoConfigLinkedToDevZero_IsRefusedQuickly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no /dev/zero.");
        Directory.CreateDirectory(Path.Combine(folder.Path, ".tenet"));
        CreateLinkOrSkip(Path.Combine(folder.Path, ".tenet", "config.yml"), "/dev/zero", directory: false);

        AssertRefusedAsLink(new YamlRepoConfig(folder.Path).Load());
    }

    [Fact]
    public void RepoConfigThatIsAFolder_IsAConfigError()
    {
        Directory.CreateDirectory(Path.Combine(folder.Path, ".tenet", "config.yml"));

        var result = new YamlRepoConfig(folder.Path).Load();

        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains("folder, not a regular file", result.Error.Message, StringComparison.Ordinal);
    }

    private static void CreateLinkOrSkip(string path, string target, bool directory)
    {
        try
        {
            if (directory)
            {
                Directory.CreateSymbolicLink(path, target);
            }
            else
            {
                File.CreateSymbolicLink(path, target);
            }
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            Assert.Skip($"This OS refused to create a symbolic link ({exception.GetType().Name}): on Windows that needs developer mode or admin rights.");
        }
    }

    private static void AssertRefusedAsLink<T>(Result<T> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
        Assert.Contains("link", result.Error.Message, StringComparison.Ordinal);
    }
}
