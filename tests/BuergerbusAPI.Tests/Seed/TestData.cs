using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests.Seed;

// Base data for the API tests: initiatives A and B, all accounts from TestAccounts,
// one vehicle and one regular passenger per initiative, and four rides:
// A1 and B1 published, A2 and B2 saved as drafts. A1 has an internal remark.
internal sealed class TestData
{
    // The days of the four rides.
    internal static readonly DateTime FirstDay = new(2030, 7, 15);
    internal static readonly DateTime LastDay = new(2030, 7, 16);

    public required int InitiativeA { get; init; }
    public required int InitiativeB { get; init; }
    public required IReadOnlyDictionary<string, int> RoleIds { get; init; }
    public required IReadOnlyDictionary<string, int> DriverIds { get; init; }
    public required int VehicleA { get; init; }
    public required int VehicleB { get; init; }
    public required int PassengerA { get; init; }
    public required int PassengerB { get; init; }
    public required int RideA1 { get; init; }
    public required int RideA2Draft { get; init; }
    public required int RideB1 { get; init; }
    public required int RideB2Draft { get; init; }

    public int InitiativeId(string initiativeKey)
        => initiativeKey == TestAccounts.InitiativeA ? InitiativeA : InitiativeB;

    internal static async Task<TestData> CreateAsync(SeededApiFixture api)
    {
        var stored = await api.WithScopeAsync(async services =>
        {
            var db = services.GetRequiredService<AppDbContext>();
            var passwordHasher = services.GetRequiredService<IPasswordHasher<Benutzer>>();
            var now = DateTime.UtcNow;
            var roles = await db.Rollen.ToDictionaryAsync(role => role.Rollenname);
            var initiatives = new Dictionary<string, Initiativen>
            {
                [TestAccounts.InitiativeA] = new() { Name = "Testinitiative A", AngelegtAm = now },
                [TestAccounts.InitiativeB] = new() { Name = "Testinitiative B", AngelegtAm = now },
            };

            var users = TestAccounts.All.ToDictionary(
                account => account.Key,
                account => CreateUser(account, initiatives[account.InitiativeKey], roles, passwordHasher, now));
            var drivers = TestAccounts.All
                .Where(account => account.Roles.Contains(AuthUtils.FahrerRole))
                .ToDictionary(
                    account => account.Key,
                    account => new Fahrer { Benutzer = users[account.Key], Aktiv = true, AngelegtAm = now });
            var vehicles = initiatives.ToDictionary(pair => pair.Key, pair => new Fahrzeug
            {
                Initiative = pair.Value,
                Kennzeichen = $"TEST-{pair.Key}1",
                Bezeichnung = $"Testbus {pair.Key}",
                Kapazitaet = 8,
                Status = "Einsatzbereit",
                Aktiv = true,
                Betriebsaufnahme = new DateTime(2026, 1, 1)
            });
            var passengers = initiatives.ToDictionary(pair => pair.Key, pair => new Fahrgast
            {
                Initiative = pair.Value,
                Vorname = "Testgast",
                Nachname = $"Initiative {pair.Key}",
                Adresse = $"Teststraße {pair.Key}, 00000 Testort",
                Email = $"fahrgast.{pair.Key.ToLowerInvariant()}@example.invalid",
                Aktiv = true,
                AngelegtAm = now
            });

            db.Initiativen.AddRange(initiatives.Values);
            db.Benutzer.AddRange(users.Values);
            db.Fahrer.AddRange(drivers.Values);
            db.Fahrzeuge.AddRange(vehicles.Values);
            db.Fahrgaeste.AddRange(passengers.Values);
            await db.SaveChangesAsync();

            return (
                InitiativeA: initiatives[TestAccounts.InitiativeA].Id,
                InitiativeB: initiatives[TestAccounts.InitiativeB].Id,
                RoleIds: roles.ToDictionary(pair => pair.Key, pair => pair.Value.Id),
                DriverIds: drivers.ToDictionary(pair => pair.Key, pair => pair.Value.Id),
                VehicleA: vehicles[TestAccounts.InitiativeA].Id,
                VehicleB: vehicles[TestAccounts.InitiativeB].Id,
                PassengerA: passengers[TestAccounts.InitiativeA].Id,
                PassengerB: passengers[TestAccounts.InitiativeB].Id);
        });

        // Rides go through the API, so the seed uses the same validation as the application.
        var dispatcherA = await api.ClientAsync(TestAccounts.DisponentA);
        var dispatcherB = await api.ClientAsync(TestAccounts.DisponentB);
        var rideA1 = await CreateRideAsync(dispatcherA, RideRequest(
            "Testfahrt A1", FirstDay.AddHours(9), "Offen",
            stored.DriverIds[TestAccounts.FahrerA.Key], stored.VehicleA, passengerId: stored.PassengerA,
            remark: "Interne Testbemerkung A1"));
        var rideA2 = await CreateRideAsync(dispatcherA, RideRequest(
            "Testfahrt A2 Entwurf", LastDay.AddHours(10), "Gespeichert"));
        var rideB1 = await CreateRideAsync(dispatcherB, RideRequest(
            "Testfahrt B1", FirstDay.AddHours(9), "Offen",
            stored.DriverIds[TestAccounts.FahrerB.Key], stored.VehicleB, passengerId: stored.PassengerB));
        var rideB2 = await CreateRideAsync(dispatcherB, RideRequest(
            "Testfahrt B2 Entwurf", LastDay.AddHours(10), "Gespeichert"));

        return new TestData
        {
            InitiativeA = stored.InitiativeA,
            InitiativeB = stored.InitiativeB,
            RoleIds = stored.RoleIds,
            DriverIds = stored.DriverIds,
            VehicleA = stored.VehicleA,
            VehicleB = stored.VehicleB,
            PassengerA = stored.PassengerA,
            PassengerB = stored.PassengerB,
            RideA1 = rideA1,
            RideA2Draft = rideA2,
            RideB1 = rideB1,
            RideB2Draft = rideB2
        };
    }

    internal static CreateFahrtRequest RideRequest(
        string title,
        DateTime start,
        string status,
        int? driverId = null,
        int? vehicleId = null,
        int? initiativeId = null,
        int? passengerId = null,
        string? remark = null)
    {
        var end = start.AddMinutes(30);
        return new CreateFahrtRequest(
            new FahrtMetaDto(title, start.Date, null, "Testziel", "standard", start, end, remark, status,
                driverId, vehicleId, initiativeId),
            [new CreateFahrtTeilnehmerDto(passengerId, "Testgast", "Mitfahrt", null, null, false,
                "Testabholung", "Testziel", start, end, 1, null)]);
    }

    private static async Task<int> CreateRideAsync(HttpClient client, CreateFahrtRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/rides", request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        var ride = await response.Content.ReadFromJsonAsync<FahrtenDto>();
        Assert.NotNull(ride);
        return ride.Id;
    }

    internal static Benutzer CreateUser(
        TestAccount account,
        Initiativen initiative,
        IReadOnlyDictionary<string, Rollen> roles,
        IPasswordHasher<Benutzer> passwordHasher,
        DateTime now)
    {
        var user = new Benutzer
        {
            Nutzername = account.Name,
            Email = account.Email,
            PasswortHash = string.Empty,
            AktiveRolle = RolePriorityResolver.ResolveHighestRole(account.Roles),
            Aktiv = account.Active,
            AngelegtAm = now,
            AktiviertAm = now,
            Initiative = initiative,
            BenutzerRollen = account.Roles.Select(role => new BenutzerRolle { Rolle = roles[role] }).ToList()
        };
        user.PasswortHash = passwordHasher.HashPassword(user, SeededApiFixture.Password);
        return user;
    }
}
