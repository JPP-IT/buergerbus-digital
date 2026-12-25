using BuergerbusAPI.Data; using BuergerbusAPI.Models; using Microsoft.EntityFrameworkCore; using Microsoft.EntityFrameworkCore.Storage; using System.Security.Cryptography; using System.Text;
namespace BuergerbusAPI.Services;
public sealed class RefreshSessionService(AppDbContext db)
{
 private const string CookieName="__Secure-buergerbus_refresh"; private static readonly TimeSpan Lifetime=TimeSpan.FromDays(14);
    private static readonly TimeSpan ReplacementOverlap = TimeSpan.FromMinutes(1);
    // However often it is renewed. Otherwise a copied cookie would work forever.
    private static readonly TimeSpan LongestLogin = TimeSpan.FromDays(30);

    // Only after the password was checked. Everything else goes on with a login, see ContinueAsync.
    public Task<(RefreshSession Session, string Token)> CreateAsync(Benutzer user, CancellationToken ct = default)
        => CreateAsync(user, null, DateTime.UtcNow.Add(LongestLogin), ct);

    /// <summary>
    /// Revokes all sessions of the user and goes on with the given login. It keeps its id, so it also ends when it would
    /// have ended before. Returns null if there is no such login of the user or if it was already over, for example
    /// after a logout at the same moment.
    /// </summary>
    public async Task<(RefreshSession Session, string Token)?> ContinueAsync(Benutzer user, Guid familyId, string reason, CancellationToken ct = default)
    {
        await using var transaction = await LockAccountAsync(user.Id, ct);
        var continued = await ContinueLockedAsync(user, familyId, reason, ct);
        await transaction.CommitAsync(ct);
        return continued;
    }

    /// <summary>The same for a caller that has already locked the account and stores more in its transaction.</summary>
    public async Task<(RefreshSession Session, string Token)?> ContinueLockedAsync(Benutzer user, Guid familyId, string reason, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var isOpen = await db.RefreshSessions.AnyAsync(x => x.UserId == user.Id && x.FamilyId == familyId && x.RevokedAtUtc == null && x.ExpiresAtUtc > now, ct);
        await RevokeAllAsync(user.Id, reason, ct);

        return isOpen && await FindEndOfLoginAsync(user.Id, familyId, ct) is { } endOfLogin && endOfLogin > now
            ? await CreateAsync(user, familyId, endOfLogin, ct)
            : null;
    }

    // The first session stays stored long enough, see RetentionCleanupService.
    private async Task<DateTime?> FindEndOfLoginAsync(int userId, Guid familyId, CancellationToken ct)
    {
        var start = await db.RefreshSessions.Where(x => x.UserId == userId && x.FamilyId == familyId).MinAsync(x => (DateTime?)x.CreatedAtUtc, ct);
        return start?.Add(LongestLogin);
    }

    // Starts a login, or continues the one with the given id.
    private async Task<(RefreshSession Session, string Token)> CreateAsync(Benutzer user, Guid? familyId, DateTime endOfLogin, CancellationToken ct)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var session = new RefreshSession
        {
            Id = id,
            FamilyId = familyId ?? id,
            UserId = user.Id,
            TokenHash = Hash(token),
            CreatedAtUtc = now,
            ExpiresAtUtc = now.Add(Lifetime) < endOfLogin ? now.Add(Lifetime) : endOfLogin,
            AuthVersion = user.AuthVersion
        };
        db.RefreshSessions.Add(session);
        await db.SaveChangesAsync(ct);
        return (session, token);
    }

    public async Task<(Benutzer User, RefreshSession Old, string Token, RefreshSession New)?> RotateAsync(string? token, CancellationToken ct = default)
    {
        await using var transaction = await LockAccountOfAsync(token, ct);
        if (transaction is null) return null;

        var rotated = await RotateLockedAsync(token!, ct);
        // Also without a new session: a copied cookie has just ended all the others.
        await transaction.CommitAsync(ct);
        return rotated;
    }

    private async Task<IDbContextTransaction?> LockAccountOfAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token)) return null;

        var userId = await db.RefreshSessions.Where(x => x.TokenHash == Hash(token)).Select(x => (int?)x.UserId).FirstOrDefaultAsync(ct);
        return userId is null ? null : await LockAccountAsync(userId.Value, ct);
    }

    // Renewing, continuing and logging out wait for each other here. Otherwise a renewal that has already read the
    // session would continue it after the logout.
    private async Task<IDbContextTransaction> LockAccountAsync(int userId, CancellationToken ct)
    {
        var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT Id FROM Benutzer WHERE Id = {userId} FOR UPDATE", ct);
        return transaction;
    }

    private async Task<(Benutzer User, RefreshSession Old, string Token, RefreshSession New)?> RotateLockedAsync(string token, CancellationToken ct)
    {
        var old = await db.RefreshSessions.Include(x => x.Benutzer).FirstOrDefaultAsync(x => x.TokenHash == Hash(token), ct);
        if (old is null) return null;

        if (old.RevokedAtUtc.HasValue)
        {
            // A device still sends its old cookie after a logout elsewhere or a new password. That is no copy.
            // The stored reason does not tell: a logout at the same moment may overwrite it.
            if (old.ReplacedBySessionId is null) return null;

            if (old.RevokedAtUtc <= DateTime.UtcNow - ReplacementOverlap)
            {
                await RevokeAllAsync(old.UserId, "reuse_detected", ct);
                return null;
            }

            // A browser sends the previous cookie once more when an answer got lost or a second tab loads
            // at the same moment. That works until the session that replaced it ends.
            if (await FindReplacementAsync(old, ct) is null) return null;
        }

        var endOfLogin = await FindEndOfLoginAsync(old.UserId, old.FamilyId, ct) ?? DateTime.MinValue;
        var user = old.Benutzer;
        if (user is null || old.ExpiresAtUtc <= DateTime.UtcNow || endOfLogin <= DateTime.UtcNow || !user.Aktiv || old.AuthVersion != user.AuthVersion)
        {
            // A session that already ended needs no revoking; the daily cleanup may delete it at the same moment.
            if (!old.RevokedAtUtc.HasValue && old.ExpiresAtUtc > DateTime.UtcNow)
            {
                old.RevokedAtUtc = DateTime.UtcNow;
                old.RevokedReason = "invalid";
                await db.SaveChangesAsync(ct);
            }
            return null;
        }

        var created = await CreateAsync(user, old.FamilyId, endOfLogin, ct);
        // Keeps the time of the first replacement, so using the old cookie again does not extend the overlap.
        old.RevokedAtUtc ??= DateTime.UtcNow;
        old.LastUsedAtUtc = DateTime.UtcNow;
        old.ReplacedBySessionId = created.Session.Id;
        old.RevokedReason = "rotated";
        await db.SaveChangesAsync(ct);
        return (user, old, created.Token, created.Session);
    }

    private Task<RefreshSession?> FindReplacementAsync(RefreshSession old, CancellationToken ct)
        => db.RefreshSessions.FirstOrDefaultAsync(x => x.Id == old.ReplacedBySessionId && x.RevokedAtUtc == null, ct);

    /// <summary>Beendet die Anmeldung, zu der das Cookie gehört, samt ihren Zugriffstoken.</summary>
    public async Task<RefreshSession?> RevokeAsync(string? token, string reason, CancellationToken ct = default)
    {
        await using var transaction = await LockAccountOfAsync(token, ct);
        if (transaction is null) return null;

        var now = DateTime.UtcNow;
        var session = await db.RefreshSessions.AsNoTracking().FirstOrDefaultAsync(x => x.TokenHash == Hash(token!), ct);
        if (session is null) return null;

        // The browser may hold a former cookie, or two tabs may have renewed at the same moment.
        var ended = await db.RefreshSessions
            .Where(x => x.FamilyId == session.FamilyId && x.RevokedAtUtc == null && x.ExpiresAtUtc > now)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedAtUtc, now).SetProperty(x => x.RevokedReason, reason), ct);
        await transaction.CommitAsync(ct);
        return ended > 0 ? session : null;
    }

    // A session that already ended cannot be renewed, so it needs no revoking. Leaving it alone also
    // keeps clear of the daily cleanup, which may delete it at the same moment.
 public async Task RevokeAllAsync(int userId,string reason,CancellationToken ct=default){var now=DateTime.UtcNow;var active=await db.RefreshSessions.Where(x=>x.UserId==userId&&!x.RevokedAtUtc.HasValue&&x.ExpiresAtUtc>now).ToListAsync(ct);foreach(var x in active){x.RevokedAtUtc=DateTime.UtcNow;x.RevokedReason=reason;}await db.SaveChangesAsync(ct);}
 public void WriteCookie(HttpResponse response,string token,DateTime expires)=>response.Cookies.Append(CookieName,token,new CookieOptions{HttpOnly=true,Secure=true,SameSite=SameSiteMode.Strict,Path="/api/v1/auth",Expires=expires,IsEssential=true}); public void DeleteCookie(HttpResponse response)=>response.Cookies.Delete(CookieName,new CookieOptions{HttpOnly=true,Secure=true,SameSite=SameSiteMode.Strict,Path="/api/v1/auth",IsEssential=true}); public static string? ReadCookie(HttpRequest request)=>request.Cookies[CookieName];
 private static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
