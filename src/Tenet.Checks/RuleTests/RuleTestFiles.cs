using System.Text;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleTests;

/// <summary>
/// The rule test files <c>.tenet/rules/tests/&lt;id&gt;.test.yml</c> of one repository (SPEC.md §5.4; DECISIONS P3-3 a,
/// f), kept for <see cref="YamlRuleFileStore"/>. The folder is untrusted (FR-19): a linked <c>.tenet</c>,
/// <c>.tenet/rules</c> or <c>.tenet/rules/tests</c>, more than 500 test files or more than 5,000 entries loads no test
/// file; each file is read through <see cref="IGuardedFiles"/> with the 256 KiB limit and parsed as data only. Saving
/// writes a whole file (§5.7) and only one that loads again as exactly the cases given.
/// </summary>
internal sealed class RuleTestFiles(string repositoryRoot, IGuardedFiles files)
{
    private const string Extension = ".test.yml";
    private const string AnyYaml = ".yml";
    private const string FolderLabel = ".tenet/rules/tests";

    private string TenetFolder => Path.Combine(repositoryRoot, Core.Repository.TenetFolder.Name);

    private string RulesFolder => Path.Combine(TenetFolder, "rules");

    private string TestsFolder => Path.Combine(RulesFolder, "tests");

    /// <summary>The test file of <paramref name="ruleId"/>; null when it does not exist.</summary>
    public Result<RuleTestFile?> Load(string ruleId)
    {
        if (!RuleId.IsValid(ruleId))
        {
            return Result<RuleTestFile?>.Failure(NotASlug());
        }

        try
        {
            if (LinkedFolder() is { } linked)
            {
                return Result<RuleTestFile?>.Failure(linked);
            }

            var loaded = Load(new FileInfo(Path.Combine(TestsFolder, ruleId + Extension)), ruleId);
            return loaded.IsSuccess ? Result<RuleTestFile?>.Success(loaded.Value) : Result<RuleTestFile?>.Failure(loaded.Error);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<RuleTestFile?>.Failure(RuleFileLabel.ForTests(ruleId).Invalid("the file cannot be read."));
        }
    }

    /// <summary>Every test file: those that load and one failure per file that does not.</summary>
    public Result<RuleTestFileSet> LoadAll(CancellationToken cancellationToken)
    {
        try
        {
            if (LinkedFolder() is { } linked)
            {
                return Result<RuleTestFileSet>.Failure(linked);
            }

            if (!Directory.Exists(TestsFolder))
            {
                return Result<RuleTestFileSet>.Success(new RuleTestFileSet([], []));
            }

            var all = RuleFolder.ListUpTo(TestsFolder, RuleTestFileLimits.MaxFolderEntries);
            if (all.Count > RuleTestFileLimits.MaxFolderEntries)
            {
                return Result<RuleTestFileSet>.Failure(new Error(
                    ErrorCode.ConfigInvalid,
                    $"{FolderLabel} holds more than {RuleTestFileLimits.MaxFolderEntries} entries, so no rule test file is loaded."));
            }

            // Every name ending in .yml, in any letter case, is a test file or is reported; nothing is dropped silently.
            var entries = all.Where(entry => entry.Name.EndsWith(AnyYaml, StringComparison.OrdinalIgnoreCase)).ToList();
            if (entries.Count > RuleTestFileLimits.MaxTestFiles)
            {
                return Result<RuleTestFileSet>.Failure(new Error(
                    ErrorCode.ConfigInvalid,
                    $"{FolderLabel} holds more than {RuleTestFileLimits.MaxTestFiles} rule test files, so no rule test file is loaded."));
            }

            var tests = new List<RuleTestFile>();
            var failures = new List<RuleTestFileFailure>();
            foreach (var entry in entries.OrderBy(entry => entry.Name, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var id = entry.Name.EndsWith(Extension, StringComparison.Ordinal) ? entry.Name[..^Extension.Length] : null;
                if (id is null || !RuleId.IsValid(id))
                {
                    failures.Add(new RuleTestFileFailure(null, NotNamedLikeATestFile()));
                    continue;
                }

                var loaded = Load(entry, id);
                if (!loaded.IsSuccess)
                {
                    failures.Add(new RuleTestFileFailure(id, loaded.Error));
                }
                else if (loaded.Value is { } test)
                {
                    tests.Add(test);
                }
            }

            return Result<RuleTestFileSet>.Success(new RuleTestFileSet(tests, failures));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<RuleTestFileSet>.Failure(new Error(ErrorCode.ConfigInvalid, $"{FolderLabel} cannot be read."));
        }
    }

    /// <summary>Writes the test file of <paramref name="ruleId"/> when it loads back as exactly these cases.</summary>
    public Result Save(string ruleId, IReadOnlyList<string> valid, IReadOnlyList<string> invalid)
    {
        if (!RuleId.IsValid(ruleId))
        {
            return Result.Failure(NotASlug());
        }

        var label = RuleFileLabel.ForTests(ruleId);
        var text = RuleTestFileWriter.Write(ruleId, valid, invalid);
        if (Encoding.UTF8.GetByteCount(text) > RuleTestFileLimits.MaxFileBytes)
        {
            return Result.Failure(label.Invalid($"the file would be larger than {RuleTestFileLimits.MaxFileBytes} bytes; it was not saved."));
        }

        // Written only if it loads again, exactly as every reader will load it, as the cases given.
        var again = RuleTestFileParser.Parse(text, ruleId);
        if (!again.IsSuccess)
        {
            return Result.Failure(again.Error);
        }

        if (!again.Value.Valid.SequenceEqual(valid, StringComparer.Ordinal) || !again.Value.Invalid.SequenceEqual(invalid, StringComparer.Ordinal))
        {
            return Result.Failure(label.Invalid("the test cases would load back differently from the cases given; they were not saved."));
        }

        var written = files.WriteText(repositoryRoot, Path.Combine(TestsFolder, ruleId + Extension), text, executable: false);
        return written.IsSuccess ? written : Result.Failure(label.WriteFailure(written.Error));
    }

    // One test file; a success holding null when it does not exist or vanished since the folder was listed.
    private Result<RuleTestFile?> Load(FileSystemInfo entry, string id)
    {
        var label = RuleFileLabel.ForTests(id);
        if (RuleFolder.IsLink(entry))
        {
            return Result<RuleTestFile?>.Failure(new Error(ErrorCode.PathIsLink, $"{label.Path}: the file is a link, which Tenet does not read (FR-19)."));
        }

        if (entry is DirectoryInfo || Directory.Exists(entry.FullName))
        {
            return Result<RuleTestFile?>.Failure(label.Invalid("this is a folder, not a rule test file."));
        }

        var text = files.ReadText(repositoryRoot, entry.FullName, RuleTestFileLimits.MaxFileBytes);
        if (!text.IsSuccess)
        {
            return Result<RuleTestFile?>.Failure(label.ReadFailure(text.Error, RuleTestFileLimits.MaxFileBytes));
        }

        if (text.Value is not { } content)
        {
            return Result<RuleTestFile?>.Success(null);
        }

        var parsed = RuleTestFileParser.Parse(content, id);
        return parsed.IsSuccess ? Result<RuleTestFile?>.Success(parsed.Value) : Result<RuleTestFile?>.Failure(parsed.Error);
    }

    private Error? LinkedFolder() =>
        RuleFolder.IsLink(new DirectoryInfo(TenetFolder)) || RuleFolder.IsLink(new DirectoryInfo(RulesFolder)) || RuleFolder.IsLink(new DirectoryInfo(TestsFolder))
            ? new Error(
                ErrorCode.PathIsLink,
                $".tenet, .tenet/rules or {FolderLabel} is a symbolic link, junction or other reparse point. A repository is untrusted, so no rule test file is loaded (FR-19).")
            : null;

    private static Error NotASlug() =>
        new(ErrorCode.ConfigInvalid, $"a rule id must be a slug of at most {RuleId.MaxLength} characters (lowercase letters, digits and single dashes; not only digits).");

    // The name is repository text that could hold anything, so it is not shown (R-ERR-5).
    private static Error NotNamedLikeATestFile() =>
        new(
            ErrorCode.ConfigInvalid,
            $"a file in {FolderLabel} is not named '<id>.test.yml' with a slug id (lowercase letters, digits and single dashes, at most {RuleId.MaxLength} characters, not only digits), so it is not loaded.");
}
