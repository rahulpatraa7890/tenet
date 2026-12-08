namespace Tenet.Core.Init;

/// <summary>
/// One step of <c>tenet uninstall</c> (SPEC.md §7.15), run in order (R-PAT-6). A step removes exactly what <c>init</c>
/// added and nothing else; run twice, it changes nothing the second time.
/// </summary>
public interface IUninstallStep
{
    /// <summary>Does the step and reports what it did, one message per file or notice.</summary>
    Task<IReadOnlyList<InitMessage>> RunAsync(UninstallContext context, CancellationToken cancellationToken);
}
