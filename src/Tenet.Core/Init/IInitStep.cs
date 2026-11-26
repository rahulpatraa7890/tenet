namespace Tenet.Core.Init;

/// <summary>
/// One step of <c>tenet init</c> (SPEC.md §2, §7.11), run in order (R-PAT-6). A step adds to what is there and never
/// replaces it; run twice, it changes nothing the second time.
/// </summary>
public interface IInitStep
{
    /// <summary>Does the step and reports what it did, one message per file or notice.</summary>
    Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken);
}
