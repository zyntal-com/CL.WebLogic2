using CL.Data.Errors;
using CL.WebLogic.Data.Services;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Data.Tests;

/// <summary>How a failed CL.Data result becomes an exception in the stores.</summary>
public sealed class WebDataExceptionTests
{
    [Theory]
    [InlineData(DataErrors.UnavailableCode, 503)]
    [InlineData(DataErrors.PoolExhaustedCode, 503)]
    [InlineData(DataErrors.DeadlockCode, 503)]
    [InlineData(DataErrors.TransactionAbortedCode, 503)]
    [InlineData(DataErrors.DuplicateKeyCode, 409)]
    [InlineData(DataErrors.ValueOutOfRangeCode, 400)]
    [InlineData("data.something_else", null)]
    public void A_failure_carries_its_error_and_status(string code, int? status)
    {
        var error = Error.Internal(code, "went wrong");
        var ex = Assert.Throws<WebDataException>(() => WebDataDatabase.Value(Result<int>.Failure(error)));

        Assert.Same(error, ex.Error);
        Assert.Equal(code, ex.Code);
        Assert.Equal(status, ex.StatusCode);
        Assert.IsAssignableFrom<InvalidOperationException>(ex);
    }

    [Fact]
    public void A_cancelled_operation_is_an_OperationCanceledException()
    {
        var error = Error.Internal(DataErrors.CancelledCode, "cancelled");

        Assert.Throws<OperationCanceledException>(() => WebDataDatabase.Value(Result.Failure(error)));
    }
}
