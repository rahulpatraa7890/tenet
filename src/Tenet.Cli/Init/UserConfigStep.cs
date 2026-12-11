using Tenet.Core.Init;
using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// Creates the user config with <c>provider: none</c> when there is none (SPEC.md §5.1, §7.11), and says how to set a
/// provider. An existing user config, or a link where it would be, is never touched.
/// </summary>
/// <param name="files">The guarded file writer.</param>
/// <param name="userConfigPath">The user config file (<see cref="Core.Config.UserConfigPath"/>), or why it cannot be found.</param>
internal sealed class UserConfigStep(GuardedFiles files, Result<string> userConfigPath) : IInitStep
{
    private const string Template =
        """
        version: 1
        llm:
          provider: none             # anthropic | openai | azure-openai | google | ollama | openai-compatible | none
          small_model: ""            # required unless provider is none
          strong_model: ""           # required unless provider is none
          base_url: ""               # required for openai-compatible and azure-openai; optional for ollama and gateways
          api_key_env: ""            # name of the environment variable that holds the key; required for openai-compatible
          call_budget: 50            # LLM calls per `tenet learn` run

        """;

    /// <inheritdoc />
    public Task<IReadOnlyList<InitMessage>> RunAsync(InitContext context, CancellationToken cancellationToken) =>
        Task.FromResult(Write());

    private IReadOnlyList<InitMessage> Write()
    {
        if (!userConfigPath.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, userConfigPath.Error.Message)];
        }

        var path = userConfigPath.Value;
        var file = new FileInfo(path);
        if (file.Exists || file.LinkTarget is not null)
        {
            return [new InitMessage(InitOutcome.Unchanged, $"Kept your user config {path}.")];
        }

        // The base folder is the one that holds the `tenet` folder (APPDATA or ~/.config): Tenet creates below it only.
        var baseFolder = Path.GetDirectoryName(Path.GetDirectoryName(path)!)!;
        var written = files.WriteText(baseFolder, path, Template.Replace("\r\n", "\n", StringComparison.Ordinal), executable: false);
        return written.IsSuccess
            ?
            [
                new InitMessage(InitOutcome.Changed, $"Created your user config {path} with provider: none, so learning is off."),
                new InitMessage(
                    InitOutcome.Note,
                    "To learn rules, set llm.provider, llm.small_model and llm.strong_model in that file; the API key is read "
                    + "from an environment variable (for example ANTHROPIC_API_KEY), never from a file."),
            ]
            : [new InitMessage(InitOutcome.Refused, written.Error.Message)];
    }
}
