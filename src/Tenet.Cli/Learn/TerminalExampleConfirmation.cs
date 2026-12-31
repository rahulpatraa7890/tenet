using Tenet.Agent.Learning;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.Learn;

/// <summary>
/// The confirmation dialogue of <c>tenet learn --rule</c> (SPEC.md §7.17 step 3; DECISIONS P3-11 a, T3.11b): shows the
/// examples and reads one line per answer, <c>c</c> confirm, <c>e</c> edit in <c>$EDITOR</c>, <c>q</c> cancel; anything
/// else asks again, and the end of input is cancel. An edit that was saved shows the examples again; one that failed or
/// changed nothing says so and asks again, with the examples as they were. Only the developer's <c>c</c> confirms.
/// </summary>
internal sealed class TerminalExampleConfirmation : IExampleConfirmation
{
    private readonly TextReader input;
    private readonly TextWriter output;
    private readonly WordsExamplesEditing editing;

    public TerminalExampleConfirmation(TextReader input, TextWriter output, WordsExamplesEditing editing)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(editing);
        this.input = input;
        this.output = output;
        this.editing = editing;
    }

    /// <inheritdoc />
    public async Task<Result<WordsExamples?>> ConfirmAsync(Redacted<string> statement, WordsExamples proposed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(proposed);
        var current = proposed;
        var show = true;
        while (true)
        {
            if (show)
            {
                foreach (var line in WordsExamplesText.Examples(statement, current))
                {
                    await output.WriteLineAsync(line).ConfigureAwait(false);
                }
            }

            var answer = await AskAsync(cancellationToken).ConfigureAwait(false);
            if (answer != 'e')
            {
                return Result<WordsExamples?>.Success(answer == 'c' ? current : null);
            }

            var edited = await editing.EditAsync(current, cancellationToken).ConfigureAwait(false);
            show = edited.IsSuccess && edited.Value is not null;
            current = show ? edited.Value! : current;
            if (!show)
            {
                await output.WriteLineAsync(edited.IsSuccess
                    ? "tenet: learn --rule: the examples were not changed."
                    : "tenet: learn --rule: " + TerminalText.Escape(edited.Error.Message.ReplaceLineEndings(" "))).ConfigureAwait(false);
            }
        }
    }

    // One of c, e, q; the end of input is q.
    private async Task<char> AskAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await output.WriteAsync(WordsExamplesText.Prompt).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            var line = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                await output.WriteLineAsync().ConfigureAwait(false);
                return 'q';
            }

            if (line.Trim() is { Length: 1 } key && "ceq".Contains(key[0], StringComparison.Ordinal))
            {
                return key[0];
            }
        }
    }
}
