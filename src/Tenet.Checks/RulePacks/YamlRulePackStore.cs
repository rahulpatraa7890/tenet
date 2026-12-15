using System.Globalization;
using System.Text;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Checks.RulePacks;

/// <summary>
/// The rule pack files of <c>tenet rule export</c> and <c>tenet rule import</c> (SPEC.md §5.8, §7.20; FR-25; Repository,
/// R-PAT-4). A pack is untrusted data (FR-19): it is read through <see cref="IGuardedFiles"/> with the 1 MiB cap, never
/// through a link, and a file that reports a length of 0 is not opened. A pack is written as a whole file (§5.7), never
/// through a link (R-SEC-6), never into a folder that does not exist, and only when its text reads back as the same pack
/// within the cap. The base folder of each read and write is the folder of the file the developer named. No error shows
/// the path or a system message, which could hold anything (R-ERR-5).
/// </summary>
public sealed class YamlRulePackStore : IRulePackStore
{
    private readonly IGuardedFiles files;

    /// <summary>Creates the store over the guarded reader and writer.</summary>
    public YamlRulePackStore(IGuardedFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        this.files = files;
    }

    /// <inheritdoc />
    public Task<Result<RulePackContents>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Task.FromResult(Read(Path.GetFullPath(path)));
    }

    /// <inheritdoc />
    public Task<Result> WriteAsync(string path, RulePack pack, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(pack);
        return Task.FromResult(Write(Path.GetFullPath(path), pack));
    }

    private Result<RulePackContents> Read(string path)
    {
        var read = files.ReadText(Folder(path), path, RulePackLimits.MaxFileBytes);
        if (!read.IsSuccess)
        {
            return Result<RulePackContents>.Failure(RuleFileLabel.ForPack().ReadFailure(read.Error, RulePackLimits.MaxFileBytes));
        }

        return read.Value is { } text
            ? RulePackParser.Parse(text)
            : Result<RulePackContents>.Failure(new Error(ErrorCode.FileNotFound, "the pack file does not exist."));
    }

    private Result Write(string path, RulePack pack)
    {
        var text = RulePackWriter.Write(pack);
        if (Encoding.UTF8.GetByteCount(text) > RulePackLimits.MaxFileBytes)
        {
            return Result.Failure(new Error(ErrorCode.ConfigInvalid, string.Create(
                CultureInfo.InvariantCulture,
                $"the pack would be larger than 1 MiB ({RulePackLimits.MaxFileBytes} bytes), so it could not be imported; export fewer rules.")));
        }

        var again = RulePackParser.Parse(text);
        if (!again.IsSuccess
            || again.Value.Name != pack.Name
            || again.Value.Entries.Count != pack.Rules.Count
            || !again.Value.Entries.Zip(pack.Rules).All(pair => pair.First.Rule is { } read && RulePackWriter.Same(pair.Second, read)))
        {
            return Result.Failure(new Error(
                ErrorCode.ConfigInvalid, "the pack would not read back as the rules exported (SPEC.md §5.8), so it was not written."));
        }

        // DECISIONS P3-13 (3): the folder of --out is not created.
        var folder = Folder(path);
        if (!Directory.Exists(folder))
        {
            return Result.Failure(new Error(ErrorCode.FileNotFound, "the folder of the pack file does not exist; Tenet does not create it."));
        }

        var written = files.WriteText(folder, path, text, executable: false);
        return written.IsSuccess
            ? written
            : Result.Failure(written.Error.Code == ErrorCode.PathIsLink
                ? new Error(ErrorCode.PathIsLink, "the pack file is a link, which Tenet does not write through; nothing was written.")
                : new Error(written.Error.Code, "the pack file could not be written; nothing was written."));
    }

    private static string Folder(string path) => Path.GetDirectoryName(path) ?? path;
}
