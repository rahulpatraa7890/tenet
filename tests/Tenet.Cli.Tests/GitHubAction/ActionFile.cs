using YamlDotNet.RepresentationModel;

namespace Tenet.Cli.Tests.GitHubAction;

/// <summary>The repository's own <c>action.yml</c>, read as YAML (SPEC.md §7.23, T4.11).</summary>
internal sealed class ActionFile
{
    private ActionFile(YamlMappingNode root)
    {
        Root = root;
        Inputs = [.. ((YamlMappingNode)root["inputs"]).Children.Keys.Select(Text)];
        Steps = [.. ((YamlSequenceNode)root["runs"]["steps"]).Children.Cast<YamlMappingNode>().Select(ActionStep.From)];
    }

    public YamlMappingNode Root { get; }

    public IReadOnlyList<string> Inputs { get; }

    public IReadOnlyList<ActionStep> Steps { get; }

    public static ActionFile Load()
    {
        using var reader = new StreamReader(Path.Combine(RepositoryRoot.Find(), "action.yml"));
        var stream = new YamlStream();
        stream.Load(reader);
        return new ActionFile((YamlMappingNode)Assert.Single(stream.Documents).RootNode);
    }

    public static string Text(YamlNode node) => ((YamlScalarNode)node).Value ?? string.Empty;
}

/// <summary>One step of the action: its keys, its script and its <c>env:</c> values as written.</summary>
internal sealed record ActionStep(IReadOnlyList<string> Keys, string? Id, string? Shell, string Run, IReadOnlyDictionary<string, string> Env)
{
    public static ActionStep From(YamlMappingNode step)
    {
        var values = step.Children.ToDictionary(pair => ActionFile.Text(pair.Key), pair => pair.Value, StringComparer.Ordinal);
        string? Value(string key) => values.TryGetValue(key, out var node) ? ActionFile.Text(node) : null;
        var env = values.TryGetValue("env", out var mapping)
            ? ((YamlMappingNode)mapping).Children.ToDictionary(pair => ActionFile.Text(pair.Key), pair => ActionFile.Text(pair.Value), StringComparer.Ordinal)
            : [];
        return new ActionStep([.. values.Keys], Value("id"), Value("shell"), Value("run") ?? string.Empty, env);
    }
}
