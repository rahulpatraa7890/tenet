using Tenet.Core.Git;

namespace Tenet.Core.Init;

/// <summary>A repository and where git runs its hooks.</summary>
/// <param name="RepositoryRoot">Full path of the top folder of the repository.</param>
/// <param name="Location">Where git runs the hooks, as git reports it.</param>
public sealed record GitHookSite(string RepositoryRoot, GitHooksLocation Location);
