using System.Collections.Frozen;
using System.Collections.Immutable;
using YamlDotNet.RepresentationModel;

namespace Tenet.Core.Config.Yaml;

/// <summary>
/// Finds a key in the repo config that would let a repository choose LLM settings, an endpoint, a key or a command
/// (FR-19, R-SEC-9). It looks at every key at every depth, so the rejection comes with its own explanation instead
/// of the general unknown-key error. It errs on the side of refusing: no allowed key of SPEC.md §5.2 matches.
/// </summary>
internal static class ForbiddenRepoKeys
{
    // A key is forbidden when it contains one of these fragments (case-insensitive) ...
    private static readonly ImmutableArray<string> Fragments =
    [
        "llm", "provider", "model", "endpoint", "url", "uri", "host",
        "key", "token", "secret", "password",
        "command", "cmd", "exec", "script", "shell",
    ];

    // ... or is one of the user config's LLM keys that no fragment covers.
    private static readonly FrozenSet<string> ExactNames = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "call_budget");

    // The only forbidden keys whose names are printed: the LLM keys of the user config and the plain words above.
    private static readonly FrozenSet<string> KnownNames = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        "llm", "provider", "model", "models", "small_model", "strong_model", "base_url", "api_key", "api_key_env", "call_budget",
        "endpoint", "url", "uri", "host", "key", "token", "secret", "password",
        "command", "cmd", "exec", "executable", "script", "shell");

    /// <summary>The first forbidden key, or null when there is none.</summary>
    public static YamlScalarNode? FindFirst(YamlMappingNode root)
    {
        var visited = new HashSet<YamlNode>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<YamlNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();

            // Aliases share nodes; visiting each node once keeps an alias bomb linear.
            if (!visited.Add(node))
            {
                continue;
            }

            if (node is YamlMappingNode mapping)
            {
                foreach (var (key, value) in mapping.Children)
                {
                    if (key is YamlScalarNode { Value: { } name } scalar && IsForbidden(name))
                    {
                        return scalar;
                    }

                    pending.Push(key);
                    pending.Push(value);
                }
            }
            else if (node is YamlSequenceNode sequence)
            {
                foreach (var item in sequence.Children)
                {
                    pending.Push(item);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Where the key is, and its name only when it is one of the fixed known names. A key from an untrusted file may
    /// be a pasted secret or carry terminal control characters, so any other key is pointed to by position (R-ERR-5).
    /// </summary>
    public static string Describe(YamlScalarNode key) =>
        $"line {key.Start.Line}, column {key.Start.Column}: "
        + (KnownNames.Contains(key.Value ?? "") ? $"the key '{key.Value}'" : "this key");

    private static bool IsForbidden(string name) =>
        ExactNames.Contains(name) || Fragments.Any(fragment => name.Contains(fragment, StringComparison.OrdinalIgnoreCase));
}
