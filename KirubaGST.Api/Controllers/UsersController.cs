using KirubaGST.Infrastructure;
using KirubaGST.Infrastructure.Services;
using KirubaGST.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/users")]
public class UsersController(
    UserManager<ApplicationUser> users,
    AppDbContext db,
    AuditService audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var all = await users.Users.OrderBy(u => u.UserName).ToListAsync();
        var result = new List<UserDto>();
        foreach (var u in all) result.Add(await UserDtos.ToDto(users, u));
        return Ok(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateUserRequest request)
    {
        if (!IsKnownRole(request.Role)) return BadRequest(new ApiError("Role must be Admin, Auditor or Staff."));
        if (string.IsNullOrWhiteSpace(request.UserName)) return BadRequest(new ApiError("User name is required."));

        var user = new ApplicationUser
        {
            UserName = request.UserName.Trim(),
            FullName = request.FullName?.Trim() ?? ""
        };
        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded) return BadRequest(new ApiError(Describe(result)));

        await users.AddToRoleAsync(user, request.Role);
        audit.Add(User, "CreateUser", "User", user.Id, new { user.UserName, request.Role });
        await db.SaveChangesAsync();
        return Ok(await UserDtos.ToDto(users, user));
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, UpdateUserRequest request)
    {
        if (!IsKnownRole(request.Role)) return BadRequest(new ApiError("Role must be Admin, Auditor or Staff."));
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();
        if (user.Id == User.UserId() && !request.IsActive)
            return BadRequest(new ApiError("You cannot deactivate your own account."));

        user.FullName = request.FullName?.Trim() ?? "";
        user.IsActive = request.IsActive;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded) return BadRequest(new ApiError(Describe(result)));

        var currentRoles = await users.GetRolesAsync(user);
        if (!currentRoles.SequenceEqual(new[] { request.Role }))
        {
            await users.RemoveFromRolesAsync(user, currentRoles);
            await users.AddToRoleAsync(user, request.Role);
        }

        audit.Add(User, "UpdateUser", "User", user.Id, new { user.IsActive, request.Role });
        await db.SaveChangesAsync();
        return Ok(await UserDtos.ToDto(users, user));
    }

    [HttpPost("{id}/reset-password")]
    public async Task<IActionResult> ResetPassword(string id, ResetPasswordRequest request)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, request.NewPassword);
        if (!result.Succeeded) return BadRequest(new ApiError(Describe(result)));

        audit.Add(User, "ResetPassword", "User", user.Id);
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>All registrations, for the assignment picker. Admin sees only assigned ones on the main list.</summary>
    [HttpGet("registration-options")]
    public async Task<IActionResult> RegistrationOptions()
    {
        var rows = await db.GstRegistrations.AsNoTracking()
            .Join(db.Clients, r => r.ClientId, c => c.Id, (r, c) => new { r.Id, r.Gstin, r.LegalName, c.BusinessName })
            .OrderBy(x => x.BusinessName).ThenBy(x => x.Gstin)
            .ToListAsync();
        return Ok(rows.Select(x => new { id = x.Id, gstin = x.Gstin, legalName = x.LegalName, clientName = x.BusinessName }));
    }

    [HttpGet("{id}/assignments")]
    public async Task<IActionResult> GetAssignments(string id)
    {
        var ids = await db.StaffAssignments.Where(a => a.UserId == id)
            .Select(a => a.GstRegistrationId).ToListAsync();
        return Ok(ids);
    }

    [HttpPut("{id}/assignments")]
    public async Task<IActionResult> SetAssignments(string id, AssignmentsRequest request)
    {
        var user = await users.FindByIdAsync(id);
        if (user is null) return NotFound();

        var wanted = request.RegistrationIds.Distinct().ToList();
        var validCount = await db.GstRegistrations.CountAsync(r => wanted.Contains(r.Id));
        if (validCount != wanted.Count) return BadRequest(new ApiError("One or more registrations do not exist."));

        var existing = await db.StaffAssignments.Where(a => a.UserId == id).ToListAsync();
        db.StaffAssignments.RemoveRange(existing);
        db.StaffAssignments.AddRange(wanted.Select(rid => new StaffAssignment { UserId = id, GstRegistrationId = rid }));

        audit.Add(User, "SetAssignments", "User", id, new { count = wanted.Count });
        await db.SaveChangesAsync();
        return Ok(wanted);
    }

    private static bool IsKnownRole(string role) => DbInitializer.Roles.Contains(role);

    private static string Describe(IdentityResult result) =>
        string.Join(" ", result.Errors.Select(e => e.Description));
}
