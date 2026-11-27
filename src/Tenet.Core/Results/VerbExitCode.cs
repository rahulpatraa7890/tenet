namespace Tenet.Core.Results;

/// <summary>The exit codes of the general verbs (SPEC.md §4; public contract, R-VER-2). Hooks use their adapter's codes.</summary>
public static class VerbExitCode
{
    /// <summary>Success; no block-mode violations.</summary>
    public const int Success = 0;

    /// <summary>Block-mode violations found, a rule test failed, or the request could not be done.</summary>
    public const int NotDone = 1;

    /// <summary>A usage or config error.</summary>
    public const int UsageOrConfigError = 2;

    /// <summary>A Tenet internal failure.</summary>
    public const int InternalFailure = 3;
}
