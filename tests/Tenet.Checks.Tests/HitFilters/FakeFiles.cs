using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Checks.Tests.HitFilters;

/// <summary>Working-tree files held in memory by full path; records every read and its limit.</summary>
internal sealed class FakeFiles : IGuardedFiles
{
    public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

    public List<(string BaseFolder, string Path, int MaxBytes)> Reads { get; } = [];

    public Result<string?> ReadText(string baseFolder, string path, int maxBytes)
    {
        Reads.Add((baseFolder, path, maxBytes));
        return Unreadable.Contains(path)
            ? Result<string?>.Failure(new Error(ErrorCode.FileNotEditable, "unreadable"))
            : Result<string?>.Success(Texts.TryGetValue(path, out var text) ? text : null);
    }

    public Result WriteText(string baseFolder, string path, string text, bool executable) =>
        throw new NotSupportedException("the hit filters only read");

    public Result CreateText(string baseFolder, string path, string text) =>
        throw new NotSupportedException("the hit filters only read");
}
