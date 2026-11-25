using Tenet.Core.Hooks;

namespace Tenet.Hooks;

/// <summary>The work one hook call does for its request; it must stop when <paramref name="cancellationToken"/> fires.</summary>
public delegate Task<HookResponse> HookWork(HookRequest request, CancellationToken cancellationToken);
