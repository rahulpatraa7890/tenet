using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Config;

// SPEC.md §5.1: the user config, outside the repository. It alone holds the LLM settings (FR-19).
public sealed class YamlUserConfigTests : IDisposable
{
    private const string FakeSecret = "sk-ant-not-a-real-key-123";
    private const string Models = "  small_model: small-test-model\n  strong_model: strong-test-model\n";

    private readonly TempFolder home = new();

    public void Dispose() => home.Dispose();

    [Fact]
    public void MissingFile_IsFileNotFound()
    {
        var result = Load();

        Assert.Equal(ErrorCode.FileNotFound, result.Error.Code);
    }

    [Fact]
    public void FR19_EveryLlmSetting_IsReadFromTheUserConfig()
    {
        var llm = Load(ConfigFixtures.Read("user-config-full.yml")).Value.Llm;

        Assert.Equal(LlmProvider.OpenAiCompatible, llm.Provider);
        Assert.Equal("small-test-model", llm.SmallModel);
        Assert.Equal("strong-test-model", llm.StrongModel);
        Assert.Equal(new Uri("https://gateway.example.invalid/v1"), llm.BaseUrl);
        Assert.Equal("TENET_TEST_LLM_KEY", llm.ApiKeyEnv);
        Assert.Equal(20, llm.CallBudget);
    }

    [Fact]
    public void Defaults_AreThoseOfSpec51()
    {
        var llm = Load("version: 1\nllm:\n" + Models).Value.Llm;

        Assert.Equal(LlmProvider.Anthropic, llm.Provider);
        Assert.Null(llm.BaseUrl);
        Assert.Equal("", llm.ApiKeyEnv);
        Assert.Equal(50, llm.CallBudget);
    }

    [Theory]
    [InlineData("anthropic", LlmProvider.Anthropic, "")]
    [InlineData("openai", LlmProvider.OpenAi, "")]
    [InlineData("azure-openai", LlmProvider.AzureOpenAi, "https://resource.example.invalid/openai/v1/")]
    [InlineData("google", LlmProvider.Google, "")]
    [InlineData("ollama", LlmProvider.Ollama, "")]
    [InlineData("openai-compatible", LlmProvider.OpenAiCompatible, "https://gateway.example.invalid/v1")]
    public void Provider_AcceptsEveryListedName(string name, LlmProvider expected, string baseUrl)
    {
        // openai-compatible also needs api_key_env (DECISIONS P2-27).
        var baseUrlLine = (baseUrl.Length == 0 ? "" : "  base_url: " + baseUrl + "\n")
            + (expected == LlmProvider.OpenAiCompatible ? "  api_key_env: GATEWAY_KEY\n" : "");

        var llm = Load("version: 1\nllm:\n  provider: " + name + "\n" + Models + baseUrlLine).Value.Llm;

        Assert.Equal(expected, llm.Provider);
        Assert.Equal(baseUrl.Length == 0 ? null : new Uri(baseUrl), llm.BaseUrl);
    }

    [Fact]
    public void ProviderNone_NeedsNoModels()
    {
        var llm = Load("version: 1\nllm:\n  provider: none\n").Value.Llm;

        Assert.Equal(LlmProvider.None, llm.Provider);
    }

    // With no llm section the default provider (anthropic) applies, and it needs models.
    [Fact]
    public void NoLlmSection_IsAConfigError_BecauseTheDefaultProviderNeedsModels()
    {
        AssertConfigError(Load("version: 1\n"));
    }

    [Theory]
    [InlineData("llm:\n  provider: anthropic\n  strong_model: strong-test-model\n")]
    [InlineData("llm:\n  provider: openai\n  small_model: small-test-model\n")]
    [InlineData("llm:\n  provider: ollama\n  small_model: \"\"\n  strong_model: strong-test-model\n")]
    public void MissingModel_IsAConfigError_UnlessProviderIsNone(string yaml)
    {
        AssertConfigError(Load("version: 1\n" + yaml));
    }

    [Fact]
    public void OpenAiCompatible_WithoutBaseUrl_IsAConfigError()
    {
        AssertConfigError(Load("version: 1\nllm:\n  provider: openai-compatible\n" + Models));
    }

    // SPEC.md §5.1 (DECISIONS P2-27): openai-compatible has no default key variable, so api_key_env is required.
    [Theory]
    [InlineData("")]
    [InlineData("  api_key_env: \"\"\n")]
    [InlineData("  api_key_env: \"   \"\n")]
    public void OpenAiCompatible_WithoutApiKeyEnv_IsAConfigError(string apiKeyEnvLine)
    {
        var result = Load("version: 1\nllm:\n  provider: openai-compatible\n" + Models + "  base_url: https://gateway.example.invalid/v1\n" + apiKeyEnvLine);

        AssertConfigError(result);
        Assert.Contains("'llm.api_key_env' is required for openai-compatible", result.Error.Message, StringComparison.Ordinal);
    }

    // SPEC.md §5.1 (DECISIONS P2-11): azure-openai needs base_url too, the resource's v1 endpoint.
    [Theory]
    [InlineData("")]
    [InlineData("  base_url: \"\"\n")]
    [InlineData("  base_url: \"   \"\n")]
    public void AzureOpenAi_WithoutBaseUrl_IsAConfigError(string baseUrlLine)
    {
        var result = Load("version: 1\nllm:\n  provider: azure-openai\n" + Models + baseUrlLine);

        AssertConfigError(result);
        Assert.Contains("'llm.base_url' is required for azure-openai", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  base_url: not a url\n")]
    [InlineData("  base_url: ftp://gateway.example.invalid\n")]
    [InlineData("  base_url: /relative/path\n")]
    [InlineData("  api_key_env: \"MY KEY\"\n")]
    [InlineData("  api_key_env: 1KEY\n")]
    [InlineData("  call_budget: 0\n")]
    [InlineData("  provider: Anthropic\n")]
    [InlineData("  provider: claude\n")]
    public void WrongValue_IsAConfigError(string line)
    {
        AssertConfigError(Load("version: 1\nllm:\n" + Models + line));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(1000, true)]
    [InlineData(0, false)]
    [InlineData(1001, false)]
    public void CallBudget_IsFromOneToOneThousand(int budget, bool valid)
    {
        var result = Load("version: 1\nllm:\n" + Models + "  call_budget: " + budget + "\n");

        Assert.Equal(valid, result.IsSuccess);
    }

    // A password in the endpoint URL would end up in logs and messages; credentials come from environment variables.
    [Fact]
    public void BaseUrl_WithUserInfo_IsRefused_WithoutEchoingIt()
    {
        var result = Load("version: 1\nllm:\n" + Models + "  base_url: https://someone:" + FakeSecret + "@gateway.example.invalid/v1\n");

        AssertConfigError(result);
        Assert.DoesNotContain(FakeSecret, result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", result.Error.Message, StringComparison.Ordinal);
    }

    // A gateway URL may still carry a token in its query, so the record never prints the URL (R-ERR-5).
    [Fact]
    public void LlmConfig_ToString_DoesNotPrintTheBaseUrl()
    {
        var llm = Load("version: 1\nllm:\n" + Models + "  base_url: https://gateway.example.invalid/v1?token=" + FakeSecret + "\n").Value.Llm;

        Assert.DoesNotContain(FakeSecret, llm.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("gateway.example.invalid", new UserConfig(llm).ToString(), StringComparison.Ordinal);
        Assert.Contains("SmallModel = small-test-model", llm.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void FR19_DeeplyNestedConfig_IsAConfigError()
    {
        // Overflows the stack inside YamlStream.Load unless the depth guard rejects it first.
        var result = Load("version: 1\nllm: " + new string('[', 8000) + new string(']', 8000) + "\n");

        AssertConfigError(result);
        Assert.Contains("nested more than 32 levels", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR19_OversizedConfig_IsAConfigError()
    {
        var result = Load(YamlRepoConfigTests.PaddedTo(64 * 1024 + 1));

        AssertConfigError(result);
        Assert.Contains("larger than 65536 bytes", result.Error.Message, StringComparison.Ordinal);
    }

    // DECISIONS YAML-2: the user config is read by the same code as the repo config and follows the same rule.
    [Theory]
    [InlineData("&secret\nversion: 1\nllm: *secret\n", "line 1, column 1: an anchor is not allowed")]
    [InlineData("version: 1\nllm: &secret\n  provider: none\n", "line 2, column 6: an anchor is not allowed")]
    [InlineData("version: 1\nllm: *secret\n", "line 2, column 6: an alias is not allowed")]
    public void AnchorOrAlias_IsAConfigError_AtItsPosition_WithoutItsName(string yaml, string problem)
    {
        var result = Load(yaml);

        AssertConfigError(result);
        Assert.Contains(problem, result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void QuotedTextThatLooksLikeAnAnchorOrAlias_IsPlainText()
    {
        var llm = Load("version: 1\nllm:\n  small_model: '&x'\n  strong_model: \"*x\"\n").Value.Llm;

        Assert.Equal("&x", llm.SmallModel);
        Assert.Equal("*x", llm.StrongModel);
    }

    [Theory]
    [InlineData("llm:\n  modle: x\n")]
    [InlineData("learning:\n  auto: true\n")]
    public void UnknownKey_IsAConfigError(string yaml)
    {
        AssertConfigError(Load("version: 1\n" + yaml));
    }

    // R-SEC-2: keys come from environment variables only. A key pasted into the file is refused, and not echoed.
    [Fact]
    public void ApiKeyValue_IsRefused_WithoutEchoingIt()
    {
        var result = Load("version: 1\nllm:\n" + Models + "  api_key: " + FakeSecret + "\n");

        AssertConfigError(result);
        Assert.DoesNotContain(FakeSecret, result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("llm:\n  provider: none\n")]
    [InlineData("version: 3\nllm:\n  provider: none\n")]
    public void MissingOrUnknownVersion_IsAConfigError(string yaml)
    {
        AssertConfigError(Load(yaml));
    }

    [Theory]
    [InlineData("")]
    [InlineData("version: 1\nllm: {provider: none\n")]
    public void MalformedYaml_IsAConfigError(string yaml)
    {
        AssertConfigError(Load(yaml));
    }

    private Result<UserConfig> Load(string? yaml = null)
    {
        var path = Path.Combine(home.Path, "tenet", "config.yml");
        if (yaml is not null)
        {
            home.Write(Path.Combine("tenet", "config.yml"), yaml);
        }

        return new YamlUserConfig(path).Load();
    }

    private static void AssertConfigError(Result<UserConfig> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
    }
}
