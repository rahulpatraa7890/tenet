using System.Text;
using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Redaction;

// Redaction runs inside hooks on text an attacker can shape, so every built-in pattern must stay linear (R-PERF-1): a
// seed that makes one pattern start a long scan at many positions is repeated to 400 KB, and redacting it may cost at most
// 22 times the CPU time of the same seed at 50 KB, plus 50 ms for timer granularity (SPEC.md §8). Eight times the text costs eight times the
// CPU time when redaction is linear and 64 times when it is quadratic; the test fails above 22, the midpoint between
// the two on a log scale, so each side has a margin of almost three.
// Only this ratio is asserted, never an absolute time: a busy machine makes each CPU second do less work (cores shared
// with other processes, lower clock), so the same redaction costs over twice the CPU time under a full test run, while
// the ratio stays nearly the same at any load. To keep both readings on the same machine state, the small and
// large texts are measured in turns, over the same volume of text (eight small texts against one large), and each side
// keeps its lowest of three readings, the one least disturbed by load. The class runs alone in its collection, so no
// other test of this assembly adds CPU time. Reading the process's CPU time is not a clock read.
[Collection(CpuTimingCollection.Name)]
public sealed class RedactorHostileInputTests
{
    private const int SmallLength = 50 * 1024;
    private const int LargeLength = 400 * 1024;
    private const int SmallPerLarge = LargeLength / SmallLength;
    private const int Runs = 3;
    private const int MaxGrowth = 22;
    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(50);

    private readonly IRedactor redactor = Redactor.Create([]).Value;

    public static TheoryData<string> Seeds =>
    [
        "password=", "password=\"", "token = '", "my_secret_token := ", "api_key = a.", "secret = f(", "token=token",
        ";password=", ";Pwd='", "Password=", "pwd=x", "sk-", "sk-ant-a", "sk-proj-", "AKIA", "AIza", "ghp_",
        "github_pat_", "xoxb-", "xapp-1-", "hooks.slack.com/services/T1/B1/", "sk_live_", "whsec_", "-----BEGIN ",
        "-----BEGIN PRIVATE KEY-----", "-----BEGIN RSA ", "-----END PRIVATE KEY-----", "Bearer ", "bearer",
        "Authorization: ", "Authorization: Basic ", "x-api-key: ", "eyJ", "eyJ-", "eyJaaaaaaaaaaaa.", "a://b:",
        "a://", "a.", "a://:x/", "u:p@", "[REDACTED:x]", "[REDACTED:", "A=", "\n+A=", "\nexport ", "\nA=[REDACTED:x]",
        " ", "\t", "a", "A", "0", "-", "_", "=", "@", ":", "/", "'", "\"",
        "password: ", "token: '", "\"token\": \"", "\npassword: a ", "\n- secret: ", "\n  token: a b ", "secret:",
        "\nAPI_KEY=", "\nAPI_KEY = f(", "\nAPI_KEY=[REDACTED:x]", "\nDB_PASS=\"", "A_B_C_", "KEY_", "\nKEY_KEY_KEY",
        "a ", "a b", "\n+ ", "\n- ",
        "password=a b ", ";password=a b ", ";Password=a=b ", "Password=a ", "token=\"a", "token = \"a b",
        ";Pwd='a", "--password=", "--token=a ", "&token=", "?password=a&", "db_pass=", "auth = \"", "_pass_auth_",
    ];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void FR15_HostileInput_IsRedactedInLinearTime(string seed)
    {
        var small = Repeat(seed, SmallLength);
        var large = Repeat(seed, LargeLength);
        redactor.Redact(seed);

        var smallTime = TimeSpan.MaxValue;
        var largeTime = TimeSpan.MaxValue;
        for (var run = 0; run < Runs; run++)
        {
            smallTime = Min(smallTime, CpuTime(small, SmallPerLarge) / SmallPerLarge);
            largeTime = Min(largeTime, CpuTime(large, 1));
        }

        Assert.True(
            largeTime < (smallTime * MaxGrowth) + Slack,
            $"{small.Length} chars took {(long)smallTime.TotalMilliseconds} ms, {large.Length} chars took {(long)largeTime.TotalMilliseconds} ms of CPU time");
    }

    private static TimeSpan Min(TimeSpan first, TimeSpan second) => first < second ? first : second;

    // A full collection first, outside the reading, so garbage left by earlier work is not charged to this text.
    private TimeSpan CpuTime(string text, int times)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var before = Environment.CpuUsage.TotalTime;
        for (var time = 0; time < times; time++)
        {
            redactor.Redact(text);
        }

        return Environment.CpuUsage.TotalTime - before;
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
