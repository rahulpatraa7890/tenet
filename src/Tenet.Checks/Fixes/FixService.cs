using Tenet.Checks.Targets;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.Fixes;

/// <summary>
/// <c>tenet fix</c> (SPEC.md §2, §7.19 step 5 and its details; DECISIONS W4-f T4.15-3 … T4.15-5; FR-24): loads the rule
/// files (the rules that load are used, each load failure is reported), narrows them to <c>--rule</c>, picks the changed
/// lines as <c>tenet check --changed</c> or the whole named files, finds the hits to fix and makes each file's fixes through
/// the <see cref="FileFixer"/>. A file that cannot be fixed is reported and the others are still fixed. Run only on the
/// developer's command: no hook and no CI run builds it. A git, engine or database failure is the result's failure.
/// </summary>
public sealed class FixService
{
    private readonly IRuleFileStore ruleFiles;
    private readonly CheckTargetSelector targets;
    private readonly FixHitFinder finder;
    private readonly FileFixer fixer;
    private readonly string repositoryRoot;
    private readonly bool changedLinesOnly;

    /// <summary>
    /// <c>tenet fix</c> in the repository at <paramref name="repositoryRoot"/>; <paramref name="changedLinesOnly"/> is the
    /// repo config's <c>checks.changed_lines_only</c>, as for <c>tenet check --changed</c>.
    /// </summary>
    public FixService(IRuleFileStore ruleFiles, CheckTargetSelector targets, FixHitFinder finder, FileFixer fixer, string repositoryRoot, bool changedLinesOnly)
    {
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(finder);
        ArgumentNullException.ThrowIfNull(fixer);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        this.ruleFiles = ruleFiles;
        this.targets = targets;
        this.finder = finder;
        this.fixer = fixer;
        this.repositoryRoot = repositoryRoot;
        this.changedLinesOnly = changedLinesOnly;
    }

    /// <summary>Runs the fix <paramref name="request"/> asks for.</summary>
    public async Task<Result<FixReport>> RunAsync(FixRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        var rules = loaded.IsSuccess ? loaded.Value.Rules : [];
        IReadOnlyList<RuleFileFailure> failures = loaded.IsSuccess ? loaded.Value.Failures : [new RuleFileFailure(null, loaded.Error)];
        if (request.RuleId is { } ruleId)
        {
            rules = [.. rules.Where(rule => rule.Id == ruleId)];
            if (rules.Count == 0)
            {
                return Result<FixReport>.Success(new FixReport(failures, [], [], []) { UnknownRule = true });
            }
        }

        var selected = await SelectAsync(request.Files, cancellationToken).ConfigureAwait(false);
        if (!selected.IsSuccess)
        {
            return Result<FixReport>.Failure(selected.Error);
        }

        var found = await finder.FindAsync(repositoryRoot, rules, selected.Value.Files, selected.Value.ChangedLines, cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Result<FixReport>.Failure(found.Error);
        }

        var byId = found.Value.Rules.ToDictionary(rule => rule.Id, StringComparer.Ordinal);
        var fixedFiles = new List<FixedFile>();
        var failed = new List<FixFailure>();
        foreach (var file in found.Value.Hits.GroupBy(hit => hit.File, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            IReadOnlyList<FixTarget> fileTargets =
            [
                .. file.GroupBy(hit => hit.RuleId, StringComparer.Ordinal)
                    .Select(hits => new FixTarget(byId[hits.Key].Check, byId[hits.Key].Fix!, hits.Select(hit => hit.Line).ToHashSet())),
            ];
            var outcome = await fixer.FixAsync(file.Key, fileTargets, request.DryRun, cancellationToken).ConfigureAwait(false);
            if (!outcome.IsSuccess)
            {
                failed.Add(new FixFailure(file.Key, outcome.Error.Message));
            }
            else if (outcome.Value is { } changed)
            {
                fixedFiles.Add(changed);
            }
        }

        return Result<FixReport>.Success(new FixReport(failures, [.. selected.Value.Notices, .. found.Value.Notices], fixedFiles, failed));
    }

    // Without --files, the lines tenet check --changed checks; with --files, the whole named files that are plain files in
    // the working tree (a folder or a missing file is skipped with a notice).
    private async Task<Result<CheckTargets>> SelectAsync(IReadOnlyList<string>? named, CancellationToken cancellationToken)
    {
        if (named is null)
        {
            return await targets.SelectAsync(CheckMode.Changed, ci: false, changedLinesOnly, only: null, include: null, cancellationToken).ConfigureAwait(false);
        }

        var files = new List<string>();
        var skipped = new List<HitFilterNotice>();
        foreach (var file in named)
        {
            if (File.Exists(Path.Combine(repositoryRoot, file.Replace('/', Path.DirectorySeparatorChar))))
            {
                files.Add(file);
            }
            else
            {
                skipped.Add(new HitFilterNotice(file, 0, $"fix: skipped {file}: not a file in the working tree"));
            }
        }

        return Result<CheckTargets>.Success(new CheckTargets(files, null, new Dictionary<string, string>(StringComparer.Ordinal)) { Notices = skipped });
    }
}
