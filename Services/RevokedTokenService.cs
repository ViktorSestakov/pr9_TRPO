using Microsoft.EntityFrameworkCore;
using pr9_TRPO.Models;

namespace pr9_TRPO.Services;

public sealed class RevokedTokenService(Pr8Context db)
{
    public async Task<bool> IsRevokedAsync(string jti, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await db.RevokedTokens.Where(t => t.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        return await db.RevokedTokens.AnyAsync(t => t.Jti == jti, ct);
    }

    // DbContext и транзакция общие с RefreshTokenService в пределах запроса.
    public async System.Threading.Tasks.Task RevokeAsync(
        string jti, DateTime expiresAtUtc, CancellationToken ct)
    {
        db.RevokedTokens.Add(new RevokedToken { Jti = jti, ExpiresAt = expiresAtUtc });
        await db.SaveChangesAsync(ct);
    }
}
