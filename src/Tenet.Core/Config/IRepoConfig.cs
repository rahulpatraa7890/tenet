using Tenet.Core.Results;

namespace Tenet.Core.Config;

/// <summary>Loads and validates the repo config (SPEC.md §5.2), separately from the user config.</summary>
public interface IRepoConfig
{
    /// <summary>The validated repo config, or <see cref="ErrorCode.FileNotFound"/> or <see cref="ErrorCode.ConfigInvalid"/>.</summary>
    Result<RepoConfig> Load();
}
