using System.Text;

namespace Tenet.Core.Git;

/// <summary>
/// Undoes git's C-style quoting of a path ("a\"b", "na\303\257ve"): backslash escapes and three-digit octal bytes,
/// decoded as UTF-8. Returns null when the text is not one complete quoted string.
/// </summary>
internal static class GitPathUnquoter
{
    public static string? Unquote(string quoted)
    {
        if (quoted.Length < 2 || quoted[0] != '"' || quoted[^1] != '"')
        {
            return null;
        }

        var bytes = new List<byte>(quoted.Length);
        Span<byte> utf8 = stackalloc byte[4];
        for (var i = 1; i < quoted.Length - 1; i++)
        {
            if (quoted[i] != '\\')
            {
                // Unescaped non-ASCII text (core.quotePath=false) may be a surrogate pair; copy it as one character.
                Rune.DecodeFromUtf16(quoted.AsSpan(i, quoted.Length - 1 - i), out var rune, out var consumed);
                bytes.AddRange(utf8[..rune.EncodeToUtf8(utf8)]);
                i += consumed - 1;
                continue;
            }

            if (++i >= quoted.Length - 1)
            {
                return null;
            }

            if (IsOctalDigit(quoted[i]))
            {
                if (i + 2 >= quoted.Length - 1 || !IsOctalDigit(quoted[i + 1]) || !IsOctalDigit(quoted[i + 2]))
                {
                    return null;
                }

                bytes.Add((byte)(((quoted[i] - '0') << 6) | ((quoted[i + 1] - '0') << 3) | (quoted[i + 2] - '0')));
                i += 2;
                continue;
            }

            byte? escaped = Escaped(quoted[i]);
            if (escaped is null)
            {
                return null;
            }

            bytes.Add(escaped.Value);
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static bool IsOctalDigit(char c) => c is >= '0' and <= '7';

    private static byte? Escaped(char c) => c switch
    {
        'a' => 0x07,
        'b' => 0x08,
        't' => 0x09,
        'n' => 0x0A,
        'v' => 0x0B,
        'f' => 0x0C,
        'r' => 0x0D,
        '"' => (byte)'"',
        '\\' => (byte)'\\',
        _ => null,
    };
}
