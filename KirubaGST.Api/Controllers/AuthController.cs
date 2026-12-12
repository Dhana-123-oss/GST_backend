using KirubaGST.Api.Auth;
using KirubaGST.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace KirubaGST.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    TokenService tokens) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var user = await users.FindByNameAsync(request.UserName?.Trim() ?? "");
        if (user is null || !user.IsActive)
            return Unauthorized(new ApiError("Invalid user name or password."));

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password ?? "", lockoutOnFailure: true);
        if (result.IsLockedOut)
            return Unauthorized(new ApiError("Account is locked after repeated failures. Try again after 15 minutes."));
        if (!result.Succeeded)
            return Unauthorized(new ApiError("Invalid user name or password."));

        var (token, expires) = await tokens.CreateAsync(user);
        return Ok(new LoginResponse(token, expires, await UserDtos.ToDto(users, user)));
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await users.GetUserAsync(User);
        return user is null ? Unauthorized() : Ok(await UserDtos.ToDto(users, user));
    }

    [Authorize]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
            return BadRequest(new ApiError(string.Join(" ", result.Errors.Select(e => e.Description))));
        return NoContent();
    }
}
