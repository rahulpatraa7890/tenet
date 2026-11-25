namespace Tenet.Core.Results;

/// <summary>The outcome of an operation that can fail in normal use and returns a value on success (R-PAT-9).</summary>
public sealed class Result<T>
{
    private readonly T? value;
    private readonly Error? error;

    private Result(T? value, Error? error)
    {
        this.value = value;
        this.error = error;
    }

    /// <summary>True when the operation succeeded.</summary>
    public bool IsSuccess => error is null;

    /// <summary>The value. Reading it on a failure is a bug and throws.</summary>
    public T Value => IsSuccess ? value! : throw new InvalidOperationException($"A failed result has no value ({error!.Code}).");

    /// <summary>The failure. Reading it on a success is a bug and throws.</summary>
    public Error Error => error ?? throw new InvalidOperationException("A successful result has no error.");

    /// <summary>A successful outcome with its value.</summary>
    public static Result<T> Success(T value) => new(value, null);

    /// <summary>A failed outcome with its error.</summary>
    public static Result<T> Failure(Error error) => new(default, error ?? throw new ArgumentNullException(nameof(error)));
}
