using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace KirubaGST.Infrastructure;

public static class DbInitializer
{
    public static readonly string[] Roles = ["Admin", "Auditor", "Staff"];

    /// <summary>Applies migrations, creates roles, and creates the first admin when no users exist.</summary>
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config)
    {
        var db = services.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }

        var password = config["Bootstrap:AdminPassword"];
        if (await db.Users.AnyAsync() || string.IsNullOrEmpty(password)) return;

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = new ApplicationUser
        {
            UserName = config["Bootstrap:AdminUserName"] ?? "admin",
            FullName = "System Administrator"
        };
        var result = await userManager.CreateAsync(admin, password);
        if (!result.Succeeded)
            throw new InvalidOperationException("Bootstrap admin creation failed: " +
                string.Join("; ", result.Errors.Select(e => e.Description)));
        await userManager.AddToRoleAsync(admin, "Admin");
    }
}
