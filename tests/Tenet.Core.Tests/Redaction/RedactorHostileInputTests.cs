using System.Text;
using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Redaction;

// Redaction runs inside hooks with a 2 s budget (R-PERF-1), on text an attacker can shape. Every built-in pattern must
// stay linear: a seed that makes one pattern start a long scan at many positions is repeated to over 400 KB, and the
// whole redaction must fit the budget and grow no faster than the input (4 times the text, at most 8 times the time).
// Time is the CPU time the process spends redacting, not elapsed time: on a busy machine (parallel test runs, builds)
// elapsed time also counts every wait for a free core, while a super-linear pattern costs CPU time however busy the
// machine is. The class runs alone in its collection, so no other test of this assembly adds CPU time.
// A busy machine still makes each CPU second do less work, and by how much changes from moment to moment, so the small
// and large texts are measured in turns, over the same volume of text (four small texts against one large), so both
// readings see the same machine and the scheduler tick some systems count CPU time in weighs the same on both sides.
// Reading the process's CPU time is not a clock read.
[Collection(CpuTimingCollection.Name)]
public sealed class RedactorHostileInputTests
{
    private const int SmallLength = 100 * 1024;
    private const int LargeLength = 400 * 1024;
    private const int SmallPerLarge = LargeLength / SmallLength;
    private const int Runs = 3;
    private const int MaxGrowth = 8;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);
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

        var smallTime = TimeSpan.Zero;
        var largeTime = TimeSpan.Zero;
        for (var run = 0; run < Runs; run++)
        {
            smallTime += CpuTime(small, SmallPerLarge) / SmallPerLarge;
            largeTime += CpuTime(large, 1);
        }

        smallTime /= Runs;
        largeTime /= Runs;
        Assert.True(largeTime < Budget, $"{large.Length} chars took {(long)largeTime.TotalMilliseconds} ms of CPU time");
        Assert.True(
            largeTime < (smallTime * MaxGrowth) + Slack,
            $"{small.Length} chars took {(long)smallTime.TotalMilliseconds} ms, {large.Length} chars took {(long)largeTime.TotalMilliseconds} ms of CPU time");
    }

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
