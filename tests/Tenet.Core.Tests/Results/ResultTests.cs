using Tenet.Core.Results;

namespace Tenet.Core.Tests.Results;

public sealed class ResultTests
{
    private static readonly Error SampleError = new(ErrorCode.FileNotFound, "transcript.jsonl is missing");

    [Fact]
    public void Success_CarriesTheValue()
    {
        var result = Result<int>.Success(42);

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void Failure_CarriesTheError()
    {
        var result = Result<int>.Failure(SampleError);

        Assert.False(result.IsSuccess);
        Assert.Equal(SampleError, result.Error);
    }

    // Reading the wrong side is a bug in the caller, so it throws (R-PAT-9: exceptions are only for bugs).
    [Fact]
    public void Value_OfAFailure_Throws()
    {
        var result = Result<int>.Failure(SampleError);

        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void Error_OfASuccess_Throws()
    {
        var result = Result<int>.Success(42);

        Assert.Throws<InvalidOperationException>(() => result.Error);
    }

    [Fact]
    public void NonGeneric_Success_HasNoError()
    {
        var result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.Throws<InvalidOperationException>(() => result.Error);
    }

    [Fact]
    public void NonGeneric_Failure_CarriesTheError()
    {
        var result = Result.Failure(SampleError);

        Assert.False(result.IsSuccess);
        Assert.Equal(SampleError, result.Error);
    }

    [Fact]
    public void Failure_WithoutAnError_IsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => Result<int>.Failure(null!));
        Assert.Throws<ArgumentNullException>(() => Result.Failure(null!));
    }
}
