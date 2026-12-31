using System.Text;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// Puts characters together to words and words to commands, for the readers of both shells: a finished command goes to
/// the <see cref="ShellScript"/>, the target of a redirection is left out, and here-documents are queued until the
/// reader reaches their bodies.
/// </summary>
internal sealed class ShellCommandBuilder(ShellScript script, Queue<HereDocument> hereDocuments)
{
    private readonly StringBuilder word = new();
    private SimpleCommand command = new();
    private RedirectionTarget target;
    private bool isQuoted;

    /// <summary>True when a word has begun, also an empty quoted one.</summary>
    public bool InWord { get; private set; }

    /// <summary>The text of the word that has begun.</summary>
    public string Word => word.ToString();

    /// <summary>The first character of the command, or null before it has one.</summary>
    public char? FirstCharacter =>
        command.Words.Count > 0 ? command.Words[0].FirstOrDefault() : word.Length > 0 ? word[0] : null;

    /// <summary>Adds a character to the word.</summary>
    public void Append(char c)
    {
        word.Append(c);
        InWord = true;
    }

    /// <summary>Adds text to the word.</summary>
    public void Append(ReadOnlySpan<char> text)
    {
        word.Append(text);
        InWord = true;
    }

    /// <summary>Notes that part of the word is quoted, so it is a word even when it is empty.</summary>
    public void Quote()
    {
        InWord = true;
        isQuoted = true;
    }

    /// <summary>Starts a redirection: the word before it is dropped when it is a file descriptor, and the next one is its target.</summary>
    public void Redirect(RedirectionTarget next)
    {
        if (InWord && !isQuoted && IsFileDescriptor())
        {
            Clear();
        }

        EndWord();
        target = next;
    }

    /// <summary>Ends the word, if one has begun.</summary>
    public void EndWord()
    {
        if (!InWord)
        {
            return;
        }

        var text = Word;
        switch (target)
        {
            case RedirectionTarget.None:
                command.Words.Add(text);
                break;
            case RedirectionTarget.HereString:
                command.Input = text;
                break;
            case RedirectionTarget.HereDocument or RedirectionTarget.IndentedHereDocument:
                hereDocuments.Enqueue(new HereDocument(command, text, target == RedirectionTarget.IndentedHereDocument, !isQuoted));
                break;
            default:
                break;
        }

        target = RedirectionTarget.None;
        Clear();
    }

    /// <summary>Ends the word and the command.</summary>
    public void EndCommand()
    {
        EndWord();
        target = RedirectionTarget.None;
        if (command.Words.Count > 0)
        {
            script.Add(command);
            command = new SimpleCommand();
        }
    }

    // `2` in `2>`, `*` in PowerShell's `*>`, and `{name}` in bash's `{name}>`.
    private bool IsFileDescriptor()
    {
        var text = Word;
        return text == "*" || text.All(char.IsAsciiDigit) || (text.Length > 2 && text[0] == '{' && text[^1] == '}');
    }

    private void Clear()
    {
        word.Clear();
        InWord = false;
        isQuoted = false;
    }
}
