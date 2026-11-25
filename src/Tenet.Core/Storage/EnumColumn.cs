using System.Collections.Frozen;

namespace Tenet.Core.Storage;

/// <summary>
/// The text a column stores for each value of <typeparamref name="TEnum"/> (ARCHITECTURE.md §5), defined once as data
/// instead of a <c>switch</c> per store (R-SOLID-O). Every value must have a text, or construction throws.
/// </summary>
internal sealed class EnumColumn<TEnum>
    where TEnum : struct, Enum
{
    private readonly FrozenDictionary<TEnum, string> toText;
    private readonly FrozenDictionary<string, TEnum> fromText;

    public EnumColumn(params (TEnum Value, string Text)[] texts)
    {
        toText = texts.ToFrozenDictionary(pair => pair.Value, pair => pair.Text);
        fromText = texts.ToFrozenDictionary(pair => pair.Text, pair => pair.Value, StringComparer.Ordinal);

        var missing = Enum.GetValues<TEnum>().Where(value => !toText.ContainsKey(value)).ToList();
        if (missing.Count > 0 || fromText.Count != texts.Length)
        {
            throw new ArgumentException(
                $"Every {typeof(TEnum).Name} value needs one distinct column text; missing: {string.Join(", ", missing)}.",
                nameof(texts));
        }
    }

    public string ToText(TEnum value) => toText[value];

    /// <summary>Reads a stored text. The schema's CHECK constraints allow only known texts, so an unknown one is a bug.</summary>
    public TEnum FromText(string text) => fromText.TryGetValue(text, out var value)
        ? value
        : throw new InvalidOperationException($"The database holds an unknown {typeof(TEnum).Name} '{text}'.");
}
