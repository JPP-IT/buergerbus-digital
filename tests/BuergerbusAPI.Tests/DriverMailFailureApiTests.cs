using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>A ride is saved even if its driver cannot be told. The log of the server says so.</summary>
[Trait("Bereich", "Mailversand")]
[Trait("Anforderung", "P6")]
public sealed class DriverMailFailureApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    [MariaDbFact]
    public async Task AMailThatFailsIsLoggedWithTheRide()
    {
        var (dispatcher, driverId) = (await DispatcherAsync(), api.Data.DriverIds[TestAccounts.FahrerA.Key]);
        var (updated, assigned, taken) = (await CreateRideAsync(Passenger("Anna")), await CreateRideAsync(Passenger("Berta")), await CreateRideAsync(Passenger("Cora")));
        var request = Request(NextStart(), Passenger("Dora"));
        using var log = new ErrorLog();
        api.Host.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);
        await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER TestRefusesMail BEFORE INSERT ON WaitingNews FOR EACH ROW SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'refused by the test'"));

        try
        {
            var created = await ReadAnswerAsync(await dispatcher.PostAsJsonAsync("/api/v1/rides", request with { Fahrt = request.Fahrt with { FahrerId = driverId } }));
            Assert.Equal(driverId, created.FahrerId);
            AssertLogged(created.Id);

            await SaveAsync(Edit(updated) with { Fahrt = Edit(updated).Fahrt with { FahrerId = driverId } }, updated.Id);
            AssertLogged(updated.Id);

            using var assignment = await AssignAsync(assigned.Id, $"driver/{driverId}");
            await ApiAssert.StatusAsync(HttpStatusCode.OK, assignment);
            AssertLogged(assigned.Id);

            using var registration = await RegisterAsync(taken.Id);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, registration);
            // The disposition hears about it as well (F18). All that could not be told to is logged, each on its own.
            AssertLogged(taken.Id, 1 + await api.WithDbAsync(db => db.Benutzer.CountAsync(user => user.InitiativeId == api.Data.InitiativeA && user.Aktiv && user.AktiviertAm != null
                && user.BenutzerRollen.Any(role => role.Rolle!.Rollenname == AuthUtils.DisponentRole))));
        }
        finally
        {
            await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("DROP TRIGGER TestRefusesMail"));
        }

        void AssertLogged(int rideId, int people = 1)
        {
            var entries = log.Entries.Where(entry => entry.Contains($"Fahrt {rideId}:", StringComparison.Ordinal)).ToList();
            Assert.Equal(people, entries.Count);
            Assert.All(entries, entry =>
            {
                Assert.Contains("refused by the test", entry);
                Assert.DoesNotContain("example.invalid", entry);
                Assert.DoesNotContain(TestAccounts.FahrerA.Name, entry);
                Assert.DoesNotContain("Testgast", entry);
            });
        }
    }

    // Also what is logged of the exception.
    private sealed class ErrorLog : ILoggerProvider, ILogger
    {
        public ConcurrentBag<string> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Error;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Entries.Add($"{formatter(state, exception)} {exception}");
        }
    }
}
