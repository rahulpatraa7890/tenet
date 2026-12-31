using Tenet.Core.Results;

namespace Tenet.Core.Generation;

/// <summary>
/// The YAML document a developer edits in <c>$EDITOR</c> before confirming the examples of a rule stated in words
/// (SPEC.md §7.17 step 3; DECISIONS P3-11 a): the language, the file globs and the invalid and valid examples. Reading is
/// data only, with the YAML rules of a rule file (§5.3); a problem is ExampleInvalid and names a position, never a value
/// (R-ERR-5). The values themselves are checked later, by the run (DECISIONS P3-11 p, t).
/// </summary>
public interface IWordsExamplesDocument
{
    /// <summary>The text of the document for <paramref name="examples"/>.</summary>
    string Write(WordsExamples examples);

    /// <summary>The values of the edited <paramref name="text"/>, or ExampleInvalid.</summary>
    Result<WordsExamplesEdit> Read(string text);
}
