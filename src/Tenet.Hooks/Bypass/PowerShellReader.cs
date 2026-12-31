namespace Tenet.Hooks.Bypass;

/// <summary>
/// Reads text the way PowerShell splits it into commands (SPEC.md §7.16, DECISIONS T4.7-3), closely enough to find the
/// programs it starts and their arguments: the backtick is the escape character, a backslash is an ordinary one, and
/// parentheses and braces hold commands of their own. It never runs or expands anything (R-SEC-9). The text comes from
/// the model, so nothing about it is trusted: whatever is not closed is read to the end, the reader never fails, and
/// every character is read once (the body of an expanding here-string twice).
/// </summary>
internal sealed class PowerShellReader
{
    private readonly string text;
    private readonly ShellScript script;
    private readonly CancellationToken cancellationToken;
    private int at;

    private PowerShellReader(string text, ShellScript script, CancellationToken cancellationToken)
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
        new PowerShellReader(text, script, cancellationToken).ReadCommands(close: null, depth: 0);
        return script;
    }

    // The commands up to the end of the text, or up to the `close` of the group they stand in.
    private void ReadCommands(char? close, int depth)
    {
        var line = new ShellCommandBuilder(script, new Queue<HereDocument>());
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
                case ')' or '}':
                    line.EndCommand();
                    at++;
                    if (c == close)
                    {
                        return;
                    }

                    break;
                case ' ' or '\t' or '\r':
                    line.EndWord();
                    at++;
                    break;
                case '#' when !line.InWord:
                    at = IndexOrEnd("\n", at);
                    break;
                case '<' when Next is '#':
                    line.EndWord();
                    at = Math.Min(IndexOrEnd("#>", at + 2) + 2, text.Length);
                    break;
                case '>':
                    ReadRedirection(line);
                    break;
                case '\n' or ';' or '&' or '|':
                    line.EndCommand();
                    at++;
                    break;
                // $x = git …, [string]$x = git …: what is assigned is a command.
                case '=' when line.FirstCharacter is '$' or '[':
                    line.EndCommand();
                    at++;
                    break;
                // The stop-parsing token is not passed to the program.
                case '-' when !line.InWord && string.CompareOrdinal(text, at, "--%", 0, 3) == 0:
                    at += 3;
                    break;
                default:
                    line.Append(c);
                    at++;
                    break;
            }
        }

        line.EndCommand();
    }

    // Quoted text, an escape, a braced variable or a group, which are parts of a word; false, having read nothing, for
    // anything else.
    private bool ReadWordPart(ShellCommandBuilder line, int depth)
    {
        switch (text[at])
        {
            case '`':
                ReadEscaped(line);
                return true;
            case var c when IsSingleQuote(c):
                ReadSingleQuoted(line);
                return true;
            case var c when IsDoubleQuote(c):
                at++;
                line.Quote();
                ReadExpanding(line, isHereString: false, depth);
                return true;
            case '@' when HereStringBody() is { } body:
                ReadHereString(line, body, depth);
                return true;
            case '@' or '$' when Next is '(':
                ReadGroup(line, 2, ')', depth);
                return true;
            case '@' when Next is '{':
                ReadGroup(line, 2, '}', depth);
                return true;
            case '$' when Next is '{':
                ReadBracedVariable(line);
                return true;
            case '(':
                ReadGroup(line, 1, ')', depth);
                return true;
            case '{':
                ReadGroup(line, 1, '}', depth);
                return true;
            default:
                return false;
        }
    }

    private char? Next => at + 1 < text.Length ? text[at + 1] : null;

    // A group, a subexpression or a script block: its commands are its own, and the outer command goes on after it.
    private void ReadGroup(ShellCommandBuilder line, int openingLength, char close, int depth)
    {
        at += openingLength;
        line.Append(ShellScript.Placeholder);
        if (depth >= ShellScript.MaxNesting)
        {
            script.MarkTooDeep();
            at = text.Length;
            return;
        }

        ReadCommands(close, depth + 1);
    }

    // A backtick keeps the next character as it is, but `n, `r and `t are a line end, a return and a tab; before a line
    // end it joins the two lines.
    private void ReadEscaped(ShellCommandBuilder line)
    {
        var next = Next;
        if (next is '\r' && at + 2 < text.Length && text[at + 2] == '\n')
        {
            at += 3;
            return;
        }

        at += 2;
        if (next is { } c and not '\n')
        {
            line.Quote();
            line.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => c });
        }
    }

    // Inside single quotes every character is itself; two single quotes are one.
    private void ReadSingleQuoted(ShellCommandBuilder line)
    {
        line.Quote();
        for (at++; at < text.Length; at++)
        {
            if (IsSingleQuote(text[at]))
            {
                if (Next is not { } next || !IsSingleQuote(next))
                {
                    break;
                }

                at++;
            }

            line.Append(text[at]);
        }

        at++;
    }

    // Double-quoted text up to its end quote (two are one), or the body of an expanding here-string, which has none.
    private void ReadExpanding(ShellCommandBuilder line, bool isHereString, int depth)
    {
        while (at < text.Length)
        {
            var c = text[at];
            if (c == '`')
            {
                ReadEscaped(line);
            }
            else if (c == '$' && Next is '(')
            {
                ReadGroup(line, 2, ')', depth);
            }
            else if (!isHereString && IsDoubleQuote(c))
            {
                if (Next is not { } next || !IsDoubleQuote(next))
                {
                    break;
                }

                line.Append(c);
                at += 2;
            }
            else
            {
                line.Append(c);
                at++;
            }
        }

        at++;
    }

    // Where the body of a here-string starts: @' or @" with nothing but spaces up to the line end; null for anything else.
    private int? HereStringBody()
    {
        if (Next is not ('\'' or '"'))
        {
            return null;
        }

        var index = at + 2;
        while (index < text.Length && text[index] is ' ' or '\t' or '\r')
        {
            index++;
        }

        return index < text.Length && text[index] == '\n' ? index : null;
    }

    // The body runs to a line that starts with the end quote and @. `lineEnd` is the line end before it.
    private void ReadHereString(ShellCommandBuilder line, int lineEnd, int depth)
    {
        var quote = text[at + 1];
        var end = IndexOrEnd(quote == '\'' ? "\n'@" : "\n\"@", lineEnd);
        var body = end > lineEnd ? text[(lineEnd + 1)..end] : "";
        line.Quote();
        if (quote == '\'')
        {
            line.Append(body);
        }
        else
        {
            new PowerShellReader(body, script, cancellationToken).ReadExpanding(line, isHereString: true, depth);
        }

        at = Math.Min(end + 3, text.Length);
    }

    private void ReadBracedVariable(ShellCommandBuilder line)
    {
        var end = Math.Min(IndexOrEnd("}", at) + 1, text.Length);
        line.Append(text.AsSpan(at, end - at));
        at = end;
    }

    // >, >>, 2>, *> with a target, or 2>&1, whose target is part of it.
    private void ReadRedirection(ShellCommandBuilder line)
    {
        at += Next is '>' ? 2 : 1;
        var joinsStream = at < text.Length && text[at] == '&';
        at += joinsStream ? 2 : 0;
        line.Redirect(joinsStream ? RedirectionTarget.None : RedirectionTarget.File);
    }

    // PowerShell takes the typographic quotes as quotes too.
    private static bool IsSingleQuote(char c) => c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B';

    private static bool IsDoubleQuote(char c) => c is '"' or '\u201C' or '\u201D' or '\u201E';

    private int IndexOrEnd(string value, int from)
    {
        var index = from < text.Length ? text.IndexOf(value, from, StringComparison.Ordinal) : -1;
        return index < 0 ? text.Length : index;
    }
}
