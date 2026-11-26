namespace Tenet.Core.Init;

/// <summary>What every step of <c>tenet uninstall</c> works on.</summary>
/// <param name="RepositoryRoot">Full path of the top folder of the repository.</param>
/// <param name="Installed">
/// What <c>.tenet/installed.yml</c> says <c>init</c> created (SPEC.md §7.11), once that record has been checked: empty when
/// there is none or it cannot be trusted. Only these may be deleted, and only when nothing but Tenet's content is left.
/// </param>
public sealed record UninstallContext(string RepositoryRoot, IReadOnlySet<InstalledItem> Installed);
