using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BuergerbusAPI.Tests;

// One table with every endpoint that needs a login and the roles that may use it.
// Each endpoint is really called with each role, with a request that would succeed.
[Trait("Bereich", "Rollen")]
[Trait("Anforderung", "F14")]
public sealed class EndpointRulesApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Allowed = "erlaubt";
    private const string Period = "from=2030-07-01&to=2030-07-31";

    private static readonly string[] Admins = [AuthUtils.AdminRole];
    private static readonly string[] Planners = [AuthUtils.AdminRole, AuthUtils.DisponentRole];
    private static readonly string[] PlannersAndDrivers = [.. Planners, AuthUtils.FahrerRole];
    private static readonly string[] Drivers = [AuthUtils.FahrerRole];
    private static readonly string[] Everybody = [.. PlannersAndDrivers, AuthUtils.GastRole];

    // The last two have a second role. It adds rights and never takes any away.
    private static readonly TestAccount[] Accounts =
    [
        TestAccounts.AdminA, TestAccounts.DisponentA, TestAccounts.FahrerA, TestAccounts.GastA,
        TestAccounts.DisponentFahrerA, TestAccounts.DisponentGastA
    ];

    private static readonly Rule[] Rules =
    [
        new("POST /api/v1/auth/change-password", Everybody)
        {
            OwnAccount = true,
            Body = _ => new ChangePasswordRequest(SeededApiFixture.Password, "Another synthetic password 2!")
        },
        new("GET /api/v1/app-settings", Everybody),
        new("GET /api/v1/notifications/active", Everybody),
        new("GET /api/v1/roles", Everybody),
        // Development only
        new("GET /api/v1/test", Everybody),

        new("GET /api/v1/users/me", Everybody),
        new("GET /api/v1/users/me/mail-settings", Everybody),
        new("PUT /api/v1/users/me/mail-settings", Everybody) { OwnAccount = true, Body = _ => new UpdateMailEinstellungenRequest(new() { ["Absagen"] = false }) },
        new("GET /api/v1/users", Planners) { Query = of => $"page=1&pageSize=25&initiativeId={of.InitiativeId}" },
        new("POST /api/v1/users", Planners) { Body = of => of.NewUser() },
        new("GET /api/v1/users/{id:int}", Planners) { Path = [of => of.UserAsync()] },
        new("GET /api/v1/users/{id:int}", Everybody) { OwnAccount = true, Path = [of => of.CallerAsync()] },
        new("PUT /api/v1/users/{id:int}", Admins) { Path = [of => of.UserAsync()], Body = Profile },
        new("PUT /api/v1/users/{id:int}", Everybody) { OwnAccount = true, Path = [of => of.CallerAsync()], Body = Profile },
        new("DELETE /api/v1/users/{id:int}", Admins) { Path = [of => of.UserAsync()] },
        new("POST /api/v1/users/{id:int}/invitation", Planners) { Path = [of => of.UserAsync()] },
        new("GET /api/v1/users/{id:int}/roles", Admins) { Path = [of => of.UserAsync()] },
        new("PUT /api/v1/users/{id:int}/roles", Planners) { Path = [of => of.UserAsync()], Body = _ => new UpdateRolesRequest([AuthUtils.FahrerRole], null) },
        new("PUT /api/v1/users/{id:int}/roles", Planners) { OwnAccount = true, Path = [of => of.CallerAsync()], Body = _ => new UpdateRolesRequest([AuthUtils.GastRole], null) },
        new("GET /api/v1/users/{id:int}/initiative", Planners) { Path = [of => of.UserAsync()] },
        new("PUT /api/v1/users/{id:int}/initiative", Planners) { Path = [of => of.UserAsync()], Body = of => new UpdateInitiativeRequest(of.InitiativeId) },
        new("GET /api/v1/initiatives/options", Planners),
        new("GET /api/v1/initiatives/{id:int}/settings", PlannersAndDrivers) { Path = [of => Task.FromResult($"{of.InitiativeId}")] },
        new("PUT /api/v1/initiatives/{id:int}/settings", Planners) { Path = [of => Task.FromResult($"{of.InitiativeId}")], Body = _ => new InitiativeEinstellungenDto(true) },

        new("GET /api/v1/drivers", PlannersAndDrivers) { Query = of => $"initiativeId={of.InitiativeId}" },
        new("PUT /api/v1/drivers/{driverId:int}", Planners)
        {
            Path = [of => Task.FromResult($"{of.DriverId}")],
            Body = _ => new UpdateFahrerRequest("0000 000", "Teststraße 1", "00000", "Testort", $"Test {Guid.NewGuid():N}")
        },

        // Drivers reach only the absences of their own, see DriverAbsenceApiTests.
        new("GET /api/v1/absences", PlannersAndDrivers) { Query = of => $"initiativeId={of.InitiativeId}" },
        new("POST /api/v1/drivers/{driverId:int}/absences", PlannersAndDrivers) { Path = [of => Task.FromResult($"{of.DriverId}")], Body = of => of.NewAbsence() },
        new("PUT /api/v1/absences/{id:int}", PlannersAndDrivers) { Path = [of => of.AbsenceAsync()], Body = of => of.NewAbsence() },
        new("DELETE /api/v1/absences/{id:int}", PlannersAndDrivers) { Path = [of => of.AbsenceAsync()] },

        // Drivers reach only the duty times of their own, see DriverDutyTimeApiTests.
        new("GET /api/v1/drivers/{driverId:int}/duty-times", PlannersAndDrivers) { Path = [of => Task.FromResult($"{of.DriverId}")] },
        new("POST /api/v1/drivers/{driverId:int}/duty-times", PlannersAndDrivers) { Path = [of => Task.FromResult($"{of.DriverId}")], Body = _ => Sample.NewDutyTime() },
        new("DELETE /api/v1/duty-times/{id:int}", PlannersAndDrivers) { Path = [of => of.DutyTimeAsync()] },

        new("GET /api/v1/vehicles", Everybody),
        new("GET /api/v1/vehicles/occupancy", Everybody) { FixedQuery = Period },
        new("POST /api/v1/vehicles", Planners) { Body = Vehicle },
        new("PUT /api/v1/vehicles/{id:int}", Planners) { Path = [of => of.VehicleAsync()], Body = Vehicle },
        new("DELETE /api/v1/vehicles/{id:int}", Planners) { Path = [of => of.VehicleAsync()] },
        new("GET /api/v1/vehicles/{fahrzeugId:int}/maintenance", Planners) { Path = [of => of.VehicleAsync()] },
        new("POST /api/v1/vehicles/{fahrzeugId:int}/maintenance", Planners) { Path = [of => of.VehicleAsync()], Body = Maintenance },
        new("PUT /api/v1/maintenance/{id:int}", Planners) { Path = [of => of.MaintenanceAsync()], Body = Maintenance },
        new("DELETE /api/v1/maintenance/{id:int}", Planners) { Path = [of => of.MaintenanceAsync()] },
        new("GET /api/v1/vehicles/{fahrzeugId:int}/damages", Planners) { Path = [of => of.VehicleAsync()] },
        new("POST /api/v1/vehicles/{fahrzeugId:int}/damages", Planners) { Path = [of => of.VehicleAsync()], Body = Damage },
        new("PUT /api/v1/damages/{id:int}", Planners) { Path = [of => of.DamageAsync()], Body = Damage },
        new("DELETE /api/v1/damages/{id:int}", Planners) { Path = [of => of.DamageAsync()] },

        new("GET /api/v1/blocked-periods", PlannersAndDrivers),
        new("POST /api/v1/vehicles/{fahrzeugId:int}/blocked-periods", Planners) { Path = [of => of.VehicleAsync()], Body = BlockedPeriod },
        new("PUT /api/v1/blocked-periods/{id:int}", Planners) { Path = [of => of.BlockedPeriodAsync()], Body = BlockedPeriod },
        new("DELETE /api/v1/blocked-periods/{id:int}", Planners) { Path = [of => of.BlockedPeriodAsync()] },

        new("GET /api/v1/passengers", Planners) { Query = of => $"initiativeId={of.InitiativeId}" },
        new("POST /api/v1/passengers", Planners) { Body = Passenger },
        new("GET /api/v1/passengers/{id:int}", Planners) { Path = [of => of.PassengerAsync()] },
        new("PUT /api/v1/passengers/{id:int}", Planners) { Path = [of => of.PassengerAsync()], Body = Passenger },
        new("DELETE /api/v1/passengers/{id:int}", Planners) { Path = [of => of.PassengerAsync()] },

        new("GET /api/v1/target-addresses", Planners),
        new("POST /api/v1/target-addresses", Planners) { Body = TargetAddress },
        new("PUT /api/v1/target-addresses/{id:int}", Planners) { Path = [of => of.TargetAddressAsync()], Body = TargetAddress },
        new("DELETE /api/v1/target-addresses/{id:int}", Planners) { Path = [of => of.TargetAddressAsync()] },

        new("GET /api/v1/rides", PlannersAndDrivers) { FixedQuery = Period },
        new("POST /api/v1/rides", Planners) { Body = of => of.NewRide() },
        new("GET /api/v1/rides/{id:int}", PlannersAndDrivers) { Path = [of => of.RideAsync()] },
        new("PUT /api/v1/rides/{id:int}", Planners) { Path = [of => of.RideAsync()], Body = of => of.NewRide() },
        new("DELETE /api/v1/rides/{id:int}", Planners) { Path = [of => of.RideAsync()] },
        new("GET /api/v1/rides/{id:int}/history", Planners) { Path = [of => of.RideAsync()] },
        new("GET /api/v1/rides/{id:int}/calendar", PlannersAndDrivers) { Path = [of => of.RideAsync()] },
        new("GET /api/v1/rides/mine/calendar", Drivers),
        new("POST /api/v1/ride-series", Planners) { Body = of => of.NewSeries() },
        new("PUT /api/v1/rides/{id:int}/series", Planners) { Path = [of => of.SeriesRideAsync()], BodyAsync = (of, path) => of.SeriesEditAsync(path[0]) },
        new("DELETE /api/v1/rides/{id:int}/series", Planners) { Path = [of => of.SeriesRideAsync()] },
        new("PATCH /api/v1/rides/{id:int}/driver/{fahrerId:int}", Planners) { Path = [of => of.RideWithoutDriverAsync(), of => Task.FromResult($"{of.DriverId}")] },
        new("PATCH /api/v1/rides/{id:int}/vehicle/{fahrzeugId:int}", Planners) { Path = [of => of.RideAsync(), of => of.VehicleAsync()] },
        new("POST /api/v1/rides/{fahrtId:int}/self-registration", Drivers) { Path = [of => of.RideWithoutDriverAsync()] },
        new("DELETE /api/v1/rides/{fahrtId:int}/self-registration", Drivers) { Path = [of => of.RideAsync()] },
        new("POST /api/v1/rides/{fahrtId:int}/participants", Planners) { Path = [of => of.RideAsync()], Body = of => of.NewRide().Teilnehmer[0] with { Startzeit = null, Endzeit = null } },
        new("PUT /api/v1/participants/{id:int}", Planners) { Path = [of => of.ParticipantAsync()], Body = of => of.NewRide().Teilnehmer[0] with { Startzeit = null, Endzeit = null } },
        new("DELETE /api/v1/participants/{id:int}", Planners) { Path = [of => of.ParticipantAsync()] },
        new("PATCH /api/v1/participants/{id:int}/completion", PlannersAndDrivers) { Path = [of => of.ParticipantAsync()], Body = _ => new FahrtTeilnehmerCheckDto(true) },

        new("GET /api/v1/rental-requests", Planners),
        new("GET /api/v1/rental-requests/mine", Everybody),
        new("POST /api/v1/rental-requests", Everybody) { Body = of => of.NewRentalRequest() },
        new("POST /api/v1/rental-requests/{id:int}/accept", Planners) { Path = [of => of.RentalRequestAsync()], Body = _ => new AcceptMietanfrageRequest(null, null) },
        new("POST /api/v1/rental-requests/{id:int}/reject", Planners) { Path = [of => of.RentalRequestAsync()], Body = _ => new RejectMietanfrageRequest(null) },

        new("GET /api/v1/admin/initiatives", Admins),
        new("POST /api/v1/admin/initiatives", Admins) { Body = _ => new CreateInitiativeRequest($"Test {Guid.NewGuid():N}", null) },
        new("GET /api/v1/admin/initiatives/{id:int}/delete-preview", Admins) { Path = [of => of.InitiativeAsync()] },
        new("PUT /api/v1/admin/initiatives/{id:int}", Admins) { Path = [of => of.InitiativeAsync()], Body = _ => new UpdateInitiativeDetailsRequest($"Test {Guid.NewGuid():N}", null) },
        new("DELETE /api/v1/admin/initiatives/{id:int}", Admins) { Path = [of => of.InitiativeAsync()] },

        new("GET /api/v1/admin/notifications", Admins),
        new("POST /api/v1/admin/notifications", Admins) { Body = Notice },
        new("GET /api/v1/admin/notifications/{id:guid}", Admins) { Path = [of => of.NoticeAsync()] },
        new("PUT /api/v1/admin/notifications/{id:guid}", Admins) { Path = [of => of.NoticeAsync()], Body = Notice },
        new("PATCH /api/v1/admin/notifications/{id:guid}/{state}", Admins) { Path = [of => of.NoticeAsync(), _ => Task.FromResult("activate")] },

        new("GET /api/v1/admin/broadcast-emails", Planners),
        new("GET /api/v1/admin/broadcast-emails/recipients", Planners),
        new("POST /api/v1/admin/broadcast-emails", Planners) { Body = of => new SendBroadcastNotificationRequest("Test", "Testtext", "GeneralInfo", [of.InitiativeId], Everybody: true) },
        new("GET /api/v1/admin/broadcast-emails/{id:guid}", Planners) { Path = [of => of.BroadcastAsync()] },

        new("GET /api/v1/admin/email/dashboard", Admins),
        new("GET /api/v1/admin/email/outbox", Admins),
        new("POST /api/v1/admin/email/outbox/{id:guid}/retry", Admins) { Path = [of => of.FailedMailAsync()] },
        new("GET /api/v1/admin/email/templates", Admins),
        new("PUT /api/v1/admin/email/templates/{type}", Admins) { Path = [MailType], Body = _ => EmailTemplateService.Default("TripUpdated") },
        new("POST /api/v1/admin/email/templates/{type}/reset", Admins) { Path = [MailType] },
        new("POST /api/v1/admin/email/templates/{type}/preview", Admins) { Path = [MailType] },
        new("POST /api/v1/admin/email/templates/{type}/test-send", Admins) { Path = [MailType], Body = _ => new TestMailRequest("test@example.invalid") },

        new("POST /api/v1/admin/cleanup/temporary-participants", Admins),
        new("GET /api/v1/admin/version", Admins),
        new("GET /api/v1/admin/settings", Admins),
        new("PUT /api/v1/admin/settings", Admins) { Body = _ => SystemSettingsService.ToDto(new SystemSettings()) },
        new("GET /api/v1/admin/audit-logs", Admins) { Query = _ => "page=1&pageSize=25" },
        new("GET /api/v1/admin/audit-logs/{id:long}", Admins) { Path = [of => of.LogEntryAsync()] },

        new("GET /api/v1/admin/pages", Admins),
        new("POST /api/v1/admin/pages", Admins) { Body = _ => new CreatePageRequest($"test-{Guid.NewGuid():N}", "Test", "Testtext", true, false, null) },
        new("GET /api/v1/admin/pages/{id:guid}", Admins) { Path = [of => of.PageAsync()] },
        new("PUT /api/v1/admin/pages/{id:guid}", Admins) { Path = [of => of.PageAsync()], Body = _ => new UpdatePageRequest($"test-{Guid.NewGuid():N}", "Test", "Testtext", true, false, null) },
        new("DELETE /api/v1/admin/pages/{id:guid}", Admins) { Path = [of => of.PageAsync()] },

        new("GET /api/v1/admin/footer-links", Admins),
        new("POST /api/v1/admin/footer-links", Admins) { Body = FooterLink },
        new("GET /api/v1/admin/footer-links/{id:guid}", Admins) { Path = [of => of.FooterLinkAsync()] },
        new("PUT /api/v1/admin/footer-links/{id:guid}", Admins) { Path = [of => of.FooterLinkAsync()], Body = FooterLink },
        new("DELETE /api/v1/admin/footer-links/{id:guid}", Admins) { Path = [of => of.FooterLinkAsync()] }
    ];

    // Calls that can move something to another initiative.
    private static readonly string[] Moves =
        ["PUT /api/v1/users/{id:int}/initiative", "PUT /api/v1/vehicles/{id:int}", "PUT /api/v1/passengers/{id:int}", "PUT /api/v1/target-addresses/{id:int}"];

    public static TheoryData<string> AllRules => [.. Rules.Select(rule => rule.Name)];

    // Calls that concern one thing of an initiative, for example a ride.
    public static TheoryData<string> RulesForOneThing
        => [.. RulesForDataOfAnInitiative.Where(rule => rule.Path is not []).Select(rule => rule.Name)];

    // Calls that name an initiative in the request.
    public static TheoryData<string> RulesNamingAnInitiative
        => [.. RulesForDataOfAnInitiative.Where(rule => rule.Path is [] || Moves.Contains(rule.Name)).Select(rule => rule.Name)];

    private static IEnumerable<Rule> RulesForDataOfAnInitiative
        => Rules.Where(rule => rule.Roles != Admins && !rule.OwnAccount && (rule.Path is not [] || rule.Query is not null || rule.Body is not null || rule.BodyAsync is not null));

    [Fact]
    public async Task EveryEndpointWithLoginIsInTheTable()
    {
        await using var host = new ApiTestHost();

        // Endpoints without login have their own list in AnonymousAccessApiTests.
        var endpoints = host.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["ANY"])
                .Select(method => $"{method} {((RouteEndpoint)endpoint).RoutePattern.RawText}"))
            .ToArray();
        var table = Rules.Select(rule => rule.Endpoint).Distinct().ToArray();

        Assert.Empty(endpoints.Except(table).Select(endpoint => $"fehlt in der Tabelle: {endpoint}")
            .Concat(table.Except(endpoints).Select(endpoint => $"gibt es nicht: {endpoint}")));
    }

    [MariaDbTheory]
    [MemberData(nameof(AllRules))]
    public async Task EveryRoleGetsWhatTheTableSays(string name)
    {
        var rule = Rules.Single(rule => rule.Name == name);

        var expected = Accounts.Select(account => $"{account.Key}: {(rule.Allows(account) ? Allowed : "403")}");

        Assert.Equal(expected, await AnswersAsync(rule, Accounts));
        Assert.Equal("401", await AnswerAsync(rule, null));
    }

    [MariaDbTheory]
    [MemberData(nameof(RulesForOneThing))]
    public async Task OnlyAdminsReachThingsOfAnotherInitiative(string name)
    {
        var rule = Rules.Single(rule => rule.Name == name);

        // A thing of another initiative answers like one that does not exist.
        Assert.Equal(ExpectedForAnotherInitiative(rule, "404").Skip(1),
            await AnswersAsync(rule, Accounts[1..], pathInitiative: TestAccounts.InitiativeB));

        // Naming its initiative in the request does not help either.
        Assert.Equal(ExpectedForAnotherInitiative(rule, "403"),
            Refused(await AnswersAsync(rule, Accounts, TestAccounts.InitiativeB, TestAccounts.InitiativeB)));
    }

    [MariaDbTheory]
    [MemberData(nameof(RulesNamingAnInitiative))]
    public async Task OnlyAdminsNameAnotherInitiative(string name)
    {
        var rule = Rules.Single(rule => rule.Name == name);

        Assert.Equal(ExpectedForAnotherInitiative(rule, "403"),
            Refused(await AnswersAsync(rule, Accounts, bodyInitiative: TestAccounts.InitiativeB)));
    }

    private static IEnumerable<string> ExpectedForAnotherInitiative(Rule rule, string refusal)
        => Accounts.Select(account => $"{account.Key}: {(!rule.Allows(account) ? "403" : account == TestAccounts.AdminA ? Allowed : refusal)}");

    // It depends on what the endpoint checks first, so 403 and 404 are equally good here.
    private static IEnumerable<string> Refused(IEnumerable<string> answers)
        => answers.Select(answer => answer.Replace(": 404", ": 403"));

    private async Task<List<string>> AnswersAsync(
        Rule rule, TestAccount[] accounts, string pathInitiative = TestAccounts.InitiativeA, string bodyInitiative = TestAccounts.InitiativeA)
    {
        var answers = new List<string>();
        foreach (var account in accounts)
            answers.Add($"{account.Key}: {await AnswerAsync(rule, account, pathInitiative, bodyInitiative)}");
        return answers;
    }

    // "erlaubt", or the status of the refusal. A refused call must not change anything.
    private async Task<string> AnswerAsync(
        Rule rule, TestAccount? account, string pathInitiative = TestAccounts.InitiativeA, string bodyInitiative = TestAccounts.InitiativeA)
    {
        var caller = account ?? TestAccounts.GastA;
        var email = rule.OwnAccount ? (await api.CreateExtraAccountAsync(caller.Roles)).Email : caller.Email;
        var client = account is null ? api.CreateAnonymousClient()
            : rule.OwnAccount ? await api.LoginAsync(email, SeededApiFixture.Password)
            : await api.ClientAsync(account);
        using var request = await rule.RequestAsync(
            new Sample(api, caller, email, pathInitiative), new Sample(api, caller, email, bodyInitiative));
        var before = await ChecksumsAsync();

        using var response = await client.SendAsync(request);

        var status = $"{(int)response.StatusCode}";
        var text = await response.Content.ReadAsStringAsync();
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return before == await ChecksumsAsync() ? status : $"{status}, aber Daten geändert";
        if (!response.IsSuccessStatusCode)
            Assert.Fail($"{caller.Key}: {status} {text}");

        // Names from the test data of initiative B.
        if (!caller.Roles.Contains(AuthUtils.AdminRole))
            Assert.DoesNotMatch("Testinitiative B|Testbus B|TEST-B1|Testfahrt B|Test (Disponent|Fahrer|Gast) B", text);
        // What an admin creates for another initiative must not end up in the own one.
        if (rule.Roles != Admins && text.StartsWith('{') && JsonNode.Parse(text)!["initiativeId"] is { } initiativeId)
            Assert.Equal(api.Data.InitiativeId(bodyInitiative), (int)initiativeId);
        return Allowed;
    }

    private Task<string> ChecksumsAsync() => api.WithDbAsync(async db =>
    {
        var sql = "CHECKSUM TABLE " + string.Join(", ", db.Model.GetEntityTypes().Select(type => $"`{type.GetTableName()}`").Distinct());
        var checksums = await db.Database.SqlQueryRaw<TableChecksum>(sql).ToListAsync();
        Assert.All(checksums, item => Assert.NotNull(item.Checksum));
        return string.Join(" ", checksums);
    });

    private sealed record TableChecksum(string Table, long? Checksum);

    private static Task<string> MailType(Sample _) => Task.FromResult("TripUpdated");

    private static object Profile(Sample _)
        => new UpdateUserProfileRequest(null, null, $"Test {Guid.NewGuid():N}", null, null, null, null, null, null, null, null, null, null);

    private static object Vehicle(Sample of)
        => new CreateFahrzeugRequest($"T-{Guid.NewGuid():N}"[..10], "Testbus", 8, 0, new DateTime(2026, 1, 1), of.InitiativeId, null, null);

    private static object Maintenance(Sample _) => new CreateWartungRequest(new DateTime(2026, 5, 1), null, null, "Testwerkstatt", null);

    private static object Damage(Sample _) => new CreateSchadenRequest("Testschaden", new DateTime(2026, 5, 1), null, "Offen");

    private static object BlockedPeriod(Sample _) => new SperrzeitRequest(new DateTime(2027, 5, 1), new DateTime(2027, 5, 3), "Testwerkstatt");

    private static object Passenger(Sample of)
        => new CreateFahrgastDto("Testgast", "Rechte", "Teststraße 1, 00000 Testort", null, null, null, null, null, null, null, true, of.InitiativeId);

    private static object TargetAddress(Sample of) => new SaveZieladresseRequest("Testklinik", "Teststraße 5, 00000 Testort", null, of.InitiativeId);

    private static object Notice(Sample of)
        => new AdminNotificationRequestDto("Testhinweis", "Testtext", AdminNotificationAudience.All, of.InitiativeId, default, DateTime.UtcNow, null, true);

    private static object FooterLink(Sample _)
        => new CreateFooterLinkRequest("Testlink", FooterLinkType.ExternalUrl, null, "https://example.invalid", 1, true, false);

    private sealed record Rule(string Endpoint, string[] Roles)
    {
        // The call concerns the caller's own account. It gets a new one, so that the shared accounts stay as they are.
        public bool OwnAccount { get; init; }

        // One value for each {placeholder} of the endpoint, in the same order.
        public Func<Sample, Task<string>>[] Path { get; init; } = [];
        public Func<Sample, string>? Query { get; init; }

        // What a call always needs and what names no initiative.
        public string? FixedQuery { get; init; }
        public Func<Sample, object>? Body { get; init; }

        // A body that depends on the values of the path, for example on the day of a ride.
        public Func<Sample, string[], Task<object>>? BodyAsync { get; init; }

        public string Name => OwnAccount ? $"{Endpoint} (eigenes Konto)" : Endpoint;

        public bool Allows(TestAccount account) => account.Roles.Any(Roles.Contains);

        // The address comes from the endpoint itself, so an entry cannot call a different one by mistake.
        public async Task<HttpRequestMessage> RequestAsync(Sample forPath, Sample forBody)
        {
            var parts = Endpoint.Split(' ');
            var path = parts[1];
            Assert.Equal(Path.Length, path.Count(letter => letter == '{'));
            var values = new List<string>();
            foreach (var value in Path)
            {
                values.Add(await value(forPath));
                path = new Regex(@"\{[^}]+\}").Replace(path, values[^1], 1);
            }

            var body = BodyAsync is not null ? await BodyAsync(forBody, [.. values]) : Body?.Invoke(forBody);
            return new HttpRequestMessage(HttpMethod.Parse(parts[0]), $"{path}?{FixedQuery ?? Query?.Invoke(forBody)}")
            {
                Content = body is null ? null : JsonContent.Create(body)
            };
        }
    }

    // Creates what a call needs in the given initiative. Always new, so that one call cannot spoil the next.
    private sealed class Sample(SeededApiFixture api, TestAccount caller, string callerEmail, string initiativeKey)
    {
        private static int lastDay;
        private static int lastAbsence;
        private static int lastDutyTime;

        public int InitiativeId => api.Data.InitiativeId(initiativeKey);

        // The caller's own driver profile, if there is one in this initiative.
        public int DriverId => api.Data.DriverIds[
            caller.InitiativeKey == initiativeKey && api.Data.DriverIds.ContainsKey(caller.Key) ? caller.Key
                : initiativeKey == TestAccounts.InitiativeA ? TestAccounts.FahrerA.Key : TestAccounts.FahrerB.Key];

        public Task<string> CallerAsync()
            => api.WithDbAsync(async db => $"{await db.Benutzer.Where(user => user.Email == callerEmail).Select(user => user.Id).SingleAsync()}");

        public CreateBenutzerRequest NewUser()
        {
            var name = $"neu-{Guid.NewGuid():N}";
            return new CreateBenutzerRequest(name, $"{name}@example.invalid", api.Data.RoleIds[AuthUtils.GastRole], InitiativeId);
        }

        // Invited and without a password, because only such accounts can be invited again.
        public Task<string> UserAsync()
        {
            var name = $"konto-{Guid.NewGuid():N}";
            return AddAsync(new Benutzer
            {
                Nutzername = name, Email = $"{name}@example.invalid", PasswortHash = string.Empty, Aktiv = true,
                AngelegtAm = DateTime.UtcNow, InitiativeId = InitiativeId, AktiveRolle = AuthUtils.GastRole,
                BenutzerRollen = [new BenutzerRolle { RolleId = api.Data.RoleIds[AuthUtils.GastRole] }]
            }, user => user.Id);
        }

        public Task<string> VehicleAsync() => AddAsync(NewVehicle(), vehicle => vehicle.Id);

        public Task<string> MaintenanceAsync() => AddAsync(new Wartungen
        {
            Fahrzeug = NewVehicle(), InitiativeId = InitiativeId, Ort = "Testwerkstatt", LetzterTermin = new DateTime(2026, 5, 1)
        }, maintenance => maintenance.Id);

        public Task<string> DamageAsync() => AddAsync(new Schaden
        {
            Fahrzeug = NewVehicle(), InitiativeId = InitiativeId, Beschreibung = "Testschaden", Status = "Offen", Enstanden_Am = new DateTime(2026, 5, 1)
        }, damage => damage.Id);

        public Task<string> BlockedPeriodAsync() => AddAsync(new Sperrzeit
        {
            Fahrzeug = NewVehicle(), InitiativeId = InitiativeId, Grund = "Testwerkstatt", Von = new DateTime(2026, 5, 1), Bis = new DateTime(2026, 5, 2)
        }, block => block.Id);

        public Task<string> PassengerAsync() => AddAsync(new Fahrgast
        {
            Vorname = "Testgast", Nachname = "Rechte", Adresse = "Teststraße 1, 00000 Testort", Aktiv = true,
            AngelegtAm = DateTime.UtcNow, InitiativeId = InitiativeId
        }, passenger => passenger.Id);

        // Every absence gets its own hours, because those of a driver must not overlap.
        public SaveAbwesenheitRequest NewAbsence()
        {
            var from = RideTimes.LocalNow().Date.AddDays(1 + Interlocked.Increment(ref lastAbsence)).AddHours(9);
            return new SaveAbwesenheitRequest(from, from.AddHours(8), AbwesenheitsArt.Urlaub);
        }

        public Task<string> AbsenceAsync()
        {
            var absence = NewAbsence();
            return AddAsync(new Abwesenheit
            {
                FahrerId = DriverId, InitiativeId = InitiativeId, Von = absence.Von, Bis = absence.Bis, Art = AbwesenheitsArt.Urlaub
            }, item => item.Id);
        }

        // Every duty time gets its own minutes for the same reason.
        public static CreateDienstzeitenRequest NewDutyTime()
        {
            var number = Interlocked.Increment(ref lastDutyTime);
            var from = new TimeOnly(0, 0).AddMinutes(number / 7 * 5);
            return new CreateDienstzeitenRequest([1 + number % 7], from, from.AddMinutes(5));
        }

        public Task<string> DutyTimeAsync()
        {
            var time = NewDutyTime();
            return AddAsync(new Dienstzeit
            {
                FahrerId = DriverId, InitiativeId = InitiativeId, Wochentag = time.Wochentage![0], Von = time.Von, Bis = time.Bis
            }, item => item.Id);
        }

        public Task<string> TargetAddressAsync() => AddAsync(new Zieladresse
        {
            Bezeichnung = "Testklinik", Adresse = "Teststraße 5, 00000 Testort", InitiativeId = InitiativeId
        }, address => address.Id);

        // Every ride gets its own day, so drivers and vehicles never overlap.
        public CreateFahrtRequest NewRide(int? driverId = null)
            => RideAt(new DateTime(2031, 1, 1, 9, 0, 0).AddDays(Interlocked.Increment(ref lastDay)), driverId);

        // Two rides on two days in a row.
        public CreateFahrtSerieRequest NewSeries(int? driverId = null)
        {
            var ride = RideAt(new DateTime(2031, 1, 1, 9, 0, 0).AddDays(Interlocked.Add(ref lastDay, 2) - 1), driverId);
            return new CreateFahrtSerieRequest(ride.Fahrt, ride.Teilnehmer, new SerienRegelDto(SerienRegel.Taeglich, Anzahl: 2));
        }

        public async Task<string> RideAsync() => $"{(await AddRideAsync(NewRide(DriverId))).Id}";

        // The first ride of a new series.
        public async Task<string> SeriesRideAsync()
        {
            var dispatcher = await api.ClientAsync(initiativeKey == TestAccounts.InitiativeA ? TestAccounts.DisponentA : TestAccounts.DisponentB);
            using var response = await dispatcher.PostAsJsonAsync("/api/v1/ride-series", NewSeries(DriverId));
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            return $"{(await response.Content.ReadFromJsonAsync<FahrtSerieDto>())!.Fahrten[0].Id}";
        }

        // The series of a ride from that ride on, on its day, as this initiative would plan it.
        public async Task<object> SeriesEditAsync(string rideId)
        {
            var departure = await api.WithDbAsync(db => db.Fahrten.Where(ride => ride.Id == int.Parse(rideId)).Select(ride => ride.Startzeit).SingleAsync());
            var ride = RideAt(departure, DriverId);
            return new UpdateFahrtSerieRequest(ride.Fahrt, ride.Teilnehmer);
        }

        private CreateFahrtRequest RideAt(DateTime departure, int? driverId)
            => TestData.RideRequest("Testfahrt Rechte", departure,
                "Offen", driverId, VehicleId, InitiativeId);

        private int VehicleId => initiativeKey == TestAccounts.InitiativeA ? api.Data.VehicleA : api.Data.VehicleB;

        public async Task<string> RideWithoutDriverAsync() => $"{(await AddRideAsync(NewRide())).Id}";

        // One of two, because the last passenger of a ride cannot be removed.
        public async Task<string> ParticipantAsync()
        {
            var ride = NewRide(DriverId);
            return $"{(await AddRideAsync(ride with { Teilnehmer = [.. ride.Teilnehmer, .. ride.Teilnehmer] })).Teilnehmer[0].Id}";
        }

        // Only possible for the next two years. No ride of the test data is before 2030.
        public CreateMietanfrageRequest NewRentalRequest()
        {
            var day = RideTimes.LocalNow().Date.AddDays(1 + Interlocked.Increment(ref lastDay) % 700);
            return new CreateMietanfrageRequest(VehicleId, day.AddHours(9), day.AddHours(17), "Testzweck", 5, "Testmieter", null, "0000 000000", null);
        }

        public Task<string> RentalRequestAsync()
        {
            var request = NewRentalRequest();
            // None of the accounts that call the endpoints, because the number of open requests of an account is limited.
            var guest = initiativeKey == TestAccounts.InitiativeA ? TestAccounts.InaktivA : TestAccounts.GastB;
            return api.WithDbAsync(async db =>
            {
                var item = new Mietanfrage
                {
                    InitiativeId = InitiativeId, GastId = await db.Benutzer.Where(user => user.Email == guest.Email).Select(user => user.Id).SingleAsync(),
                    FahrzeugId = VehicleId, Von = request.Von, Bis = request.Bis, Zweck = request.Zweck!, Personenzahl = request.Personenzahl,
                    Mieter = request.Mieter!, Telefon = request.Telefon!, AngelegtAm = DateTime.UtcNow
                };
                db.Mietanfragen.Add(item);
                await db.SaveChangesAsync();
                return $"{item.Id}";
            });
        }

        public async Task<string> InitiativeAsync() => $"{await api.AddDeletableInitiativeAsync()}";

        public Task<string> NoticeAsync() => AddAsync(new AdminNotification
        {
            Id = Guid.NewGuid(), Title = "Testhinweis", Message = "Testtext", InitiativeId = InitiativeId
        }, notice => notice.Id);

        public Task<string> BroadcastAsync() => AddAsync(new Notification
        {
            Id = Guid.NewGuid(), Type = "GeneralInfo", Subject = "Test", Message = "Testtext", InitiativeId = InitiativeId, CreatedAt = DateTime.UtcNow, Status = "Sent", RecipientGroup = "Test"
        }, broadcast => broadcast.Id);

        public Task<string> FailedMailAsync() => AddAsync(new EmailOutbox
        {
            Id = Guid.NewGuid(), EmailType = "Info", Recipient = "test@example.invalid", Subject = "Test", TemplateName = "Test", TemplateDataJson = "{}",
            Status = "Failed", CreatedAtUtc = DateTime.UtcNow
        }, mail => mail.Id);

        public Task<string> LogEntryAsync() => AddAsync(new AuditLog
        {
            Action = "Test", EntityType = "Test", Result = "Success", TimestampUtc = DateTime.UtcNow
        }, entry => entry.Id);

        public Task<string> PageAsync() => AddAsync(new SitePage
        {
            Id = Guid.NewGuid(), Slug = $"test-{Guid.NewGuid():N}", Title = "Test", Content = "Testtext", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        }, page => page.Id);

        public Task<string> FooterLinkAsync() => AddAsync(new FooterLink
        {
            Id = Guid.NewGuid(), Label = "Testlink", LinkType = FooterLinkType.ExternalUrl, ExternalUrl = "https://example.invalid",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        }, link => link.Id);

        private Fahrzeug NewVehicle() => new()
        {
            InitiativeId = InitiativeId, Kennzeichen = $"T-{Guid.NewGuid():N}"[..10], Bezeichnung = "Testbus Rechte", Kapazitaet = 8,
            Status = "Einsatzbereit", Aktiv = true, Betriebsaufnahme = new DateTime(2026, 1, 1)
        };

        private async Task<FahrtenDto> AddRideAsync(CreateFahrtRequest ride)
        {
            var dispatcher = await api.ClientAsync(initiativeKey == TestAccounts.InitiativeA ? TestAccounts.DisponentA : TestAccounts.DisponentB);
            using var response = await dispatcher.PostAsJsonAsync("/api/v1/rides", ride);
            await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
            return (await response.Content.ReadFromJsonAsync<FahrtenDto>())!;
        }

        private Task<string> AddAsync<T>(T item, Func<T, object> id) where T : class => api.WithDbAsync(async db =>
        {
            db.Add(item);
            await db.SaveChangesAsync();
            return $"{id(item)}";
        });
    }
}
