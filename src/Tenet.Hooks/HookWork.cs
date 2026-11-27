using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks;

/// <summary>
/// The work one hook call does for its request; it must stop when <paramref name="cancellationToken"/> fires. An expected
/// failure (a locked database, an unusable config, a git error) is a failed <see cref="Result{T}"/>: the hook then fails
/// open with its message (SPEC.md §4.2, R-PAT-9).
/// </summary>
public delegate Task<Result<HookResponse>> HookWork(HookRequest request, CancellationToken cancellationToken);
