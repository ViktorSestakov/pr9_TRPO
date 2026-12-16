using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using pr9_TRPO.Contracts;
using pr9_TRPO.Models;
using pr9_TRPO.Services;

namespace pr9_TRPO.Controllers;

[ApiController]
[Route("api/v1/auth")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AuthController(
    Pr8Context db, IPasswordHasher<User> hasher, RefreshTokenService tokens) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<IActionResult> Register(AuthRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Login) ||
            string.IsNullOrWhiteSpace(request.Password))
            return BadRequest("Укажите логин и пароль");
        if (request.Login.Length > 100)
            return BadRequest("Логин не должен превышать 100 символов");

        if (await db.Users.AnyAsync(u => u.Login == request.Login, ct))
            return Conflict("Логин уже существует");

        var user = new User { Login = request.Login, Role = "User" };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return Ok("Пользователь зарегистрирован");
    }

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<TokenPair>> Login(AuthRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrEmpty(request.Password))
            return Unauthorized("Неверная пара логин/пароль");

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Login == request.Login, ct);
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password)
            == PasswordVerificationResult.Failed)
            return Unauthorized("Неверная пара логин/пароль");

        return Ok(await tokens.IssueAsync(user, ct));
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<ActionResult<TokenPair>> Refresh(RefreshRequest request, CancellationToken ct)
    {
        var pair = await tokens.RotateAsync(request.RefreshToken, ct);
        return pair is null ? Unauthorized() : Ok(pair);
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        // Используем только утверждения из уже проверенного JWT.
        var jti = User.FindFirstValue(JwtRegisteredClaimNames.Jti);
        if (string.IsNullOrWhiteSpace(jti) ||
            !int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out int userId) ||
            !int.TryParse(User.FindFirstValue(JwtService.RefreshIdClaim), out int refreshId) ||
            !long.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Exp), out long exp))
            return Unauthorized();

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;
        var result = await tokens.LogoutAsync(
            request.RefreshToken, userId, refreshId, jti, expiresAt, ct);
        return result switch
        {
            LogoutResult.Success => NoContent(),
            LogoutResult.Forbidden => Forbid(),
            _ => Unauthorized()
        };
    }
}
