namespace Tenet.Core.Tests.Redaction;

// Fake secrets are built at run time from pieces, so no realistic secret literal sits in the source (secret scanners
// and push protection would flag it).
internal static class FakeSecret
{
    private const string Alphabet = "Ab3dE5gH7jK9mN1pQ";

    // Letters mixed with digits, so an unquoted value never looks like a plain identifier.
    public static string Filler(int length) =>
        string.Create(length, Alphabet, static (span, alphabet) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = alphabet[i % alphabet.Length];
            }
        });

    public static string Dashes(string label) => "-----" + label + "-----";
}
