using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Tenet.Core.Results;

namespace Tenet.Core.Redaction;

/// <summary>
/// Turns the regexes of <c>redaction.extra_patterns</c> into secret patterns. They come from the committed repo
/// config, which is untrusted (R-SEC-9), so they run on the linear-time engine: no pattern can hang a hook.
/// </summary>
internal static class ExtraSecretPatternParser
{
    private const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    /// <summary>Compiles every pattern, or returns a config error that names the first invalid one by index.</summary>
    public static Result<ImmutableArray<SecretPattern>> Parse(IReadOnlyList<string> patterns)
    {
        var parsed = ImmutableArray.CreateBuilder<SecretPattern>(patterns.Count);
        for (var i = 0; i < patterns.Count; i++)
        {
            var regex = TryCompile(patterns[i], out var reason);
            if (regex is null)
            {
                // The pattern itself is not echoed: someone may have pasted a real secret into it (R-ERR-5).
                return Result<ImmutableArray<SecretPattern>>.Failure(new Error(
                    ErrorCode.ConfigInvalid,
                    $"redaction.extra_patterns[{i}] is not a usable regular expression ({reason})."));
            }

            parsed.Add(new SecretPattern(RedactionKind.Extra, regex));
        }

        return Result<ImmutableArray<SecretPattern>>.Success(parsed.MoveToImmutable());
    }

    private static Regex? TryCompile(string pattern, out string reason)
    {
        Regex regex;
        try
        {
            regex = new Regex(pattern, Options);
        }
        catch (RegexParseException ex)
        {
            reason = $"{ex.Error} at offset {ex.Offset}";
            return null;
        }
        catch (NotSupportedException)
        {
            reason = "the linear-time engine cannot run it: it uses a back-reference, lookaround, atomic group or " +
                "conditional, or it is too large";
            return null;
        }

        if (regex.IsMatch(string.Empty))
        {
            reason = "it matches empty text";
            return null;
        }

        reason = string.Empty;
        return regex;
    }
}
