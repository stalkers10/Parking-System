using Microsoft.AspNetCore.Identity;

namespace Parking.Data.Entities;

public class ApplicationUser : IdentityUser
{
    [PersonalData]
    public string FullName { get; set; } = string.Empty;
}