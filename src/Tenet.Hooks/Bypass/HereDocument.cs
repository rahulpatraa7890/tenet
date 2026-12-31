using System.Text;

namespace Tenet.Hooks.Bypass;

/// <summary>A here-document whose body has not been reached yet (SPEC.md §7.16).</summary>
/// <param name="Command">The command whose input it is.</param>
/// <param name="Delimiter">The line that ends the body.</param>
/// <param name="DropsTabs">True for <c>&lt;&lt;-</c>, which drops the tabs a line starts with.</param>
/// <param name="Expands">True when the shell runs the substitutions of the body (the delimiter is not quoted).</param>
internal sealed record HereDocument(SimpleCommand Command, string Delimiter, bool DropsTabs, bool Expands)
{
    /// <summary>
    /// The body that starts at <paramref name="at"/>, which is moved behind the line that ends it. Without such a line the
    /// body runs to the end of the text. <paramref name="isSubstitution"/> is true inside <c>$(…)</c>, where bash also ends
    /// the body at <c>EOF)</c>, also with spaces between the two.
    /// </summary>
    public string ReadBody(string text, ref int at, bool isSubstitution, CancellationToken cancellationToken)
    {
        var body = new StringBuilder();
        while (at < text.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var lineEnd = text.IndexOf('\n', at);
            var end = lineEnd < 0 ? text.Length : lineEnd;
            var line = text.AsSpan(at, end - at);
            line = DropsTabs ? line.TrimStart('\t') : line;
            if (isSubstitution && EndsBeforeClosing(line))
            {
                at = end - line.Length + Delimiter.Length;
                break;
            }

            at = Math.Min(end + 1, text.Length);
            if (line.TrimEnd('\r').SequenceEqual(Delimiter))
            {
                break;
            }

            body.Append(line).Append('\n');
        }

        return body.ToString();
    }

    private bool EndsBeforeClosing(ReadOnlySpan<char> line) =>
        Delimiter.Length > 0 && line.StartsWith(Delimiter) && line[Delimiter.Length..].TrimStart(" \t").StartsWith(')');
}
