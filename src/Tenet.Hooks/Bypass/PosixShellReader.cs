using System.Text;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Reads text the way a POSIX shell or bash splits it into commands (SPEC.md §7.16, DECISIONS T4.7-4), closely enough to
/// find the programs it starts and their arguments. It never runs or expands anything (R-SEC-9). The text comes from the
/// model, so nothing about it is trusted: whatever is not closed is read to the end, the reader never fails, and every
/// character is read once at each level of backquotes, of which there are at most <see cref="ShellScript.MaxNesting"/>.
/// </summary>
internal sealed class PosixShellReader
{
    private readonly string text;
    private readonly ShellScript script;
    private readonly CancellationToken cancellationToken;
    private readonly Queue<HereDocument> hereDocuments = new();
    private int at;

    private PosixShellReader(string text, ShellScript script, CancellationToken cancellationToken)
    {
        this.text = text;
        this.script = script;
        this.cancellationToken = cancellationToken;
    }

    /// <summary>The commands of <paramref name="text"/>.</summary>
    public static ShellScript Read(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        var script = new ShellScript();
        new PosixShellReader(text, script, cancellationToken).ReadCommands(depth: 0);
        return script;
    }

    // The commands up to the end of the text or, in a substitution, up to the ) that closes it. In arithmetic, ((…)) and
    // $((…)), << is a shift.
    private void ReadCommands(int depth, bool isSubstitution = false)
    {
        var line = new ShellCommandBuilder(script, hereDocuments);
        var open = 0;
        var arithmeticFrom = isSubstitution && IsAt(at, '(') ? 1 : 0;
        while (at < text.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ReadWordPart(line, depth))
            {
                continue;
            }

            var c = text[at];
            switch (c)
            {
                case ' ' or '\t' or '\r':
                    line.EndWord();
                    at++;
                    break;
                case '#' when !line.InWord:
                    at = IndexOrEnd('\n', at);
                    break;
                case '&' when IsAt(at + 1, '>'):
                    line.EndWord();
                    at++;
                    break;
                case '<' or '>':
                    ReadRedirection(line, arithmeticFrom > 0);
                    break;
                case '(':
                    line.EndCommand();
                    at++;
                    open++;
                    arithmeticFrom = arithmeticFrom == 0 && IsAt(at, '(') ? open : arithmeticFrom;
                    break;
                case ')':
                    line.EndCommand();
                    at++;
                    if (open == 0 && isSubstitution)
                    {
                        return;
                    }

                    open = Math.Max(0, open - 1);
                    arithmeticFrom = open < arithmeticFrom ? 0 : arithmeticFrom;
                    break;
                case '\n':
                    line.EndCommand();
                    at++;
                    ReadHereDocuments(depth, isSubstitution);
                    break;
                case ';' or '&' or '|':
                    line.EndCommand();
                    at++;
                    break;
                default:
                    line.Append(c);
                    at++;
                    break;
            }
        }

        line.EndCommand();
    }

    // Quoted text, an escape or a substitution, which are parts of a word; false, having read nothing, for anything else.
    private bool ReadWordPart(ShellCommandBuilder line, int depth)
    {
        switch (text[at])
        {
            case '\\':
                ReadEscaped(line);
                return true;
            case '\'':
                ReadSingleQuoted(line);
                return true;
            case '$' when IsAt(at + 1, '\''):
                line.Quote();
                line.Append(AnsiCQuotedText.Read(text, ref at));
                return true;
            case '"':
                at++;
                line.Quote();
                ReadExpanding(line, '"', depth);
                return true;
            case '`':
                ReadBackquoted(line, inQuotes: false, depth);
                return true;
            case '$' or '<' or '>' when IsAt(at + 1, '('):
                ReadSubstitution(line, depth);
                return true;
            default:
                return false;
        }
    }

    // $(…), <(…) or >(…), from its two opening characters: its commands are its own, and the word goes on after it.
    private void ReadSubstitution(ShellCommandBuilder line, int depth)
    {
        at += 2;
        line.Append(ShellScript.Placeholder);
        if (depth >= ShellScript.MaxNesting)
        {
            StopTooDeep();
            return;
        }

        ReadCommands(depth + 1, isSubstitution: true);
    }

    // `…`: a backslash before a backquote, $ or another backslash (in double quotes also before ") is dropped, and the
    // rest is a command line of its own.
    private void ReadBackquoted(ShellCommandBuilder line, bool inQuotes, int depth)
    {
        line.Append(ShellScript.Placeholder);
        var inner = new StringBuilder();
        for (at++; at < text.Length && text[at] != '`'; at++)
        {
            if (text[at] == '\\' && at + 1 < text.Length && (text[at + 1] is '`' or '$' or '\\' || (inQuotes && text[at + 1] == '"')))
            {
                at++;
            }

            inner.Append(text[at]);
        }

        at++;
        if (depth >= ShellScript.MaxNesting)
        {
            StopTooDeep();
            return;
        }

        new PosixShellReader(inner.ToString(), script, cancellationToken).ReadCommands(depth + 1);
    }

    // Double-quoted text up to `end`, or a here-document body (no end): a backslash escapes only $, `, \, the end quote
    // and a line end (which it removes), and substitutions are read.
    private void ReadExpanding(ShellCommandBuilder line, char? end, int depth)
    {
        while (at < text.Length && text[at] != end)
        {
            var c = text[at];
            if (c == '\\' && at + 1 < text.Length && (text[at + 1] is '$' or '`' or '\\' or '\n' || text[at + 1] == end))
            {
                if (text[at + 1] != '\n')
                {
                    line.Append(text[at + 1]);
                }

                at += 2;
            }
            else if (c == '`')
            {
                ReadBackquoted(line, inQuotes: end is not null, depth);
            }
            else if (c == '$' && IsAt(at + 1, '('))
            {
                ReadSubstitution(line, depth);
            }
            else
            {
                line.Append(c);
                at++;
            }
        }

        at++;
    }

    // Outside quotes a backslash keeps the next character as it is; before a line end it joins the two lines.
    private void ReadEscaped(ShellCommandBuilder line)
    {
        if (IsAt(at + 1, '\n'))
        {
            at += 2;
        }
        else if (IsAt(at + 1, '\r') && IsAt(at + 2, '\n'))
        {
            at += 3;
        }
        else
        {
            if (at + 1 < text.Length)
            {
                line.Quote();
                line.Append(text[at + 1]);
            }

            at += 2;
        }
    }

    private void ReadSingleQuoted(ShellCommandBuilder line)
    {
        var close = IndexOrEnd('\'', at + 1);
        line.Quote();
        line.Append(text.AsSpan(at + 1, close - at - 1));
        at = close + 1;
    }

    // From the < or > of a redirection to just before its target.
    private void ReadRedirection(ShellCommandBuilder line, bool isArithmetic)
    {
        var target = RedirectionTarget.File;
        if (text[at] == '<' && IsAt(at + 1, '<'))
        {
            at += 2;
            if (IsAt(at, '<'))
            {
                at++;
                target = RedirectionTarget.HereString;
            }
            else if (!isArithmetic)
            {
                target = IsAt(at, '-') ? RedirectionTarget.IndentedHereDocument : RedirectionTarget.HereDocument;
                at += target == RedirectionTarget.IndentedHereDocument ? 1 : 0;
            }
        }
        else
        {
            at++;
            at += at < text.Length && text[at] is '>' or '&' or '|' ? 1 : 0;
        }

        line.Redirect(target);
    }

    // After a line end: the bodies of the here-documents begun on the line, in order.
    private void ReadHereDocuments(int depth, bool isSubstitution)
    {
        while (hereDocuments.TryDequeue(out var document))
        {
            var body = document.ReadBody(text, ref at, isSubstitution, cancellationToken);
            if (document.Expands)
            {
                var expanded = new ShellCommandBuilder(script, hereDocuments);
                new PosixShellReader(body, script, cancellationToken).ReadExpanding(expanded, end: null, depth);
                body = expanded.Word;
            }

            document.Command.Input = body;
        }
    }

    private void StopTooDeep()
    {
        script.MarkTooDeep();
        at = text.Length;
    }

    private bool IsAt(int index, char c) => index < text.Length && text[index] == c;

    private int IndexOrEnd(char c, int from)
    {
        var index = from < text.Length ? text.IndexOf(c, from) : -1;
        return index < 0 ? text.Length : index;
    }
}
