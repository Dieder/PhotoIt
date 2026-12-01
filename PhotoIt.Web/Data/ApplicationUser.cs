using Microsoft.AspNetCore.Identity;
namespace PhotoIt.Web.Data;
// Add profile data for application users by adding properties to the ApplicationUser class
public class ApplicationUser : IdentityUser
{
    public DateTime RegisteredUtc { get; set; } = DateTime.UtcNow;
    public string? DisplayName { get; set; }
}
