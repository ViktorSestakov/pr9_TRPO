using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using pr9_TRPO.Contracts;
using pr9_TRPO.Models;

namespace pr9_TRPO.Services;

public enum LogoutResult { Success, InvalidToken, Forbidden }

public sealed class RefreshTokenService(
    Pr8Context db, JwtService jwt, RevokedTokenService revoked)
{
    public async Task<TokenPair> IssueAsync(User user, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var pair = await CreatePairAsync(user, ct);
        await tx.CommitAsync(ct);
        return pair;
    }

    public async Task<TokenPair?> RotateAsync(string? value, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var current = await FindValidAsync(value, ct);
        if (current?.User is null || !await TryConsumeAsync(current, ct))
            return null;

        var pair = await CreatePairAsync(current.User, ct);
        await tx.CommitAsync(ct);
        return pair;
    }

    public async Task<LogoutResult> LogoutAsync(
        string? value, int userId, int refreshId, string jti,
        DateTime jwtExpiresAtUtc, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var current = await FindValidAsync(value, ct);
        if (current?.User is null)
            return LogoutResult.InvalidToken;
        if (current.UserId != userId)
            return LogoutResult.Forbidden;

        // Два входа одного пользователя образуют разные сессии.
        if (current.Id != refreshId || jwtExpiresAtUtc <= DateTime.UtcNow ||
            !await TryConsumeAsync(current, ct))
            return LogoutResult.InvalidToken;

        await revoked.RevokeAsync(jti, jwtExpiresAtUtc, ct);
        await tx.CommitAsync(ct);
        return LogoutResult.Success;
    }

    private async Task<TokenPair> CreatePairAsync(User user, CancellationToken ct)
    {
        var value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var row = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Hash(value),
            ExpiresAt = DateTime.UtcNow.AddDays(7)
        };

        db.RefreshTokens.Add(row);
        await db.SaveChangesAsync(ct);
        return new TokenPair(jwt.GenerateJwtToken(user, row.Id), value);
    }

    private async Task<RefreshToken?> FindValidAsync(string? value, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var hash = Hash(value);
        return await db.RefreshTokens.AsNoTracking()
            .Include(t => t.User)
            .SingleOrDefaultAsync(t => t.TokenHash == hash && t.ExpiresAt > DateTime.UtcNow, ct);
    }

    private async Task<bool> TryConsumeAsync(RefreshToken current, CancellationToken ct)
    {
        // Даже если два запроса прочитали строку, удалить её сможет только один.
        // До CommitAsync и удаление, и следующая вставка остаются в одной транзакции.
        var count = await db.RefreshTokens
            .Where(t => t.Id == current.Id && t.UserId == current.UserId &&
                        t.TokenHash == current.TokenHash && t.ExpiresAt > DateTime.UtcNow)
            .ExecuteDeleteAsync(ct);
        return count == 1;
    }

    private static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
