namespace Tenet.Core.Config;

/// <summary>
/// The operating system and folders that decide where the user config lives (SPEC.md §5.1). The composition root
/// fills it from the environment; tests pass their own, so no test touches the real home folder (R-TEST-4).
/// </summary>
/// <param name="IsWindows">True on Windows.</param>
/// <param name="AppData">The value of <c>APPDATA</c> (Windows).</param>
/// <param name="XdgConfigHome">The value of <c>XDG_CONFIG_HOME</c> (other systems).</param>
/// <param name="Home">The home folder of the user (other systems).</param>
public sealed record ConfigFolders(bool IsWindows, string? AppData, string? XdgConfigHome, string? Home);
