using System.Security.Claims;
using KirubaGST.Domain;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Infrastructure.Services;

/// <summary>Admin and Auditors see every registration. Staff see only assigned registrations.</summary>
public class AccessService(AppDbContext db)
{
    public IQueryable<Guid> AccessibleRegistrationIds(ClaimsPrincipal user)
    {
        if (user.IsInRole("Admin") || user.IsInRole("Auditor"))
            return db.GstRegistrations.Select(r => r.Id);

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        return db.StaffAssignments.Where(a => a.UserId == userId).Select(a => a.GstRegistrationId);
    }

    public async Task<bool> CanAccessAsync(ClaimsPrincipal user, Guid registrationId) =>
        await AccessibleRegistrationIds(user).AnyAsync(id => id == registrationId);
}
