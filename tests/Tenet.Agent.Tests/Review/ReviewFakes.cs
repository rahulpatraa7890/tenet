using System.Text.Json;
using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Commit = Tenet.Core.Domain.Commit;
using Tenet.Core.Git;
using Tenet.Core.Handoff;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Tests.Review;

/// <summary>In-memory fakes of the review's collaborators (R-TEST-4), recording every call in one shared log.</summary>
internal sealed class ReviewFakes
{
    public const string CandidateRuleId = "db-via-repository";
    public const string Sha1 = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    public const string Sha2 = "b1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    public const string S1 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    public const string S2 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a02";
    public const string CheckBody = """{"pattern":"db.query($$$)"}""";
    public static readonly DateTimeOffset Now = new(2026, 12, 12, 23, 30, 0, TimeSpan.Zero);

    public ReviewFakes()
    {
        Candidates = new FakeCandidates(Log);
        Corrections = new FakeCorrections();
        Git = new FakeGit();
        Rules = new FakeRules(Log);
        Conflicts = new FakeConflicts(Log);
        Tester = new FakeTester(Log);
        Index = new FakeIndex(Log);
        Agents = new FakeAgents(Log);
        Parser = new FakeParser();
        Engine = new FakeEngine();
        Editor = new FakeEditor();
        Document = new FakeDocument();
        Backtester = new FakeBacktester(Log);
    }

    public FakeBacktester Backtester { get; }

    public List<string> Log { get; } = [];

    public FakeCandidates Candidates { get; }

    public FakeCorrections Corrections { get; }

    public FakeGit Git { get; }

    public FakeRules Rules { get; }

    public FakeConflicts Conflicts { get; }

    public FakeTester Tester { get; }

    public FakeIndex Index { get; }

    public FakeAgents Agents { get; }

    public FakeParser Parser { get; }

    public FakeEngine Engine { get; }

    public FakeEditor Editor { get; }

    public FakeDocument Document { get; }

    public IRedactor Redactor { get; } = Tenet.Core.Redaction.Redactor.Create([]).Value;

    public IClock Clock { get; } = new FixedClock(Now);

    public static string Evidence(int pastCatches = 2, int currentHits = 1) => BacktestEvidenceJson.Serialize(
        new BacktestEvidence(10, 500, false, 0, 0, pastCatches, [], false, currentHits, [], false),
        Tenet.Core.Redaction.Redactor.Create([]).Value).Value;

    public static RuleCandidate Learned(long id = 1, long clusterId = 7, string? backtest = null) => new(
        id, RuleCandidateOrigin.Learned, clusterId, CandidateRuleId, "Route files must not call the database.", "Keeps queries in one place.",
        "typescript", ["src/routes/**/*.ts"], "ast-grep", CheckBody, null, null, "Move the call into a repository.", [], null, null,
        backtest ?? Evidence(), RuleCandidateStatus.Proposed);

    public static RuleCandidate Words(params CandidateExample[] examples) => Learned() with
    {
        Origin = RuleCandidateOrigin.Words,
        ClusterId = null,
        Examples = examples,
    };

    public static Correction Silent(string session, string sha, string before, string? after) =>
        new(0, CorrectionSource.SilentGit, session, "m", sha, "src/routes/a.ts", "typescript", Now, before, after, null, 7, "e");

    public static Correction Chat(string session, string before, string? after) =>
        new(0, CorrectionSource.Chat, session, "m", null, "src/routes/a.ts", "typescript", Now, before, after, "Use the repository.", 7, "e");

    public static RuleFile ExistingRule(string id) => new(
        id, "s", "r", RuleMode.Warn, [new WordsOrigin("Ann")], new RuleBacktest(0, 0), "Ann", new DateOnly(2026, 1, 1),
        new RuleCheck(id, "typescript", ["**/*.ts"], JsonDocument.Parse("""{"pattern":"x"}""").RootElement), null, "m");

    internal sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    internal sealed class FakeCandidates(List<string> log) : IRuleCandidateStore
    {
        public Dictionary<long, RuleCandidate> Stored { get; } = [];

        public Error? TransitionFailure { get; set; }

        public Error? GetFailure { get; set; }

        public List<(long Id, CandidateRuleUpdate Update)> Updates { get; } = [];

        public Task<Result<long?>> AddAsync(NewRuleCandidate candidate, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<RuleCandidate?>> GetAsync(long id, CancellationToken cancellationToken) => Task.FromResult(GetFailure is { } failure
            ? Result<RuleCandidate?>.Failure(failure)
            : Result<RuleCandidate?>.Success(Stored.GetValueOrDefault(id)));

        public Task<Result<IReadOnlyList<RuleCandidate>>> ListProposedAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<RuleCandidate>>.Success(
                [.. Stored.Values.Where(candidate => candidate.Status == RuleCandidateStatus.Proposed).OrderBy(candidate => candidate.Id)]));

        public Task<Result<bool>> TransitionAsync(long id, RuleCandidateStatus to, CancellationToken cancellationToken)
        {
            log.Add("transition " + to);
            if (TransitionFailure is { } failure)
            {
                return Task.FromResult(Result<bool>.Failure(failure));
            }

            if (!Stored.TryGetValue(id, out var candidate))
            {
                return Task.FromResult(Result<bool>.Success(false));
            }

            Stored[id] = candidate with { Status = to };
            return Task.FromResult(Result<bool>.Success(true));
        }

        public Task<Result<bool>> UpdateRuleAsync(long id, CandidateRuleUpdate update, CancellationToken cancellationToken)
        {
            log.Add("update");
            Updates.Add((id, update));
            if (!Stored.TryGetValue(id, out var candidate))
            {
                return Task.FromResult(Result<bool>.Success(false));
            }

            Stored[id] = candidate with
            {
                Summary = update.Summary.Value,
                Rationale = update.Rationale.Value,
                Files = [.. update.Files.Select(file => file.Value)],
                CheckBody = update.CheckBody.Value,
                Message = update.Message.Value,
                BacktestJson = update.BacktestJson.Value,
                Fix = update.DroppedFixReason is null ? candidate.Fix : null,
                FixRejectedReason = update.DroppedFixReason is { } reason ? reason.Value : candidate.FixRejectedReason,
            };
            return Task.FromResult(Result<bool>.Success(true));
        }

        public Task<Result<bool>> UpdateBacktestAsync(long id, Redacted<string> backtestJson, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used by review");
    }

    internal sealed class FakeCorrections : ICorrectionStore
    {
        public List<Correction> InCluster { get; } = [];

        public Task<Result<bool>> AddAsync(NewCorrection correction, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<Correction?>> GetAsync(EvidenceRef evidence, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<IReadOnlyList<Correction>>> ListUnclusteredAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<IReadOnlyList<Correction>>> ListByClusterAsync(long clusterId, CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<Correction>>.Success(clusterId == 7 ? [.. InCluster] : []));
    }

    internal sealed class FakeGit : IGitClient
    {
        public Result<string?> UserName { get; set; } = Result<string?>.Success("Ann Example");

        public Task<Result<string?>> UserNameAsync(CancellationToken cancellationToken) => Task.FromResult(UserName);

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<Version>> VersionAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");
    }

    internal sealed class FakeRules(List<string> log) : IRuleFileStore, IRuleFileCreation
    {
        public List<RuleFile> Files { get; } = [];

        public List<RuleFileFailure> Failures { get; } = [];

        public Error? LoadFailure { get; set; }

        public RuleIdUse InUse { get; set; } = RuleIdUse.None;

        public Error? InUseFailure { get; set; }

        public Error? CreateFailure { get; set; }

        public Error? SaveTestsFailure { get; set; }

        public List<RuleFile> Saved { get; } = [];

        public List<(string Id, IReadOnlyList<string> Valid, IReadOnlyList<string> Invalid)> SavedTests { get; } = [];

        public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(LoadFailure is { } failure
            ? Result<RuleFileSet>.Failure(failure)
            : Result<RuleFileSet>.Success(new RuleFileSet([.. Files], [.. Failures])));

        public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => throw new InvalidOperationException("approval creates, never saves over");

        public Task<Result<RuleIdUse>> IdInUseAsync(string ruleId, CancellationToken cancellationToken) => Task.FromResult(InUseFailure is { } failure
            ? Result<RuleIdUse>.Failure(failure)
            : Result<RuleIdUse>.Success(InUse));

        public Task<Result> CreateAsync(RuleFile rule, CancellationToken cancellationToken)
        {
            log.Add("save rule");
            if (CreateFailure is { } failure)
            {
                return Task.FromResult(Result.Failure(failure));
            }

            Saved.Add(rule);
            Files.Add(rule);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");

        public Task<Result> SaveTestsAsync(
            string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken)
        {
            log.Add("save tests");
            if (SaveTestsFailure is { } failure)
            {
                return Task.FromResult(Result.Failure(failure));
            }

            SavedTests.Add((ruleId, [.. valid.Select(item => item.Value)], [.. invalid.Select(item => item.Value)]));
            return Task.FromResult(Result.Success());
        }
    }

    internal sealed class FakeConflicts(List<string> log) : IRuleConflictChecker
    {
        public Result<IReadOnlyList<RuleConflict>> Answer { get; set; } = Result<IReadOnlyList<RuleConflict>>.Success([]);

        public List<IReadOnlyList<string>> Asked { get; } = [];

        public Task<Result<IReadOnlyList<RuleConflict>>> FindAsync(
            string language, IReadOnlyList<Redacted<string>> validExamples, CancellationToken cancellationToken)
        {
            log.Add("conflicts");
            Asked.Add([.. validExamples.Select(example => example.Value)]);
            return Task.FromResult(Answer);
        }
    }

    internal sealed class FakeTester(List<string> log) : IRuleTester
    {
        public IReadOnlyList<string> Problems { get; set; } = [];

        public Error? Failure { get; set; }

        // The problems reported only when the tests get a fix, as the real tester reports a fix that fails (SPEC.md §7.19 step 3).
        public IReadOnlyList<string> FixProblems { get; set; } = [];

        public List<(RuleCheck Rule, RuleTestFile Tests)> Tested { get; } = [];

        public List<string?> Fixes { get; } = [];

        public Task<Result<RuleTestOutcome>> TestAsync(RuleCheck rule, string? fix, RuleTestFile tests, CancellationToken cancellationToken)
        {
            log.Add("tests");
            Tested.Add((rule, tests));
            Fixes.Add(fix);
            return Task.FromResult(Failure is { } failure
                ? Result<RuleTestOutcome>.Failure(failure)
                : Result<RuleTestOutcome>.Success(new RuleTestOutcome(
                    rule.RuleId, tests.Valid.Count, tests.Invalid.Count, fix is null ? Problems : [.. Problems, .. FixProblems])));
        }
    }

    internal sealed class FakeIndex(List<string> log) : IRuleIndex
    {
        public List<IReadOnlyList<NewRuleIndexEntry>> Replaced { get; } = [];

        public Task<Result> ReplaceAllAsync(IReadOnlyList<NewRuleIndexEntry> rules, CancellationToken cancellationToken)
        {
            log.Add("index");
            Replaced.Add(rules);
            return Task.FromResult(Result.Success());
        }

        public Task<Result<IReadOnlyList<Rule>>> ListAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");
    }

    internal sealed class FakeAgents(List<string> log) : IAgentsBlockWriter
    {
        public Result<AgentsBlockWrite> Answer { get; set; } = Result<AgentsBlockWrite>.Success(new AgentsBlockWrite(AgentsBlockOutcome.Updated, 0));

        public Task<Result<AgentsBlockWrite>> UpdateAsync(CancellationToken cancellationToken)
        {
            log.Add("agents");
            return Task.FromResult(Answer);
        }

        public Task<Result<AgentsBlockWrite>> InstallAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("not used by review");
    }

    // Parses the rule object as JSON (the stored check body is JSON) and checks nothing else unless told to refuse.
    internal sealed class FakeParser : ICandidateRuleParser
    {
        public bool Refuse { get; set; }

        public List<CandidateRuleText> Parsed { get; } = [];

        public Result<RuleCheck> Parse(CandidateRuleText candidate)
        {
            Parsed.Add(candidate);
            return Refuse
                ? Result<RuleCheck>.Failure(new Error(ErrorCode.RuleInvalid, "the generated rule: 'summary' is too long."))
                : Result<RuleCheck>.Success(new RuleCheck(
                    candidate.RuleId, candidate.Language, [.. candidate.Files], JsonDocument.Parse(candidate.RuleYaml).RootElement.Clone()));
        }
    }

    // Hits a snippet when it contains the rule's pattern text with "($$$)" removed.
    internal sealed class FakeEngine : ICheckEngine
    {
        public string Name => "fake";

        public Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken) => Task.FromResult(Result.Success());

        public Task<Result<IReadOnlyList<Hit>>> RunAsync(
            IReadOnlyList<RuleCheck> rules, string repoRoot, IReadOnlyList<string> repoRelativeFiles, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used by review");

        public Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(IReadOnlyList<RuleCheck> rules, string snippet, CancellationToken cancellationToken)
        {
            var pattern = rules[0].Rule.GetProperty("pattern").GetString()!.Replace("($$$)", string.Empty, StringComparison.Ordinal);
            IReadOnlyList<Hit> hits = snippet.Contains(pattern, StringComparison.Ordinal) ? [new Hit(rules[0].RuleId, string.Empty, 1)] : [];
            return Task.FromResult(Result<IReadOnlyList<Hit>>.Success(hits));
        }
    }

    // DECISIONS P3-9 (v): the backtest of an edited rule; answers 5 past catches and 3 current hits unless told otherwise.
    internal sealed class FakeBacktester(List<string> log) : IBacktester
    {
        public Result<BacktestEvidence> Answer { get; set; } =
            Result<BacktestEvidence>.Success(new BacktestEvidence(20, 500, false, 0, 0, 5, [], false, 3, [], false));

        public List<RuleCheck> Ran { get; } = [];

        public Task<Result<BacktestEvidence>> RunAsync(RuleCheck rule, CancellationToken cancellationToken)
        {
            log.Add("backtest");
            Ran.Add(rule);
            return Task.FromResult(Answer);
        }
    }

    internal sealed class FakeEditor : ITextEditor
    {
        public Func<string, Result<string>> Edit { get; set; } = text => Result<string>.Success(text);

        public List<string> Opened { get; } = [];

        public Task<Result<string>> EditAsync(string text, CancellationToken cancellationToken)
        {
            Opened.Add(text);
            return Task.FromResult(Edit(text));
        }
    }

    // The document is "summary|rationale|files,comma|ruleJson|message"; anything else is RuleInvalid.
    internal sealed class FakeDocument : ICandidateEditDocument
    {
        public string Write(string ruleId, string language, CandidateEdit edit) =>
            string.Join('|', edit.Summary, edit.Rationale, string.Join(',', edit.Files), edit.Rule.GetRawText(), edit.Message);

        public Result<CandidateEdit> Read(string text)
        {
            var parts = text.Split('|');
            return parts.Length == 5
                ? Result<CandidateEdit>.Success(new CandidateEdit(parts[0], parts[1], parts[2].Split(','), JsonDocument.Parse(parts[3]).RootElement.Clone(), parts[4]))
                : Result<CandidateEdit>.Failure(new Error(ErrorCode.RuleInvalid, "the edited rule: line 1: not a mapping."));
        }
    }
}
