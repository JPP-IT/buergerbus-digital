using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

// Checking a password takes much longer than the rest of a login. If only some rejections include it,
// the response time tells which addresses have an account.
[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class LoginResponseTimeTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    [MariaDbTheory]
    [InlineData("unknown")]
    [InlineData("inactive")]
    [InlineData("invited")]
    [InlineData("wrong password")]
    [InlineData("too many attempts")]
    public async Task EveryRejectedLoginChecksOnePassword(string reason)
    {
        var hasher = new RecordingHasher();
        await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<IPasswordHasher<Benutzer>>(hasher)));
        using var client = host.CreateClient();
        client.BaseAddress = new Uri("https://localhost");
        var account = TestAccounts.DisponentA;
        var email = reason switch
        {
            "unknown" => "unbekannt@example.invalid",
            "inactive" => TestAccounts.InaktivA.Email,
            "invited" => (await api.InviteAsync()).Email,
            _ => account.Email
        };
        if (reason == "too many attempts")
        {
            // Five by address and five by user name use up the ten attempts of the account. The database
            // matches the third spelling as well.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await RejectedAsync(account.Email);
                await RejectedAsync(account.Name);
            }

            email = account.Email.Replace('e', 'é');
        }

        hasher.Checked.Clear();
        await RejectedAsync(email);

        Assert.True(Assert.Single(hasher.Checked).Length > 80, "Ohne echten Hash endet die Prüfung sofort.");

        async Task RejectedAsync(string identifier)
        {
            using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(identifier, "Wrong password 1!"));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    private sealed class RecordingHasher : IPasswordHasher<Benutzer>
    {
        private readonly PasswordHasher<Benutzer> hasher = new();

        public ConcurrentQueue<string> Checked { get; } = [];

        public string HashPassword(Benutzer user, string password) => hasher.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(Benutzer user, string hashedPassword, string providedPassword)
        {
            Checked.Enqueue(hashedPassword);
            return hasher.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
