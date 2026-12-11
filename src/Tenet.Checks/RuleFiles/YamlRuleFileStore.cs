using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The rule files <c>.tenet/rules/&lt;id&gt;.yml</c> of one repository (SPEC.md §5.3, §6; Repository, R-PAT-4). The folder
/// is untrusted (FR-19): a linked <c>.tenet</c> or <c>.tenet/rules</c>, more than 500 rule files or more than 5,000
/// entries loads no rule; each file is read through <see cref="IGuardedFiles"/> with the 64 KiB limit and parsed as data
/// only. Saving writes a whole file through <see cref="IGuardedFiles"/> (§5.7) and only a rule that loads again as
/// exactly the rule given (DECISIONS P3-1 n, p).
/// </summary>
public sealed class YamlRuleFileStore : IRuleFileStore
{
    private const string Extension = ".yml";
    private const string FolderLabel = ".tenet/rules";

    private readonly string repositoryRoot;
    private readonly IGuardedFiles files;

    /// <summary>Creates the store of the repository at <paramref name="repositoryRoot"/>.</summary>
    public YamlRuleFileStore(string repositoryRoot, IGuardedFiles files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(files);
        this.repositoryRoot = Path.GetFullPath(repositoryRoot);
        this.files = files;
    }

    private string TenetFolder => Path.Combine(repositoryRoot, Core.Repository.TenetFolder.Name);

    private string RulesFolder => Path.Combine(TenetFolder, "rules");

    /// <inheritdoc />
    public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(LoadAll(cancellationToken));

    /// <inheritdoc />
    public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return Task.FromResult(Save(rule));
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

            // Stops one entry past the limit, so a folder with a huge number of entries is never listed in full.
            var all = new DirectoryInfo(RulesFolder)
                .EnumerateFileSystemInfos("*", new EnumerationOptions { MatchType = MatchType.Simple, AttributesToSkip = 0, IgnoreInaccessible = false })
                .Take(RuleFileLimits.MaxFolderEntries + 1)
                .ToList();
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
            var failures = new List<Error>();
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
                    failures.Add(loaded.Error);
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
                $"a file in {FolderLabel} is not named '<id>.yml' with a slug id (lowercase letters, digits and single dashes, at most {RuleId.MaxLength} characters), so it is not loaded."));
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
            return Result<RuleFile>.Failure(text.Error.Code switch
            {
                ErrorCode.PathIsLink => new Error(ErrorCode.PathIsLink, $"{label.Path}: the file or a folder above it is a link, which Tenet does not read (FR-19)."),
                ErrorCode.FileNotEditable => label.Invalid($"the file is larger than {RuleFileLimits.MaxFileBytes} bytes or is not UTF-8 text."),
                _ => label.Invalid("the file cannot be read."),
            });
        }

        return text.Value is { } content ? RuleFileParser.Parse(content, id) : null;
    }

    private Result Save(RuleFile rule)
    {
        if (!RuleId.IsValid(rule.Id))
        {
            return Result.Failure(new Error(
                ErrorCode.ConfigInvalid, $"a rule id must be a slug of at most {RuleId.MaxLength} characters; the rule was not saved."));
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

        var written = files.WriteText(repositoryRoot, Path.Combine(RulesFolder, rule.Id + Extension), text, executable: false);

        // The writer's message names a local path and a system message; the user sees the rule file and a reason (R-ERR-5).
        return written.IsSuccess
            ? written
            : Result.Failure(written.Error.Code == ErrorCode.PathIsLink
                ? new Error(ErrorCode.PathIsLink, $"{label.Path}: the file or a folder above it is a link, which Tenet does not write through; it was not saved.")
                : new Error(written.Error.Code, $"{label.Path}: the file could not be written; it was not saved."));
    }

    // LinkTarget also catches a dangling link; a path that does not exist reports every attribute bit, so the attribute
    // is read only for one that exists.
    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
}
