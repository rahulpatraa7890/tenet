using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Tenet.Core.Results;

namespace Tenet.Core.Config.Yaml;

/// <summary>Checks the values of a user config document and turns it into the immutable <see cref="UserConfig"/>.</summary>
internal static partial class UserConfigMapper
{
    public const int SupportedVersion = 1;

    // SPEC.md §5.1: the provider names, exactly as written in the file.
    private static readonly FrozenDictionary<string, LlmProvider> Providers = new Dictionary<string, LlmProvider>(StringComparer.Ordinal)
    {
        ["anthropic"] = LlmProvider.Anthropic,
        ["openai"] = LlmProvider.OpenAi,
        ["azure-openai"] = LlmProvider.AzureOpenAi,
        ["google"] = LlmProvider.Google,
        ["ollama"] = LlmProvider.Ollama,
        ["openai-compatible"] = LlmProvider.OpenAiCompatible,
        ["none"] = LlmProvider.None,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static Result<UserConfig> Map(UserConfigDocument document, string label)
    {
        var llm = document.Llm ?? new LlmSection();
        var smallModel = (llm.SmallModel ?? "").Trim();
        var strongModel = (llm.StrongModel ?? "").Trim();
        var baseUrlText = (llm.BaseUrl ?? "").Trim();
        var apiKeyEnv = (llm.ApiKeyEnv ?? "").Trim();
        var hasProvider = Providers.TryGetValue(llm.Provider ?? "", out var provider);
        var baseUrl = ParseHttpUrl(baseUrlText);
        var needsModels = provider != LlmProvider.None;

        var problem =
            document.Version != SupportedVersion ? $"'version' must be {SupportedVersion}." :
            !hasProvider ? "'llm.provider' must be one of: " + string.Join(", ", Providers.Keys) + "." :
            needsModels && smallModel.Length == 0 ? "'llm.small_model' is required unless 'llm.provider' is none." :
            needsModels && strongModel.Length == 0 ? "'llm.strong_model' is required unless 'llm.provider' is none." :
            baseUrlText.Length > 0 && baseUrl is null ? "'llm.base_url' must be an absolute http or https URL with no user name or password in it; "
                + "keys come from environment variables." :
            (provider is LlmProvider.OpenAiCompatible or LlmProvider.AzureOpenAi) && baseUrl is null
                ? $"'llm.base_url' is required for {NameOf(provider)}." :
            provider == LlmProvider.OpenAiCompatible && apiKeyEnv.Length == 0
                ? $"'llm.api_key_env' is required for {NameOf(provider)}: it has no default key variable." :
            apiKeyEnv.Length > 0 && !EnvironmentVariableName().IsMatch(apiKeyEnv) ? "'llm.api_key_env' must be the name of an environment variable, not a key." :
            llm.CallBudget is < ConfigLimits.MinCallBudget or > ConfigLimits.MaxCallBudget
                ? $"'llm.call_budget' must be from {ConfigLimits.MinCallBudget} to {ConfigLimits.MaxCallBudget}." :
            null;

        if (problem is not null)
        {
            return Result<UserConfig>.Failure(ConfigYamlFile.Invalid(label, problem));
        }

        return Result<UserConfig>.Success(
            new UserConfig(new LlmConfig(provider, smallModel, strongModel, baseUrl, apiKeyEnv, llm.CallBudget)));
    }

    // The provider's name as SPEC.md §5.1 writes it, from the same table that parsed it.
    private static string NameOf(LlmProvider provider) => Providers.First(pair => pair.Value == provider).Key;

    private static Uri? ParseHttpUrl(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.UserInfo.Length == 0
            ? uri
            : null;

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentVariableName();
}
