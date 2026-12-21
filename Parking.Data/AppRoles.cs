namespace Parking.Data;

/// <summary>Role names used everywhere: [Authorize(Roles = AppRoles.Manager)], never string literals.</summary>
public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string Manager = "Manager";
    public const string Agent = "Agent";
    public const string Driver = "Driver";
}
