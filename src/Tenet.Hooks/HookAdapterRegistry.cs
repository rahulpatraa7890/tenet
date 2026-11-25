using System.Collections.Frozen;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks;

/// <summary>Picks the hook adapter for the <c>&lt;tool&gt;</c> word of <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> (R-PAT-3).</summary>
public sealed class HookAdapterRegistry
{
    private readonly FrozenDictionary<string, IHookAdapter> adapters;
    private readonly string[] toolsInOrder;

    /// <summary>Holds <paramref name="adapters"/>; two adapters for one tool word are a wiring bug and throw.</summary>
    public HookAdapterRegistry(IEnumerable<IHookAdapter> adapters)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        var list = adapters.ToList();
        this.adapters = list.ToDictionary(adapter => adapter.Tool, StringComparer.Ordinal).ToFrozenDictionary(StringComparer.Ordinal);
        toolsInOrder = [.. list.Select(adapter => adapter.Tool)];
    }

    /// <summary>The tool words the registry knows, in the order the adapters were given.</summary>
    public IReadOnlyList<string> Tools => toolsInOrder;

    /// <summary>The adapter for <paramref name="tool"/>, or <see cref="ErrorCode.HookToolUnknown"/>.</summary>
    public Result<IHookAdapter> Find(string tool)
    {
        ArgumentNullException.ThrowIfNull(tool);

        // The word comes from a hook config inside the repository, so it is not repeated in the message (R-ERR-5).
        return adapters.TryGetValue(tool, out var adapter)
            ? Result<IHookAdapter>.Success(adapter)
            : Result<IHookAdapter>.Failure(new Error(ErrorCode.HookToolUnknown, "this version of Tenet has no hooks for that tool."));
    }
}
