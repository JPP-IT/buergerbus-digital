using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Tests.Seed;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Anmeldung")]
[Trait("Anforderung", "F01")]
public sealed class AccountDeactivationApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string LoginPath = "/api/v1/auth/login";
    private const string RefreshPath = "/api/v1/auth/refresh";
    private const string OwnProfilePath = "/api/v1/users/me";

    [MariaDbFact]
    public async Task DeactivatedAccountIsLoggedOutUntilItIsActiveAgain()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using var person = api.CreateAnonymousClient();
        await LoginAsync(person, email, HttpStatusCode.OK);

        await SaveProfileAsync(admin, id, email, active: false, HttpStatusCode.OK);

        await CheckAccessAsync(person, HttpStatusCode.Unauthorized);
        await LoginAsync(person, email, HttpStatusCode.Unauthorized);

        await SaveProfileAsync(admin, id, email, active: true, HttpStatusCode.OK);

        // The sessions from before stay ended.
        await CheckAccessAsync(person, HttpStatusCode.Unauthorized);
        await LoginAsync(person, email, HttpStatusCode.OK);
        await CheckAccessAsync(person, HttpStatusCode.OK);
    }

    // The profile page always sends the status along.
    [MariaDbFact]
    public async Task SavingOtherProfileDataKeepsThePersonLoggedIn()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var admin = await api.ClientAsync(TestAccounts.AdminA);
        using var person = api.CreateAnonymousClient();
        await LoginAsync(person, email, HttpStatusCode.OK);

        await SaveProfileAsync(admin, id, email, active: true, HttpStatusCode.OK);

        await CheckAccessAsync(person, HttpStatusCode.OK);
    }

    [MariaDbFact]
    public async Task OtherPeopleCannotDeactivateAnAccount()
    {
        var (id, email) = await api.CreateExtraAccountAsync();
        var driver = await api.ClientAsync(TestAccounts.FahrerA);

        await SaveProfileAsync(driver, id, email, active: false, HttpStatusCode.Forbidden);

        using var person = api.CreateAnonymousClient();
        await LoginAsync(person, email, HttpStatusCode.OK);
    }

    private static async Task SaveProfileAsync(HttpClient client, int id, string email, bool active, HttpStatusCode expected)
    {
        var profile = new UpdateUserProfileRequest(null, null, $"Test {email.Split('@')[0]}", null, null, null, null, null, null, "0000 1234", null, active, null);
        using var response = await client.PutAsJsonAsync($"/api/v1/users/{id}", profile);
        await ApiAssert.StatusAsync(expected, response);
    }

    // Like the browser: the token for every request, the cookie for a new token.
    private static async Task CheckAccessAsync(HttpClient client, HttpStatusCode expected)
    {
        using var profile = await client.GetAsync(OwnProfilePath);
        await ApiAssert.StatusAsync(expected, profile);
        using var renewed = await client.PostAsync(RefreshPath, null);
        await ApiAssert.StatusAsync(expected, renewed);
    }

    private static async Task LoginAsync(HttpClient client, string email, HttpStatusCode expected)
    {
        using var response = await client.PostAsJsonAsync(LoginPath, new LoginRequest(email, SeededApiFixture.Password));
        await ApiAssert.StatusAsync(expected, response);
        if (expected != HttpStatusCode.OK)
            return;

        var login = await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login?.Token);
    }
}
