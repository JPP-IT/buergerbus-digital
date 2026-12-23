using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class AuthAttemptLimiterTests
{
    // Reaching the limits per account changes no answer, so a wrong number there would go unnoticed.
    [Theory]
    [InlineData(AuthAttempt.Login, 5, 1)]
    [InlineData(AuthAttempt.LoginAccountFromAddress, 10, 1)]
    [InlineData(AuthAttempt.LoginAccount, 60, 1)]
    [InlineData(AuthAttempt.ResetRequest, 3, 15)]
    [InlineData(AuthAttempt.ResetRequestAccount, 6, 15)]
    [InlineData(AuthAttempt.Link, 5, 15)]
    [InlineData(AuthAttempt.PasswordChange, 5, 15)]
    [InlineData(AuthAttempt.Invitation, 3, 15)]
    [InlineData(AuthAttempt.InvitationSender, 60, 15)]
    public async Task EachKindHasItsOwnLimitAndWindow(AuthAttempt kind, int allowed, int minutes)
    {
        using var limiter = new AuthAttemptLimiter();
        foreach (var other in Enum.GetValues<AuthAttempt>().Where(other => other != kind))
            for (var attempt = 0; attempt < 100; attempt++)
                limiter.Reject(other, "1");

        for (var attempt = 0; attempt < allowed; attempt++)
            Assert.Null(limiter.Reject(kind, "1"));

        var limited = limiter.Reject(kind, "1");
        Assert.NotNull(limited);
        var context = new DefaultHttpContext();
        await limited.ExecuteAsync(context);
        Assert.InRange(int.Parse(context.Response.Headers.RetryAfter!), minutes * 60 - 30, minutes * 60);
    }
}
