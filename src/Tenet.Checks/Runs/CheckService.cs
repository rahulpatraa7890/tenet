using Tenet.Checks.RuleTests;
using Tenet.Checks.Targets;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.Runs;

/// <summary>
/// <c>tenet check</c> (SPEC.md §2, §7.8; FR-10; DECISIONS W4-d T4.5, W4-f T4.5-1 … T4.5-3): loads the rule files (the rules
/// that load are checked and each load failure is reported), picks the files and lines of its mode, runs the check with the
/// source <c>check</c>, or <c>ci</c> under <c>--ci</c>, where the rule tests run too. A git, engine or database failure, and
/// a rule test run that cannot finish, is the result's failure. Rule health is evaluated by T4.10.
/// </summary>
public sealed class CheckService
{
    private readonly IRuleFileStore ruleFiles;
    private readonly CheckTargetSelector targets;
    private readonly ICheckRunner runner;
    private readonly RuleTestSuite ruleTests;
    private readonly string repositoryRoot;
    private readonly bool changedLinesOnly;

    /// <summary>
    /// A check of the repository at <paramref name="repositoryRoot"/>; <paramref name="changedLinesOnly"/> is the repo
    /// config's <c>checks.changed_lines_only</c>.
    /// </summary>
    public CheckService(
        IRuleFileStore ruleFiles, CheckTargetSelector targets, ICheckRunner runner, RuleTestSuite ruleTests, string repositoryRoot, bool changedLinesOnly)
    {
        ArgumentNullException.ThrowIfNull(ruleFiles);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(ruleTests);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        this.ruleFiles = ruleFiles;
        this.targets = targets;
        this.runner = runner;
        this.ruleTests = ruleTests;
        this.repositoryRoot = repositoryRoot;
        this.changedLinesOnly = changedLinesOnly;
    }

    /// <summary>Runs the check <paramref name="request"/> asks for.</summary>
    public async Task<Result<CheckReport>> RunAsync(CheckRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // A rules folder that does not load (a link, too many files) loads no rule: one failure, and nothing is checked.
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        var rules = loaded.IsSuccess ? loaded.Value.Rules : [];
        IReadOnlyList<RuleFileFailure> failures = loaded.IsSuccess ? loaded.Value.Failures : [new RuleFileFailure(null, loaded.Error)];

        var selected = await targets.SelectAsync(request.Mode, request.Ci, changedLinesOnly, request.Files, cancellationToken).ConfigureAwait(false);
        if (!selected.IsSuccess)
        {
            return Result<CheckReport>.Failure(selected.Error);
        }

        var run = await runner.RunAsync(
            new CheckRunRequest(
                repositoryRoot,
                rules,
                selected.Value.Files,
                selected.Value.ChangedLines,
                request.Ci ? ViolationSource.Ci : ViolationSource.Check,
                SessionId: null,
                Tool: null,
                SessionModel: null,
                FindUnusedSuppressions: request.Mode == CheckMode.All)
            {
                StagedFiles = selected.Value.StagedFiles,
            },
            cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<CheckReport>.Failure(run.Error);
        }

        RuleTestReport? tested = null;
        if (request.Ci)
        {
            var tests = await ruleTests.RunAsync(null, cancellationToken).ConfigureAwait(false);
            if (!tests.IsSuccess)
            {
                return Result<CheckReport>.Failure(tests.Error);
            }

            tested = tests.Value;
        }

        return Result<CheckReport>.Success(new CheckReport(run.Value, failures, tested));
    }
}
