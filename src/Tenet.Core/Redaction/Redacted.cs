namespace Tenet.Core.Redaction;

/// <summary>
/// A value that has passed through the redactor (R-SEC-1). The constructor is internal to Tenet.Core, so only the
/// redactor can create one; store interfaces accept only <see cref="Redacted{T}"/>, so skipping redaction does not compile.
/// </summary>
public sealed class Redacted<T>
{
    internal Redacted(T value) => Value = value;

    /// <summary>The redacted value.</summary>
    public T Value { get; }
}
