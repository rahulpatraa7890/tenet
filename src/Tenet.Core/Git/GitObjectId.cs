namespace Tenet.Core.Git;

/// <summary>Checks the shape of a git object id: 40 (SHA-1) or 64 (SHA-256) lower-case hex digits.</summary>
internal static class GitObjectId
{
    public static bool IsValid(string text) =>
        text.Length is 40 or 64 && text.All(c => char.IsAsciiHexDigitLower(c) || char.IsAsciiDigit(c));
}
