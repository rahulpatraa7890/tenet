using Tenet.Core.Config.Yaml;
using Tenet.Core.Results;

namespace Tenet.Core.Config;

/// <summary>
/// Reads the user config from its YAML file (SPEC.md §5.1). An unknown key is a config error; there is no key for an
/// API key, which is read from environment variables only (R-SEC-2).
/// </summary>
/// <param name="path">Full path of the user config file (<see cref="UserConfigPath"/>).</param>
public sealed class YamlUserConfig(string path) : IUserConfig
{
    /// <inheritdoc />
    public Result<UserConfig> Load()
    {
        var text = ConfigYamlFile.ReadText(path, path);
        if (!text.IsSuccess)
        {
            return Result<UserConfig>.Failure(text.Error);
        }

        var root = ConfigYamlFile.ParseRoot(text.Value, path);
        if (!root.IsSuccess)
        {
            return Result<UserConfig>.Failure(root.Error);
        }

        var document = ConfigYamlFile.Deserialize<UserConfigDocument>(text.Value, path);
        return document.IsSuccess
            ? UserConfigMapper.Map(document.Value, path)
            : Result<UserConfig>.Failure(document.Error);
    }
}
