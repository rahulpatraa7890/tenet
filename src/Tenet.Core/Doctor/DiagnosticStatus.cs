namespace Tenet.Core.Doctor;

/// <summary>The outcome of one <c>tenet doctor</c> check (SPEC.md §7.14), from best to worst.</summary>
public enum DiagnosticStatus
{
    /// <summary>The part works.</summary>
    Ok,

    /// <summary>The part works, but something needs the developer's attention.</summary>
    Warn,

    /// <summary>The part is broken; <c>tenet doctor</c> exits 1.</summary>
    Fail,
}
