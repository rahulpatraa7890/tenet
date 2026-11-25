using Tenet.Core.Config.Yaml;
using Tenet.Core.Results;
using YamlDotNet.RepresentationModel;

namespace Tenet.Core.Config;

/// <summary>
/// Reads the repo config from <c>.tenet/config.yml</c> (SPEC.md §5.2). The file comes from an untrusted repository:
/// a key that would choose LLM settings, an endpoint, a key or a command is refused with an explanation (FR-19), and
/// every other unknown key is a config error.
/// </summary>
/// <param name="repositoryRoot">Full path of the top folder of the repository.</param>
public sealed class YamlRepoConfig(string repositoryRoot) : IRepoConfig
{
    private const string Label = ".tenet/config.yml";

    /// <inheritdoc />
    public Result<RepoConfig> Load()
    {
        // git checks symbolic links out, so a repository could point its config at /dev/zero, /dev/stdin or another
        // file. Both the `.tenet` folder and the file must be real, not links (FR-19).
        var folder = Path.Combine(repositoryRoot, ".tenet");
        var file = Path.Combine(folder, "config.yml");
        if ((ConfigYamlFile.RefuseLink(new DirectoryInfo(folder), Label) ?? ConfigYamlFile.RefuseLink(new FileInfo(file), Label)) is { } link)
        {
            return Result<RepoConfig>.Failure(link);
        }

        var text = ConfigYamlFile.ReadText(file, Label);
        if (!text.IsSuccess)
        {
            return Result<RepoConfig>.Failure(text.Error);
        }

        var root = ConfigYamlFile.ParseRoot(text.Value, Label);
        if (!root.IsSuccess)
        {
            return Result<RepoConfig>.Failure(root.Error);
        }

        if (ForbiddenRepoKeys.FindFirst(root.Value) is { } forbiddenKey)
        {
            return Result<RepoConfig>.Failure(ConfigYamlFile.Invalid(Label, Explain(forbiddenKey)));
        }

        var document = ConfigYamlFile.Deserialize<RepoConfigDocument>(text.Value, Label);
        return document.IsSuccess
            ? RepoConfigMapper.Map(document.Value, Label)
            : Result<RepoConfig>.Failure(document.Error);
    }

    private static string Explain(YamlScalarNode key) =>
        $"{ForbiddenRepoKeys.Describe(key)} is not allowed in the repo config. A repository is untrusted, so it "
        + "cannot choose the LLM provider, endpoint, models or API key, or name a command to run. "
        + @"Put LLM settings in your user config (%APPDATA%\tenet\config.yml on Windows, "
        + "~/.config/tenet/config.yml elsewhere) and API keys in environment variables (FR-19).";
}
