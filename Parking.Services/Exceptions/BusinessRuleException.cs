namespace Parking.Services.Exceptions;

/// <summary>
/// Thrown by a service when a request breaks a business rule (BR-xx).
/// The message is shown to the user, so it must be clear and contain no technical details.
/// </summary>
/// <remarks>
/// Derives from <see cref="InvalidOperationException"/> so pages that already show those messages also show this one.
/// </remarks>
public sealed class BusinessRuleException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);
