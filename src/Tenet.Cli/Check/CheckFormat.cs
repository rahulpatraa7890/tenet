namespace Tenet.Cli.Check;

/// <summary>The output formats of <c>tenet check</c> (SPEC.md §2; DECISIONS W4-d T4.5 (4), (5), W4-f T4.5-3).</summary>
internal enum CheckFormat
{
    /// <summary>The failure message for people on stdout, everything else on stderr.</summary>
    Text,

    /// <summary>The stable, source-generated JSON report, version 1.</summary>
    Json,

    /// <summary>GitHub Actions workflow commands, so violations show as annotations on the pull request.</summary>
    Github,
}
