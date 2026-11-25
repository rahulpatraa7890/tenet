using Tenet.Core.Results;

namespace Tenet.Core.Config;

/// <summary>Loads and validates the user config (SPEC.md §5.1), separately from the repo config.</summary>
public interface IUserConfig
{
    /// <summary>The validated user config, or <see cref="ErrorCode.FileNotFound"/> or <see cref="ErrorCode.ConfigInvalid"/>.</summary>
    Result<UserConfig> Load();
}
