using System.Text;
using Tenet.Checks.RuleTests;
using Tenet.Core.Checks;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The rule files <c>.tenet/rules/&lt;id&gt;.yml</c> of one repository (SPEC.md §5.3, §6; Repository, R-PAT-4). The folder
/// is untrusted (FR-19): a linked <c>.tenet</c> or <c>.tenet/rules</c>, more than 500 rule files or more than 5,000
/// entries loads no rule; each file is read through <see cref="IGuardedFiles"/> with the 64 KiB limit and parsed as data
/// only. Saving writes a whole file through <see cref="IGuardedFiles"/> (§5.7) and only a rule that loads again as
/// exactly the rule given (DECISIONS P3-1 n, p). The rule test files <c>.tenet/rules/tests/&lt;id&gt;.test.yml</c> are kept
/// by <see cref="RuleTestFiles"/> with the limits of SPEC.md §5.4 (DECISIONS P3-3 a, f). For approval it also tells whether a
/// rule id is used by a file in any letter case, and creates a new rule file without ever replacing one (DECISIONS P3-9 w, x).
/// </summary>
public sealed class YamlRuleFileStore : IRuleFileStore, IRuleFileCreation
{
    private const string Extension = ".yml";
    private const string TestExtension = ".test.yml";
    private const string FolderLabel = ".tenet/rules";

    private readonly string repositoryRoot;
    private readonly IGuardedFiles files;
    private readonly RuleTestFiles tests;

    /// <summary>Creates the store of the repository at <paramref name="repositoryRoot"/>.</summary>
    public YamlRuleFileStore(string repositoryRoot, IGuardedFiles files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(files);
        this.repositoryRoot = Path.GetFullPath(repositoryRoot);
        this.files = files;
        tests = new RuleTestFiles(this.repositoryRoot, files);
    }

    private string TenetFolder => Path.Combine(repositoryRoot, Core.Repository.TenetFolder.Name);

    private string RulesFolder => Path.Combine(TenetFolder, "rules");

    private string TestsFolder => Path.Combine(RulesFolder, "tests");

    /// <inheritdoc />
    public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(LoadAll(cancellationToken));

    /// <inheritdoc />
    public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Task.FromResult(Save(rule, createNew: false));
    }

    /// <inheritdoc />
    public Task<Result> CreateAsync(RuleFile rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Task.FromResult(Save(rule, createNew: true));
    }

    /// <inheritdoc />
    public Task<Result<RuleIdUse>> IdInUseAsync(string ruleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        return Task.FromResult(IdInUse(ruleId));
    }

    /// <inheritdoc />
    public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        return Task.FromResult(tests.Load(ruleId));
    }

    /// <inheritdoc />
    public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => Task.FromResult(tests.LoadAll(cancellationToken));

    /// <inheritdoc />
    public Task<Result> SaveTestsAsync(
        string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        ArgumentNullException.ThrowIfNull(valid);
        ArgumentNullException.ThrowIfNull(invalid);
        return Task.FromResult(tests.Save(ruleId, [.. valid.Select(item => item.Value)], [.. invalid.Select(item => item.Value)]));
    }

    private Result<RuleFileSet> LoadAll(CancellationToken cancellationToken)
    {
        try
        {
            if (IsLink(new DirectoryInfo(TenetFolder)) || IsLink(new DirectoryInfo(RulesFolder)))
            {
                return Result<RuleFileSet>.Failure(new Error(
                    ErrorCode.PathIsLink,
                    $".tenet or {FolderLabel} is a symbolic link, junction or other reparse point. A repository is untrusted, so no rule is loaded (FR-19)."));
            }

            if (!Directory.Exists(RulesFolder))
            {
                return Result<RuleFileSet>.Success(new RuleFileSet([], []));
            }

            var all = RuleFolder.ListUpTo(RulesFolder, RuleFileLimits.MaxFolderEntries);
            if (all.Count > RuleFileLimits.MaxFolderEntries)
            {
                return Result<RuleFileSet>.Failure(new Error(
                    ErrorCode.ConfigInvalid,
                    $"{FolderLabel} holds more than {RuleFileLimits.MaxFolderEntries} entries, so no rule is loaded."));
            }

            // A name ending in .yml in another letter case is kept, so it is reported rather than silently dropped.
            var entries = all.Where(entry => entry.Name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)).ToList();
            if (entries.Count > RuleFileLimits.MaxRuleFiles)
            {
                return Result<RuleFileSet>.Failure(new Error(
                    ErrorCode.ConfigInvalid,
                    $"{FolderLabel} holds more than {RuleFileLimits.MaxRuleFiles} rule files, so no rule is loaded."));
            }

            var rules = new List<RuleFile>();
            var failures = new List<RuleFileFailure>();
            foreach (var entry in entries.OrderBy(entry => entry.Name, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var loaded = Load(entry);
                if (loaded is null)
                {
                    continue;
                }

                if (loaded.IsSuccess)
                {
                    rules.Add(loaded.Value);
                }
                else
                {
                    failures.Add(new RuleFileFailure(RuleIdOf(entry.Name), loaded.Error));
                }
            }

            return Result<RuleFileSet>.Success(new RuleFileSet(rules, failures));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<RuleFileSet>.Failure(new Error(ErrorCode.FileWriteFailed, $"{FolderLabel} cannot be read."));
        }
    }

    // One rule file; null when it vanished since the folder was listed.
    private Result<RuleFile>? Load(FileSystemInfo entry)
    {
        if (!entry.Name.EndsWith(Extension, StringComparison.Ordinal))
        {
            return Result<RuleFile>.Failure(new Error(
                ErrorCode.ConfigInvalid,
                $"a file in {FolderLabel} ends in '.yml' in another letter case; rule files end in lowercase '.yml', so it is not loaded."));
        }

        var id = entry.Name[..^Extension.Length];
        if (!RuleId.IsValid(id))
        {
            // The name is repository text that could hold anything, so it is not shown (R-ERR-5).
            return Result<RuleFile>.Failure(new Error(
                ErrorCode.ConfigInvalid,
                $"a file in {FolderLabel} is not named '<id>.yml' with a slug id (lowercase letters, digits and single dashes, at most {RuleId.MaxLength} characters, not only digits), so it is not loaded."));
        }

        var label = new RuleFileLabel(id);
        if (IsLink(entry))
        {
            return Result<RuleFile>.Failure(new Error(ErrorCode.PathIsLink, $"{label.Path}: the file is a link, which Tenet does not read (FR-19)."));
        }

        if (entry is DirectoryInfo)
        {
            return Result<RuleFile>.Failure(label.Invalid("this is a folder, not a rule file."));
        }

        var text = files.ReadText(repositoryRoot, entry.FullName, RuleFileLimits.MaxFileBytes);
        if (!text.IsSuccess)
        {
            return Result<RuleFile>.Failure(label.ReadFailure(text.Error, RuleFileLimits.MaxFileBytes));
        }

        return text.Value is { } content ? RuleFileParser.Parse(content, id) : null;
    }

    // DECISIONS P3-9 (x), (y): any entry named `<id>.yml` in the rules folder or `<id>.test.yml` in the tests folder, in any
    // letter case (on a case-insensitive file system writing `<id>.yml` would replace `<ID>.YML`), loaded or not.
    private Result<RuleIdUse> IdInUse(string ruleId)
    {
        try
        {
            if (IsLink(new DirectoryInfo(TenetFolder)) || IsLink(new DirectoryInfo(RulesFolder)) || IsLink(new DirectoryInfo(TestsFolder)))
            {
                return Result<RuleIdUse>.Failure(new Error(
                    ErrorCode.PathIsLink, $".tenet, {FolderLabel} or {FolderLabel}/tests is a symbolic link, junction or other reparse point (FR-19)."));
            }

            if (Named(RulesFolder, ruleId + Extension) is not { } ruleFile)
            {
                return TooCrowded();
            }

            if (ruleFile)
            {
                return Result<RuleIdUse>.Success(RuleIdUse.RuleFile);
            }

            return Named(TestsFolder, ruleId + TestExtension) is { } testFile
                ? Result<RuleIdUse>.Success(testFile ? RuleIdUse.TestFile : RuleIdUse.None)
                : TooCrowded();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<RuleIdUse>.Failure(new Error(ErrorCode.FileWriteFailed, $"{FolderLabel} or {FolderLabel}/tests cannot be read."));
        }
    }

    // Whether `folder` holds an entry named `name` ignoring letter case; null when it holds too many entries to tell.
    private static bool? Named(string folder, string name)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }

        var entries = RuleFolder.ListUpTo(folder, RuleFileLimits.MaxFolderEntries);
        return entries.Count > RuleFileLimits.MaxFolderEntries
            ? null
            : entries.Any(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static Result<RuleIdUse> TooCrowded() => Result<RuleIdUse>.Failure(new Error(
        ErrorCode.ConfigInvalid, $"{FolderLabel} or {FolderLabel}/tests holds more than {RuleFileLimits.MaxFolderEntries} entries."));

    private Result Save(RuleFile rule, bool createNew)
    {
        if (!RuleId.IsValid(rule.Id))
        {
            return Result.Failure(new Error(
                ErrorCode.ConfigInvalid, $"a rule id must be a slug of at most {RuleId.MaxLength} characters, not only digits; the rule was not saved."));
        }

        var label = new RuleFileLabel(rule.Id);
        if (rule.Check.RuleId != rule.Id || rule.Check.Rule.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return Result.Failure(label.Invalid("the rule's check does not belong to this rule or its rule object is not a mapping; it was not saved."));
        }

        var text = RuleFileWriter.Write(rule);
        if (Encoding.UTF8.GetByteCount(text) > RuleFileLimits.MaxFileBytes)
        {
            return Result.Failure(label.Invalid($"the rule file would be larger than {RuleFileLimits.MaxFileBytes} bytes; it was not saved."));
        }

        // A rule is written only if it loads again, exactly as every reader will load it, as the rule given.
        var again = RuleFileParser.Parse(text, rule.Id);
        if (!again.IsSuccess)
        {
            return Result.Failure(again.Error);
        }

        if (!RuleFileComparison.Same(rule, again.Value))
        {
            return Result.Failure(label.Invalid("the rule would load back differently from the rule given; it was not saved."));
        }

        var path = Path.Combine(RulesFolder, rule.Id + Extension);
        var written = createNew ? files.CreateText(repositoryRoot, path, text) : files.WriteText(repositoryRoot, path, text, executable: false);
        if (written.IsSuccess)
        {
            return written;
        }

        // DECISIONS P3-9 (w): a rule file is never overwritten, also when it appeared after the caller's check.
        return Result.Failure(written.Error.Code == ErrorCode.FileExists
            ? new Error(ErrorCode.RuleIdInUse, $"{label.Path} already exists and is never overwritten; nothing was written.")
            : label.WriteFailure(written.Error));
    }

    private static bool IsLink(FileSystemInfo entry) => RuleFolder.IsLink(entry);

    // The rule id a file name stands for: `<id>.yml` with a slug id, else null (the name is then not shown).
    private static string? RuleIdOf(string name) =>
        name.EndsWith(Extension, StringComparison.Ordinal) && RuleId.IsValid(name[..^Extension.Length]) ? name[..^Extension.Length] : null;
}
