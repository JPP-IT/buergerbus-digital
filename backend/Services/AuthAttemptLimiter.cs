using System.Globalization;
using System.Threading.RateLimiting;

namespace BuergerbusAPI.Services;

public enum AuthAttempt
{
    Login,
    LoginAccountFromAddress,
    LoginAccount,
    ResetRequest,
    ResetRequestAccount,
    Link,
    PasswordChange,
    Invitation,
    InvitationSender
}

/// <summary>
/// Begrenzt Anmeldungen und Reset-Anfragen je Konto und Client-Adresse, Link-Einlösungen je Link,
/// Passwortänderungen je Konto und Einladungen je Konto und je Person, die einlädt. Die großzügigeren Grenzen je Client-Adresse stehen in Program.cs.
/// </summary>
public sealed class AuthAttemptLimiter : IDisposable
{
    private static readonly TimeSpan LoginWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LinkWindow = TimeSpan.FromMinutes(15);

    private readonly PartitionedRateLimiter<(AuthAttempt Kind, string Key)> limiter =
        PartitionedRateLimiter.Create<(AuthAttempt Kind, string Key), (AuthAttempt Kind, string Key)>(attempt =>
            RateLimitPartition.GetFixedWindowLimiter(attempt, partition => partition.Kind switch
            {
                AuthAttempt.Login => Options(5, LoginWindow),
                AuthAttempt.ResetRequest => Options(3, LinkWindow),
                AuthAttempt.Link => Options(5, LinkWindow),
                AuthAttempt.PasswordChange => Options(5, LinkWindow),
                // The database matches an address in many spellings ("é" equals "e"), so the account is
                // counted as well. Twice the limit, because the two windows do not start together and
                // nobody who always types the same address should run into this one.
                AuthAttempt.LoginAccountFromAddress => Options(10, LoginWindow),
                // All client addresses together. Far above what one of them may do, otherwise anybody
                // could lock somebody else out by typing wrong passwords.
                AuthAttempt.LoginAccount => Options(60, LoginWindow),
                // Here one address is enough to reach the limit. The mails go to the right person anyway,
                // and each link in them works.
                AuthAttempt.ResetRequestAccount => Options(6, LinkWindow),
                // The address may belong to somebody who never asked for the account.
                AuthAttempt.Invitation => Options(3, LinkWindow),
                // Including new accounts. More than anybody enters by hand, but it stops a stolen login.
                AuthAttempt.InvitationSender => Options(60, LinkWindow),
                _ => throw new ArgumentOutOfRangeException(nameof(attempt))
            }));

    /// <summary>Zählt einen Versuch. Liefert die fertige Antwort 429, wenn die Grenze erreicht ist.</summary>
    public IResult? Reject(AuthAttempt kind, string key)
    {
        // Hashed, because callers may send keys of any length and addresses need not stay in memory.
        using var lease = limiter.AttemptAcquire((kind, PasswordResetTokenHelper.HashToken(key)));
        return lease.IsAcquired ? null : TooManyAttemptsResult.From(lease);
    }

    public bool IsAllowed(AuthAttempt kind, string key) => Reject(kind, key) is null;

    public void Dispose() => limiter.Dispose();

    private static FixedWindowRateLimiterOptions Options(int permits, TimeSpan window)
        => new() { PermitLimit = permits, Window = window, QueueLimit = 0 };
}

public sealed class TooManyAttemptsResult(TimeSpan wait) : IResult
{
    public static TooManyAttemptsResult From(RateLimitLease lease)
        => new(lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : TimeSpan.FromMinutes(1));

    public Task ExecuteAsync(HttpContext httpContext)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        httpContext.Response.Headers.RetryAfter = Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        return httpContext.Response.WriteAsJsonAsync(
            $"Zu viele Versuche. Bitte warte {(minutes == 1 ? "eine Minute" : $"{minutes} Minuten")} und versuche es dann noch einmal.",
            httpContext.RequestAborted);
    }
}
