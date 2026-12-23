using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class PasswordApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string ForgotPasswordPath = "/api/v1/auth/forgot-password";
    private const string ResetPasswordPath = "/api/v1/auth/reset-password";
    private const string ChangePasswordPath = "/api/v1/auth/change-password";

    [MariaDbFact]
    public async Task EasyPasswordIsRejectedAndTheLinkStaysValid()
    {
        var (_, email, invitation) = await api.InviteAsync();
        using var client = api.CreateAnonymousClient();

        foreach (var easy in new[] { "Kurz-1!", "Passwort1!", email.Split('@')[0] })
            using (var rejected = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, easy)))
                await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejected);

        using var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, "Own new password 1!"));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
    }

    [MariaDbFact]
    public async Task EasyPasswordIsAlsoRejectedInTheProfile()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);

        using var rejected = await client.PostAsJsonAsync(ChangePasswordPath, new ChangePasswordRequest(SeededApiFixture.Password, "Passwort1!"));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejected);
        Assert.Contains("leicht zu erraten", await rejected.Content.ReadFromJsonAsync<string>());
    }

    [MariaDbFact]
    public async Task PasswordCountsExactlyAsTyped()
    {
        const string first = " first own password ", second = " second own password ";
        var (_, email, invitation) = await api.InviteAsync();
        using var client = api.CreateAnonymousClient();
        using (var accepted = await client.PostAsJsonAsync(ResetPasswordPath, new ResetPasswordRequest(invitation, first)))
            await ApiAssert.StatusAsync(HttpStatusCode.OK, accepted);
        using (var trimmed = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, first.Trim())))
            await ApiAssert.StatusAsync(HttpStatusCode.Unauthorized, trimmed);
        using var loggedIn = await api.LoginAsync(email, first);

        using var changed = await loggedIn.PostAsJsonAsync(ChangePasswordPath, new ChangePasswordRequest(first, second));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, changed);
        (await api.LoginAsync(email, second)).Dispose();
    }

    [MariaDbFact]
    public async Task AnOlderHashIsRenewedAtTheNextLogin()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var older = new PasswordHasher<Benutzer>().HashPassword(null!, SeededApiFixture.Password);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.PasswortHash, older)));

        (await api.LoginAsync(email, SeededApiFixture.Password)).Dispose();

        var renewed = await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id).Select(user => user.PasswortHash).SingleAsync());
        Assert.Equal(220_000u, BinaryPrimitives.ReadUInt32BigEndian(Convert.FromBase64String(renewed).AsSpan(5)));
        (await api.LoginAsync(email, SeededApiFixture.Password)).Dispose();
    }

    // Somebody logs in with the former password while the new one is being saved.
    [MariaDbFact]
    public async Task RenewingAnOlderHashDoesNotReplaceANewPassword()
    {
        const string newPassword = "Own new password 1!";
        var (id, email) = await api.CreateExtraAccountAsync();
        await StorePasswordAsync(new PasswordHasher<Benutzer>().HashPassword(null!, SeededApiFixture.Password));
        await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IPasswordHasher<Benutzer>>(new HasherWithADelay(() => StorePasswordAsync(new PasswordHasher<Benutzer>().HashPassword(null!, newPassword))))));
        using var client = host.CreateClient();
        client.BaseAddress = new Uri("https://localhost");

        using var login = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, SeededApiFixture.Password));

        await ApiAssert.StatusAsync(HttpStatusCode.OK, login);
        (await api.LoginAsync(email, newPassword)).Dispose();

        Task<int> StorePasswordAsync(string hash) => api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(user => user.PasswortHash, hash)));
    }

    // Somebody else still knows the former password while it is being reset.
    [MariaDbFact]
    [Trait("Anforderung", "P6")]
    public async Task AReplacedPasswordDoesNotChangeTheNewOne()
    {
        const string resetPassword = "Own reset password 1!";
        var (id, email) = await api.CreateExtraAccountAsync();
        using var loggedIn = await api.LoginAsync(email, SeededApiFixture.Password);
        await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddSingleton<IPasswordHasher<Benutzer>>(new HasherWithADelay(() => api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == id)
                .ExecuteUpdateAsync(set => set.SetProperty(user => user.PasswortHash, new PasswordHasher<Benutzer>().HashPassword(null!, resetPassword))))))));
        using var client = host.CreateClient();
        client.BaseAddress = new Uri("https://localhost");
        client.DefaultRequestHeaders.Authorization = loggedIn.DefaultRequestHeaders.Authorization;

        using var rejected = await client.PostAsJsonAsync(ChangePasswordPath, new ChangePasswordRequest(SeededApiFixture.Password, "Own new password 1!"));

        await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, rejected);
        Assert.Equal("Aktuelles Passwort ist falsch.", await rejected.Content.ReadFromJsonAsync<string>());
        (await api.LoginAsync(email, resetPassword)).Dispose();
        var entry = Assert.Single(await api.WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(item => item.Action == "password_changed" && item.UserId == id).ToListAsync()));
        Assert.Equal(("failed", "{\"reason\":\"wrong_password\"}"), (entry.Result, entry.MetadataJson));
    }

    // The account changes after its password was checked.
    private sealed class HasherWithADelay(Func<Task> meanwhile) : IPasswordHasher<Benutzer>
    {
        private readonly PasswordHasher<Benutzer> hasher = new();

        public string HashPassword(Benutzer user, string password) => hasher.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(Benutzer user, string hashedPassword, string providedPassword)
        {
            var result = hasher.VerifyHashedPassword(user, hashedPassword, providedPassword);
            meanwhile().GetAwaiter().GetResult();
            return result == PasswordVerificationResult.Failed ? result : PasswordVerificationResult.SuccessRehashNeeded;
        }
    }

    // Whoever sits at an open session must not find out the password by trying.
    [MariaDbFact]
    public async Task WrongCurrentPasswordsAreLimitedAndLogged()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        using var client = await api.LoginAsync(email, SeededApiFixture.Password);
        for (var attempt = 0; attempt < 5; attempt++)
            using (var wrong = await client.PostAsJsonAsync(ChangePasswordPath, new ChangePasswordRequest($"Wrong password {attempt}!", "Own new password 1!")))
                await ApiAssert.StatusAsync(HttpStatusCode.BadRequest, wrong);

        using var limited = await client.PostAsJsonAsync(ChangePasswordPath, new ChangePasswordRequest(SeededApiFixture.Password, "Own new password 1!"));

        await ApiAssert.StatusAsync(HttpStatusCode.TooManyRequests, limited);
        Assert.Equal(5, await api.WithDbAsync(db => db.AuditLogs.CountAsync(item =>
            item.Action == "password_changed" && item.Result == "failed" && item.UserId == id)));
    }

    // Preparing the mail takes time. Before the answer it would show which addresses have an account.
    [MariaDbFact]
    public async Task ForgotPasswordDoesTheSameWorkBeforeEveryAnswer()
    {
        var (_, email) = await api.CreateExtraAccountAsync();
        var commands = new CommandsBeforeTheAnswer();
        await using var host = api.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.ConfigureDbContext<AppDbContext>((provider, options) =>
            {
                commands.Accessor = provider.GetRequiredService<IHttpContextAccessor>();
                options.AddInterceptors(commands);
            });
        }));
        using var client = host.CreateClient();
        client.BaseAddress = new Uri("https://localhost");

        var unknown = await CountAsync("unbekannt@example.invalid");
        var known = await CountAsync(email);

        Assert.Equal(unknown, known);
        Assert.True(commands.Total > known, "Ohne gezählte Abfragen sagt der Vergleich nichts.");
        Assert.False(string.IsNullOrEmpty(await api.ReadLatestLinkTokenAsync(email)));

        async Task<int> CountAsync(string address)
        {
            commands.Count = 0;
            using var response = await client.PostAsJsonAsync(ForgotPasswordPath, new ForgotPasswordRequest(address));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            return commands.Count;
        }
    }

    private sealed class CommandsBeforeTheAnswer : DbCommandInterceptor
    {
        public int Count, Total;
        public IHttpContextAccessor? Accessor;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Total);
            if (Accessor?.HttpContext is { Response.HasStarted: false })
                Interlocked.Increment(ref Count);
            return ValueTask.FromResult(result);
        }
    }
}
