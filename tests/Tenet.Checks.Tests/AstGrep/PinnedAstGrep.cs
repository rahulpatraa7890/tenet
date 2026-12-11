using System.Runtime.InteropServices;
using System.Text.Json;
using Tenet.Checks.AstGrep;
using Tenet.Core.Checks;

namespace Tenet.Checks.Tests.AstGrep;

/// <summary>
/// The pinned ast-grep that tools/ast-grep/AstGrep.targets fetched and checked before this project built (DECISIONS
/// P3-2 f), and Tenet's own config beside it.
/// </summary>
internal static class PinnedAstGrep
{
    public static AstGrepPaths Paths { get; } = Find();

    /// <summary>A TypeScript rule from its rule object written as JSON.</summary>
    public static RuleCheck Rule(string id, string ruleJson, IReadOnlyList<string>? files = null, string language = "typescript")
    {
        using var document = JsonDocument.Parse(ruleJson);
        return new RuleCheck(id, language, files ?? ["**/*"], document.RootElement.Clone());
    }

    private static AstGrepPaths Find()
    {
        var tools = Path.Combine(RepositoryRoot.Find(), "tools", "ast-grep");
        var binary = Path.Combine(tools, RuntimeInformation.RuntimeIdentifier, OperatingSystem.IsWindows() ? "ast-grep.exe" : "ast-grep");
        if (!File.Exists(binary))
        {
            throw new InvalidOperationException($"The pinned ast-grep is missing at {binary}; build the solution first.");
        }

        return new AstGrepPaths(binary, Path.Combine(tools, "sgconfig.yml"));
    }
}
