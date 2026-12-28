using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>What the tests of mails that are made later have in common: who gets them and what is in the outbox.</summary>
public abstract class MailApiTests(SeededApiFixture fixture) : RideApiTests(fixture)
{
    protected async Task<(int User, int Driver, string Email)> AddDriverWithMailAsync()
    {
        var (user, driver) = await AddDriverAsync();
        return (user, driver, await api.WithDbAsync(db => db.Benutzer.Where(item => item.Id == user).Select(item => item.Email).SingleAsync()));
    }

    protected async Task<FahrtenDto> PlanAsync(DateTime start, int driver)
    {
        var request = Request(start, Passenger("Anna"));
        request = request with { Fahrt = request.Fahrt with { FahrerId = driver, FahrzeugId = await AddVehicleAsync(8) } };
        var ride = await ReadAnswerAsync(await (await DispatcherAsync()).PostAsJsonAsync("/api/v1/rides?confirmOverlaps=true", request));
        return await ReadRideAsync(ride.Id);
    }

    protected async Task<(int Id, int Vehicle)> AddInitiativeAsync()
    {
        var id = await AddVehicleAsync(8);
        return await api.WithDbAsync(async db =>
        {
            var vehicle = await db.Fahrzeuge.SingleAsync(item => item.Id == id);
            vehicle.Initiative = new Initiativen { Name = $"Testinitiative {Guid.NewGuid():N}", AngelegtAm = DateTime.UtcNow };
            await db.SaveChangesAsync();
            return (vehicle.InitiativeId, id);
        });
    }

    protected async Task<(int Id, string Email)> AddMemberAsync(int initiative, params string[] roles)
    {
        var added = await api.CreateExtraAccountAsync(roles);
        await api.WithDbAsync(db => db.Benutzer.Where(user => user.Id == added.Id).ExecuteUpdateAsync(set => set.SetProperty(user => user.InitiativeId, initiative)));
        return added;
    }

    protected static async Task<int> AskAsync(HttpClient guest, int vehicle, int people, int days = 10)
    {
        var start = RideTimes.LocalNow().Date.AddDays(days).AddHours(9);
        using var response = await guest.PostAsJsonAsync("/api/v1/rental-requests",
            new CreateMietanfrageRequest(vehicle, start, start.AddHours(8), "Vereinsausflug", people, "Testverein", null, "+49 000 100", null));
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return (await response.Content.ReadFromJsonAsync<MietanfrageDto>())!.Id;
    }

    protected static void AssertInOrder(string text, params string[] parts)
    {
        var position = 0;
        foreach (var part in parts)
        {
            var found = text.IndexOf(part, position, StringComparison.Ordinal);
            Assert.True(found >= 0, $"„{part}“ fehlt oder steht zu früh in:\n{text}");
            position = found + part.Length;
        }
    }

    protected async Task<(string Type, string Subject, string Text, bool IsUrgent)[]> MailsAsync(string email)
        => [.. (await api.WithDbAsync(db => db.EmailOutbox.AsNoTracking().Where(mail => mail.Recipient == email).OrderBy(mail => mail.CreatedAtUtc).ToListAsync()))
            .Select(mail => (mail.EmailType, mail.Subject,
                WebUtility.HtmlDecode(JsonDocument.Parse(mail.TemplateDataJson!).RootElement.GetProperty("htmlBody").GetString()!.Replace("<br />", "\n")), mail.IsUrgent))];

    // Of this service only.
    protected sealed class ErrorLog<TService> : ILogger<TService>
    {
        public ConcurrentQueue<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Entries.Enqueue($"{formatter(state, exception)} {exception}");
        }
    }
}
