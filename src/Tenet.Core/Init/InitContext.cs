using Tenet.Core.Config;

namespace Tenet.Core.Init;

/// <summary>What every step of <c>tenet init</c> works on.</summary>
/// <param name="RepositoryRoot">Full path of the top folder of the repository.</param>
/// <param name="Config">The repo config, which says which hooks are on (SPEC.md §5.2).</param>
/// <param name="NoHooks">True for <c>tenet init --no-hooks</c>: no tool hook and no git hook is written.</param>
public sealed record InitContext(string RepositoryRoot, RepoConfig Config, bool NoHooks);
