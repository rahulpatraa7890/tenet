#if RELEASE
using System.Text;
using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Redaction;

// SPEC.md §8, PLAN.md T1.19 (owner decision 2026-11-27): redacting 400 KB of each hostile input fits the 2 s hook budget
// of §3.3. The linear-time test (RedactorHostileInputTests) compares two sizes and holds in any build; this one states
// an absolute bound, which only means something for the code a hook runs, so it is compiled in a Release build only
// and runs with `dotnet test -c Release --filter FullyQualifiedName~RedactorHookBudgetTests`. It reads the process's
// CPU time, alone in its collection, and keeps the lowest of three readings, the one least disturbed by load.
[Collection(CpuTimingCollection.Name)]
public sealed class RedactorHookBudgetTests
{
    private const int Length = 400 * 1024;
    private const int Runs = 3;
    private static readonly TimeSpan HookBudget = TimeSpan.FromSeconds(2);

    private readonly IRedactor redactor = Redactor.Create([]).Value;

    public static TheoryData<string> Seeds => RedactorHostileInputTests.Seeds;

    [Theory]
    [MemberData(nameof(Seeds))]
    public void FR15_RedactingHostileInputOf400KB_FitsTheHookBudget(string seed)
    {
        var text = Repeat(seed, Length);
        redactor.Redact(seed);

        var best = TimeSpan.MaxValue;
        for (var run = 0; run < Runs; run++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var before = Environment.CpuUsage.TotalTime;
            redactor.Redact(text);
            var spent = Environment.CpuUsage.TotalTime - before;
            best = spent < best ? spent : best;
        }

        Assert.True(best < HookBudget, $"{text.Length} chars took {(long)best.TotalMilliseconds} ms of CPU time");
    }

    private static string Repeat(string seed, int minimumLength)
    {
        var builder = new StringBuilder(minimumLength + seed.Length);
        while (builder.Length < minimumLength)
        {
            builder.Append(seed);
        }

        return builder.ToString();
    }
}
#endif
