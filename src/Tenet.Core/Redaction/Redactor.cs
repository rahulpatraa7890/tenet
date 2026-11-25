using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Tenet.Core.Results;

namespace Tenet.Core.Redaction;

/// <summary>
/// Replaces every built-in secret kind of SPEC.md §8, and every match of <c>redaction.extra_patterns</c>, with
/// <c>[REDACTED:&lt;kind&gt;]</c>.
/// </summary>
public sealed class Redactor : IRedactor
{
    private readonly ImmutableArray<SecretPattern> patterns;

    private Redactor(ImmutableArray<SecretPattern> patterns) => this.patterns = patterns;

    /// <summary>
    /// Builds a redactor from the built-in kinds plus <paramref name="extraPatterns"/>. An invalid extra pattern is a
    /// config error (<see cref="ErrorCode.ConfigInvalid"/>), not an exception.
    /// </summary>
    public static Result<Redactor> Create(IReadOnlyList<string> extraPatterns)
    {
        ArgumentNullException.ThrowIfNull(extraPatterns);

        var extras = ExtraSecretPatternParser.Parse(extraPatterns);
        return extras.IsSuccess
            ? Result<Redactor>.Success(new Redactor(BuiltInSecretPatterns.All.AddRange(extras.Value)))
            : Result<Redactor>.Failure(extras.Error);
    }

    /// <inheritdoc/>
    public Redacted<string> Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        foreach (var pattern in patterns)
        {
            var marker = RedactionMarker.For(pattern.Kind);
            var markers = RedactionMarker.Find(text);
            text = pattern.Regex.Replace(text, match => Replace(match, marker, markers));
        }

        return new Redacted<string>(text);
    }

    private static string Replace(Match match, string marker, IReadOnlyList<(int Start, int Length)> markers)
    {
        // An empty match hides nothing, and a match inside an earlier marker would only mangle that marker.
        if (match.Length == 0 || RedactionMarker.IsInside(markers, match.Index, match.Length))
        {
            return match.Value;
        }

        var secret = match.Groups[SecretPattern.SecretGroup];
        if (!secret.Success)
        {
            return marker;
        }

        var start = secret.Index - match.Index;
        return string.Concat(match.ValueSpan[..start], marker, match.ValueSpan[(start + secret.Length)..]);
    }
}
