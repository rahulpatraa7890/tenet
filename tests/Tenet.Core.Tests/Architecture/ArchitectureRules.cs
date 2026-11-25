using System.Collections.Frozen;

namespace Tenet.Core.Tests.Architecture;

/// <summary>The project reference rules R-ARCH-1 and R-ARCH-2 of docs/requirements/RULES.md.</summary>
internal static class ArchitectureRules
{
    private const string Core = "Tenet.Core";
    private const string Capture = "Tenet.Capture";
    private const string Checks = "Tenet.Checks";
    private const string Profiles = "Tenet.Profiles";
    private const string Handoff = "Tenet.Handoff";
    private const string Agent = "Tenet.Agent";
    private const string Hooks = "Tenet.Hooks";
    private const string Cli = "Tenet.Cli";
    private const string TestSuffix = ".Tests";

    // R-ARCH-1: allowed project references, and nothing else.
    private static readonly FrozenDictionary<string, string[]> AllowedReferences = new Dictionary<string, string[]>
    {
        [Core] = [],
        [Capture] = [Core],
        [Checks] = [Core],
        [Profiles] = [Core],
        [Handoff] = [Core],
        [Agent] = [Core, Checks],
        [Hooks] = [Core, Capture, Checks, Profiles, Handoff],
        [Cli] = [Core, Capture, Checks, Profiles, Handoff, Agent, Hooks],
    }.ToFrozenDictionary();

    // R-ARCH-2: projects that must stay free of LLM code.
    private static readonly FrozenSet<string> DeterministicProjects =
        new[] { Core, Capture, Checks, Profiles, Handoff, Hooks }.ToFrozenSet();

    // R-ARCH-2: Microsoft.Extensions.AI and the LLM SDKs, matched by package id or id prefix plus '.'.
    private static readonly string[] LlmPackages =
        ["Microsoft.Extensions.AI", "Anthropic", "OpenAI", "Azure.AI.OpenAI", "OllamaSharp", "Google.GenAI"];

    public static IReadOnlyList<string> Check(IEnumerable<ProjectFile> projects) =>
        projects.SelectMany(Check).ToList();

    private static IEnumerable<string> Check(ProjectFile project)
    {
        var allowed = AllowedReferencesOf(project.Name);
        if (allowed is null)
        {
            yield return $"{project.Name}: not in the R-ARCH-1 table; add it to RULES.md and ArchitectureRules first.";
            yield break;
        }

        foreach (var reference in project.ProjectReferences.Where(r => !allowed.Contains(r)))
        {
            yield return $"{project.Name}: must not reference {reference} (R-ARCH-1).";
        }

        if (DeterministicProjects.Contains(project.Name))
        {
            foreach (var package in project.PackageReferences.Where(IsLlmPackage))
            {
                yield return $"{project.Name}: must not reference LLM package {package} (R-ARCH-2).";
            }
        }
    }

    private static string[]? AllowedReferencesOf(string projectName)
    {
        if (AllowedReferences.TryGetValue(projectName, out var allowed))
        {
            return allowed;
        }

        if (projectName.EndsWith(TestSuffix, StringComparison.Ordinal))
        {
            var projectUnderTest = projectName[..^TestSuffix.Length];
            return AllowedReferences.ContainsKey(projectUnderTest) ? [projectUnderTest, Core] : null;
        }

        return null;
    }

    private static bool IsLlmPackage(string packageId) =>
        LlmPackages.Any(llm =>
            packageId.Equals(llm, StringComparison.OrdinalIgnoreCase) ||
            packageId.StartsWith(llm + ".", StringComparison.OrdinalIgnoreCase));
}
