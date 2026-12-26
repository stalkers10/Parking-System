using Parking.Services.Exceptions;

namespace Parking.Tests;

public sealed class BusinessRuleExceptionTests
{
    [Fact]
    public void Constructor_MessageAndCause_KeepsBoth()
    {
        var cause = new TimeoutException();

        var exception = new BusinessRuleException("This space is already reserved.", cause);

        Assert.Equal("This space is already reserved.", exception.Message);
        Assert.Same(cause, exception.InnerException);
    }

    [Fact]
    public void Type_ExistingPageHandlers_CatchItAsInvalidOperation() =>
        Assert.IsAssignableFrom<InvalidOperationException>(new BusinessRuleException("A reservation cannot start in the past."));
}
