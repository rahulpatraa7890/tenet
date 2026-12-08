using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Tenet.Tests.Shared;

/// <summary>
/// The real Claude Code hook payloads in <c>tests/fixtures/claude-code-hooks/</c> (spike T0.8, recorded on Windows).
/// A hook payload's <c>cwd</c> must be a fully qualified path, and the recorded Windows path is one only on Windows, so
/// on other systems it is replaced by an absolute path of that system; everything else stays as recorded.
/// </summary>
internal static class ClaudeCodeHookFixtures
{
    /// <summary>The <c>cwd</c> recorded in every fixture.</summary>
    public const string RecordedCwd = @"C:\Users\<USER>\AppData\Local\Temp\claude\<HASH>\<UUID>\scratchpad\cc-capture\proj";

    /// <summary>The <c>cwd</c> recorded in the model-switch capture (owner, 2026-11-26, T1.13).</summary>
    public const string RecordedModelSwitchCwd = @"C:\Users\user\AppData\Local\Temp\cc-modelswitch\proj";

    /// <summary>The <c>cwd</c> a test reads from a fixture on this system.</summary>
    public static string Cwd => OperatingSystem.IsWindows() ? RecordedCwd : "/work/cc-capture/proj";

    /// <summary>The <c>cwd</c> a test reads from a model-switch-capture fixture on this system.</summary>
    public static string ModelSwitchCwd => OperatingSystem.IsWindows() ? RecordedModelSwitchCwd : "/work/cc-modelswitch/proj";

    /// <summary>The bytes of the fixture <paramref name="name"/>, with <see cref="Cwd"/> or <see cref="ModelSwitchCwd"/> as its <c>cwd</c>.</summary>
    public static byte[] Read(string name)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "claude-code-hooks", name));
        return Encoding.UTF8.GetBytes(text
            .Replace(JsonString(RecordedCwd), JsonString(Cwd), StringComparison.Ordinal)
            .Replace(JsonString(RecordedModelSwitchCwd), JsonString(ModelSwitchCwd), StringComparison.Ordinal));
    }

    /// <summary>
    /// <paramref name="value"/> as a JSON string literal, quotes included, escaped as the fixtures are: the recorded
    /// <c>&lt;USER&gt;</c> placeholders stay literal, so <see cref="Read"/> finds the recorded <c>cwd</c>.
    /// </summary>
    public static string JsonString(string value) =>
        "\"" + JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString() + "\"";
}
