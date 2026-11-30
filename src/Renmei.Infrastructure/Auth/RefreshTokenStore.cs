using Microsoft.EntityFrameworkCore;
using Renmei.Application.Features.Auth;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Infrastructure.Auth;

public sealed class RefreshTokenStore(ApplicationDbContext db) : IRefreshTokenStore
{
    public Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken ct)
        => db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

    public async Task AddAsync(RefreshToken token, CancellationToken ct)
    {
        db.RefreshTokens.Add(token);
        await db.SaveChangesAsync(ct);
    }

    public async Task<bool> TryRevokeAsync(Guid tokenId, DateTime nowUtc, CancellationToken ct)
    {
        if (!db.Database.IsRelational())
        {
            var token = await db.RefreshTokens
                .FirstOrDefaultAsync(t => t.Id == tokenId && t.RevokedAt == null, ct);
            if (token is null)
            {
                return false;
            }

            token.Revoke(nowUtc);
            await db.SaveChangesAsync(ct);
            return true;
        }

        var affected = await db.RefreshTokens
            .Where(t => t.Id == tokenId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, nowUtc), ct);

        return affected == 1;
    }

    public async Task<int> RevokeAllActiveAsync(Guid userId, DateTime nowUtc, CancellationToken ct)
    {
        if (!db.Database.IsRelational())
        {
            var activeTokens = await db.RefreshTokens
                .Where(t => t.UserId == userId && t.RevokedAt == null)
                .ToListAsync(ct);

            foreach (var token in activeTokens)
            {
                token.Revoke(nowUtc);
            }

            if (activeTokens.Count > 0)
            {
                await db.SaveChangesAsync(ct);
            }

            return activeTokens.Count;
        }

        return await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, nowUtc), ct);
    }
}