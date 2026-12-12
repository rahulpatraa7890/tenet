using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Agent.Backtests;

/// <summary>
/// The tracked files of a backtest's current hits, read in pages (SPEC.md §7.6, §7.13; DECISIONS P3-6 (t)). The whole
/// index is asked for first; a listing over a page's limit is asked for again folder by folder, from the folders of the
/// working tree: each subfolder as its own page, and the folder's own files in batches of literal paths. A batch still
/// over the limit, or more than <see cref="BacktestLimits.MaxTrackedFiles"/> files, makes the listing incomplete, never a
/// failure; the files listed so far are kept. Folder names only ever become literal pathspecs (R-SEC-9).
/// </summary>
internal sealed class TrackedFileListing(IGitIndexListing index, string repoRoot, BacktestLimits limits)
{
    // The most characters of literal paths in one git call: Windows limits a command line to 32,767 characters.
    private const int PathBudget = 16_000;

    // Hidden and system folders are read too; a folder that cannot be opened is left out, as its files could not be checked.
    private static readonly EnumerationOptions OneFolder = new() { AttributesToSkip = 0, IgnoreInaccessible = true };

    /// <summary>The index entries, each path once, and whether every tracked file was listed.</summary>
    public async Task<Result<TrackedFiles>> ListAsync(CancellationToken cancellationToken)
    {
        var listed = new Listed(limits.MaxTrackedFiles);
        var folders = new Queue<string>(["."]);
        while (folders.TryDequeue(out var folder))
        {
            var page = await index.ListAsync([folder], limits.IndexPageBytes, cancellationToken).ConfigureAwait(false);
            if (page.IsSuccess)
            {
                if (!listed.Add(page.Value))
                {
                    break;
                }

                continue;
            }

            if (page.Error.Code != ErrorCode.ProcessOutputTooLarge)
            {
                return Result<TrackedFiles>.Failure(page.Error);
            }

            var directory = new DirectoryInfo(folder == "." ? repoRoot : Path.Combine(repoRoot, folder));
            if (!directory.Exists || directory.LinkTarget is not null)
            {
                // Files below a link are never checked, so they are not missing.
                continue;
            }

            foreach (var subfolder in directory.EnumerateDirectories("*", OneFolder))
            {
                if (!(folder == "." && subfolder.Name == ".git"))
                {
                    folders.Enqueue(Child(folder, subfolder.Name));
                }
            }

            foreach (var batch in Batches(directory.EnumerateFiles("*", OneFolder).Select(file => Child(folder, file.Name))))
            {
                var files = await index.ListAsync(batch, limits.IndexPageBytes, cancellationToken).ConfigureAwait(false);
                if (files.IsSuccess)
                {
                    if (!listed.Add(files.Value))
                    {
                        break;
                    }
                }
                else if (files.Error.Code == ErrorCode.ProcessOutputTooLarge)
                {
                    listed.MarkIncomplete();
                }
                else
                {
                    return Result<TrackedFiles>.Failure(files.Error);
                }
            }

            if (listed.Full)
            {
                break;
            }
        }

        return Result<TrackedFiles>.Success(new TrackedFiles(listed.Entries, listed.Complete));
    }

    private static string Child(string folder, string name) => folder == "." ? name : $"{folder}/{name}";

    private static IEnumerable<string[]> Batches(IEnumerable<string> paths)
    {
        var batch = new List<string>();
        var length = 0;
        foreach (var path in paths)
        {
            if (batch.Count > 0 && length + path.Length > PathBudget)
            {
                yield return [.. batch];
                batch.Clear();
                length = 0;
            }

            batch.Add(path);
            length += path.Length + 20;
        }

        if (batch.Count > 0)
        {
            yield return [.. batch];
        }
    }

    // The entries listed so far, each path once, up to the limit.
    private sealed class Listed(int maxEntries)
    {
        private readonly HashSet<string> paths = new(StringComparer.Ordinal);
        private readonly List<GitIndexEntry> entries = [];

        public IReadOnlyList<GitIndexEntry> Entries => entries;

        public bool Complete { get; private set; } = true;

        public bool Full { get; private set; }

        // Adds the entries; false (and incomplete) when the limit is passed.
        public bool Add(IEnumerable<GitIndexEntry> page)
        {
            foreach (var entry in page.Where(entry => paths.Add(entry.Path)))
            {
                if (entries.Count == maxEntries)
                {
                    Complete = false;
                    Full = true;
                    return false;
                }

                entries.Add(entry);
            }

            return true;
        }

        // A batch that could not be listed: the listing is incomplete but goes on.
        public void MarkIncomplete() => Complete = false;
    }
}

/// <summary>The tracked files listed, and whether that is every one of them.</summary>
internal sealed record TrackedFiles(IReadOnlyList<GitIndexEntry> Entries, bool Complete);
