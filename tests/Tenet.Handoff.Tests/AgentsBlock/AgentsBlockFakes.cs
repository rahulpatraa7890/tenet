using System.Text.Json;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Handoff.Tests.AgentsBlock;

/// <summary>Rule files held in memory; <see cref="Failure"/> makes the whole folder fail.</summary>
internal sealed class FakeRuleFileStore : IRuleFileStore
{
    public List<RuleFile> Rules { get; } = [];

    public List<RuleFileFailure> FileFailures { get; } = [];

    public Error? Failure { get; set; }

    public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(
        Failure is { } failure
            ? Result<RuleFileSet>.Failure(failure)
            : Result<RuleFileSet>.Success(new RuleFileSet(Rules.ToList(), FileFailures.ToList())));

    public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("the AGENTS.md block reads only rule files");

    public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("the AGENTS.md block reads only rule files");

    public Task<Result> SaveTestsAsync(
        string ruleId,
        IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> valid,
        IReadOnlyList<Tenet.Core.Redaction.Redacted<string>> invalid,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("the AGENTS.md block only reads");

    public static RuleFile Rule(string id, RuleMode mode, string summary = "Do it right.") => new(
        id,
        summary,
        "Because.",
        mode,
        [new WordsOrigin("you")],
        new RuleBacktest(0, 0),
        "you",
        new DateOnly(2026, 12, 11),
        new RuleCheck(id, "typescript", ["src/**/*.ts"], JsonDocument.Parse("{\"pattern\":\"db.$M()\"}").RootElement.Clone()),
        null,
        "Fix it.");
}

/// <summary>Files held in memory by full path; records every read limit and counts writes.</summary>
internal sealed class FakeGuardedFiles : IGuardedFiles
{
    public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal);

    public List<int> ReadLimits { get; } = [];

    public int Writes { get; private set; }

    public int Reads => ReadLimits.Count;

    public Error? ReadFailure { get; set; }

    public Error? WriteFailure { get; set; }

    public Result<string?> ReadText(string baseFolder, string path, int maxBytes)
    {
        ReadLimits.Add(maxBytes);
        return ReadFailure is { } failure
            ? Result<string?>.Failure(failure)
            : Result<string?>.Success(Texts.TryGetValue(path, out var text) ? text : null);
    }

    public Result CreateText(string baseFolder, string path, string text) =>
        throw new InvalidOperationException("the AGENTS.md block writer never creates a new file this way");

    public Result WriteText(string baseFolder, string path, string text, bool executable)
    {
        Assert.False(executable);
        if (WriteFailure is { } failure)
        {
            return Result.Failure(failure);
        }

        Writes++;
        Texts[path] = text;
        return Result.Success();
    }
}
