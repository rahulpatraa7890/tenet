using System.Text;
using System.Text.RegularExpressions;

namespace Tenet.Agent.Llm;

/// <summary>
/// Renders an <see cref="LlmInput"/> as the user message: each section inside <c>&lt;data label="…"&gt;</c> …
/// <c>&lt;/data&gt;</c>. Before insertion, every <c>&lt;</c> that starts a tag-like sequence of the delimiter (any case,
/// any spaces, with or without <c>/</c>) becomes <c>&amp;lt;</c>, so data can neither close its section nor open one
/// (R-SEC-8; SPEC.md §9; DECISIONS P2-17). Deterministic, so the cache key and the stable prefix hold (R-CODE-12).
/// </summary>
public static partial class PromptRenderer
{
    private const string Separator = "\n\n";

    /// <summary>The user message for <paramref name="input"/>.</summary>
    public static string Render(LlmInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var text = new StringBuilder();
        foreach (var section in input.Stable.Concat(input.Item))
        {
            if (!Label().IsMatch(section.Label))
            {
                throw new ArgumentException("A data section label must be a fixed identifier (^[a-z][a-z_]{0,31}$).", nameof(input));
            }

            text.Append(text.Length == 0 ? string.Empty : Separator)
                .Append("<data label=\"").Append(section.Label).Append("\">\n")
                .Append(Escape(section.Text.Value))
                .Append("\n</data>");
        }

        return text.ToString();
    }

    /// <summary><paramref name="data"/> with every delimiter-like <c>&lt;</c> written as <c>&amp;lt;</c>.</summary>
    public static string Escape(string data) => DelimiterStart().Replace(data, "&lt;");

    [GeneratedRegex(@"\A[a-z][a-z_]{0,31}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Label();

    [GeneratedRegex(@"<(?=\s*/?\s*data\b)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DelimiterStart();
}
