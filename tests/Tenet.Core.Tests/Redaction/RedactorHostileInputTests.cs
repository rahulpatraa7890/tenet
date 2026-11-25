using System.Diagnostics;
using System.Text;
using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Redaction;

// Redaction runs inside hooks with a 2 s budget (R-PERF-1), on text an attacker can shape. Every built-in pattern must
// stay linear: a seed that makes one pattern start a long scan at many positions is repeated to over 200 KB, and the
// whole redaction must finish far inside the budget. A Stopwatch measures elapsed time only; it is not a clock read.
public sealed class RedactorHostileInputTests
{
    private const int MinimumLength = 200 * 1024;
    private const int Runs = 3;
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(500);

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
    ];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void FR15_HostileInput_IsRedactedInLinearTime(string seed)
    {
        var text = Repeat(seed);
        redactor.Redact(seed);

        // The fastest of a few runs: a pause from the machine (GC, a busy CI runner) slows one run, while a
        // super-linear pattern slows every run.
        var fastest = TimeSpan.MaxValue;
        for (var run = 0; run < Runs && fastest >= Limit; run++)
        {
            var watch = Stopwatch.StartNew();
            redactor.Redact(text);
            watch.Stop();
            fastest = watch.Elapsed < fastest ? watch.Elapsed : fastest;
        }

        Assert.True(fastest < Limit, $"{text.Length} chars took {(long)fastest.TotalMilliseconds} ms");
    }

    private static string Repeat(string seed)
    {
        var builder = new StringBuilder(MinimumLength + seed.Length);
        while (builder.Length < MinimumLength)
        {
            builder.Append(seed);
        }

        return builder.ToString();
    }
}
