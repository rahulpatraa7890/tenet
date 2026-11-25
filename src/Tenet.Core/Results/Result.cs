namespace Tenet.Core.Results;

/// <summary>The outcome of an operation that can fail in normal use and returns no value (R-PAT-9).</summary>
public sealed class Result
{
    private static readonly Result SuccessInstance = new(null);
    private readonly Error? error;

    private Result(Error? error) => this.error = error;

    /// <summary>True when the operation succeeded.</summary>
    public bool IsSuccess => error is null;

    /// <summary>The failure. Reading it on a success is a bug and throws.</summary>
    public Error Error => error ?? throw new InvalidOperationException("A successful result has no error.");

    /// <summary>A successful outcome.</summary>
    public static Result Success() => SuccessInstance;

    /// <summary>A failed outcome with its error.</summary>
    public static Result Failure(Error error) => new(error ?? throw new ArgumentNullException(nameof(error)));
}
