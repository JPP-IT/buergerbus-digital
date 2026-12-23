using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.RegularExpressions;

namespace BuergerbusAPI.Services;

public sealed record DriverAssignmentTemplateContext(string DriverName, string RideDate, string RideTime, string Destination, string InitiativeName);
public sealed record SelfRegistrationTemplateContext(string DriverName, string RideDate, string RideTime, string Destination, string InitiativeName);
public sealed record TripUpdatedTemplateContext(string RecipientName, string RideDate, string RideTime, string Destination, string InitiativeName, string ChangedFieldsSummary);
public sealed record TripChangedShortNoticeTemplateContext(string RecipientName, string RideDate, string RideTime, string InitiativeName, string ChangedFieldsSummary);
public sealed record TripEndedForDriverTemplateContext(string RecipientName, string RideDate, string RideList, string InitiativeName);
public sealed record TripReopenedTemplateContext(string RecipientName, string RideDate, string RideList, string InitiativeName, string Reason);
public sealed record InvitationTemplateContext(string UserName, string ResetLink, string ExpirationDays);
public sealed record PasswordResetTemplateContext(string UserName, string ResetLink, string ExpirationMinutes, string InitiativeName, string SupportContact);
public sealed record RentalRequestReceivedTemplateContext(string RecipientName, string VehicleName, string RentalPeriod, string PersonCount, string InitiativeName);
public sealed record RentalRequestDecisionTemplateContext(string RecipientName, string VehicleName, string RentalPeriod, string InitiativeName, string DecisionMessage);
public sealed record RentalRequestCancelledTemplateContext(string RecipientName, string VehicleName, string RentalPeriod, string InitiativeName);
public sealed record RenderedEmail(string Subject, string Html, string PlainText);
public sealed record EmailTemplateDefinition(string Type, string DisplayName, string Description, string[] AllowedPlaceholders, string[] RequiredPlaceholders, EmailTemplateDto DefaultTemplate);

public sealed class EmailTemplateService(AppDbContext db, ILogger<EmailTemplateService> logger)
{
    public static readonly IReadOnlyList<EmailTemplateDefinition> Definitions =
    [
        Definition("TripDriverAssigned", "Fahrerzuweisung", "Wird bei einer neuen Fahrerzuweisung versendet.", ["DriverName", "RideDate", "RideTime", "Destination", "InitiativeName"], [], "Neue Fahrt am {{RideDate}}", "Neue Fahrt zugewiesen", "Hallo {{DriverName}},", "du bist als Fahrer eingetragen.\n\nDatum: {{RideDate}}\nUhrzeit: {{RideTime}}\nZiel: {{Destination}}", "Details findest du nach dem Login."),
        Definition("TripUpdated", "Fahrt geändert", "Informiert den zugewiesenen Fahrer über relevante Änderungen einer Fahrt.", ["RecipientName", "RideDate", "RideTime", "Destination", "InitiativeName", "ChangedFieldsSummary"], ["ChangedFieldsSummary"], "Geändert: deine Fahrt am {{RideDate}}", "Fahrt geändert", "Hallo {{RecipientName}},", "es gibt eine Änderung.\n\n{{ChangedFieldsSummary}}\n\nAktuell: {{RideDate}}, {{RideTime}}, Ziel: {{Destination}}", "Details findest du nach dem Login."),
        Definition("TripChangedShortNotice", "Kurzfristige Änderung", "Informiert den zugewiesenen Fahrer über eine Änderung in den letzten 48 Stunden vor der Fahrt, auch bei den Fahrgästen. Das Ziel steht nicht darin, weil es die Adresse eines Fahrgasts sein kann.", ["RecipientName", "RideDate", "RideTime", "InitiativeName", "ChangedFieldsSummary"], ["ChangedFieldsSummary"], "Kurzfristig geändert: deine Fahrt am {{RideDate}}", "Kurzfristige Änderung", "Hallo {{RecipientName}},", "es gibt eine kurzfristige Änderung.\n\n{{ChangedFieldsSummary}}\n\nAbfahrt: {{RideDate}}, {{RideTime}} Uhr", "Bitte sieh dir die Fahrt vor der Abfahrt nach dem Login noch einmal an."),
        Definition("TripCancelled", "Fahrt abgesagt", "Informiert den eingetragenen Fahrer, wenn eine Fahrt gelöscht oder wieder zum Entwurf wird.", ["RecipientName", "RideDate", "RideList", "InitiativeName"], ["RideList"], "Fahrt abgesagt: {{RideDate}}", "Fahrt abgesagt", "Hallo {{RecipientName}},", "du warst als Fahrer eingetragen. Abgesagt wurde:\n\n{{RideList}}", "Du musst nichts weiter tun."),
        Definition("TripDriverRemoved", "Fahrer ausgetragen", "Informiert den bisherigen Fahrer, wenn die Disposition ihn austrägt oder jemand anderen einträgt.", ["RecipientName", "RideDate", "RideList", "InitiativeName"], ["RideList"], "Nicht mehr deine Fahrt: {{RideDate}}", "Du bist nicht mehr eingetragen", "Hallo {{RecipientName}},", "du bist nicht mehr als Fahrer eingetragen für:\n\n{{RideList}}", "Bei Fragen wende dich bitte an deine Disposition."),
        Definition("TripReopened", "Fahrt wieder offen", "Informiert die Disposition, wenn eine geplante Fahrt keinen Fahrer mehr hat.", ["RecipientName", "RideDate", "RideList", "InitiativeName", "Reason"], ["RideList"], "Fahrer gesucht: {{RideDate}}", "Fahrt wieder offen", "Hallo {{RecipientName}},", "die Initiative {{InitiativeName}} braucht wieder einen Fahrer für:\n\n{{RideList}}\n\n{{Reason}}", "Details findest du nach dem Login. Dort kannst du jemanden eintragen."),
        Definition("TripSelfRegistered", "Selbstanmeldung", "Bestätigt die Anmeldung zu einer Fahrt.", ["DriverName", "RideDate", "RideTime", "Destination", "InitiativeName"], [], "Anmeldung zur Fahrt bestätigt", "Anmeldung bestätigt", "Hallo {{DriverName}},", "du hast dich erfolgreich für die Fahrt am {{RideDate}} um {{RideTime}} angemeldet.", "Details findest du nach dem Login."),
        Definition("RentalRequestReceived", "Neue Mietanfrage", "Informiert die Disposition über eine Mietanfrage eines Gasts.", ["RecipientName", "VehicleName", "RentalPeriod", "PersonCount", "InitiativeName"], [], "Neue Mietanfrage", "Neue Mietanfrage", "Hallo {{RecipientName}},", "es gibt eine neue Mietanfrage.\n\nFahrzeug: {{VehicleName}}\nZeitraum: {{RentalPeriod}}\nPersonen: {{PersonCount}}", "Zweck und Kontaktdaten findest du nach dem Login unter „Mietanfragen“. Dort kannst du die Anfrage annehmen oder ablehnen."),
        Definition("RentalRequestAccepted", "Mietanfrage angenommen", "Teilt dem Gast mit, dass seine Mietanfrage angenommen wurde.", ["RecipientName", "VehicleName", "RentalPeriod", "InitiativeName", "DecisionMessage"], ["DecisionMessage"], "Deine Mietanfrage wurde angenommen", "Mietanfrage angenommen", "Hallo {{RecipientName}},", "deine Mietanfrage wurde angenommen.\n\nFahrzeug: {{VehicleName}}\nZeitraum: {{RentalPeriod}}\n\n{{DecisionMessage}}", "Deine Mietanfragen findest du nach dem Login unter „Meine Mietanfragen“."),
        Definition("RentalRequestRejected", "Mietanfrage abgelehnt", "Teilt dem Gast mit, dass seine Mietanfrage abgelehnt wurde.", ["RecipientName", "VehicleName", "RentalPeriod", "InitiativeName", "DecisionMessage"], ["DecisionMessage"], "Deine Mietanfrage wurde abgelehnt", "Mietanfrage abgelehnt", "Hallo {{RecipientName}},", "deine Mietanfrage wurde leider abgelehnt.\n\nFahrzeug: {{VehicleName}}\nZeitraum: {{RentalPeriod}}\n\n{{DecisionMessage}}", "Du kannst jederzeit eine neue Anfrage für andere Tage stellen."),
        Definition("RentalRequestCancelled", "Vermietung entfallen", "Teilt dem Gast mit, dass seine schon angenommene Vermietung nicht mehr stattfindet.", ["RecipientName", "VehicleName", "RentalPeriod", "InitiativeName"], ["RentalPeriod"], "Deine Vermietung findet nicht statt", "Vermietung entfallen", "Hallo {{RecipientName}},", "deine Mietanfrage war angenommen, die Vermietung findet aber leider nicht mehr statt.\n\nFahrzeug: {{VehicleName}}\nZeitraum: {{RentalPeriod}}", "Bei Fragen wende dich bitte an deine Bürgerbus-Initiative. Für andere Tage kannst du jederzeit eine neue Anfrage stellen."),
        Definition("UserCreated", "Account-Einladung", "Enthält den Link zur Kontoaktivierung.", ["UserName", "ResetLink", "ExpirationDays"], ["ResetLink", "ExpirationDays"], "Dein Bürgerbus-Account wurde erstellt", "Willkommen", "Hallo {{UserName}},", "für dich wurde ein Benutzerkonto erstellt. Bitte setze innerhalb von {{ExpirationDays}} Tagen dein Passwort über diesen Link: {{ResetLink}}", "Bewahre den Link sicher auf und teile ihn nicht mit anderen."),
        Definition("PasswordReset", "Passwort zurücksetzen", "Enthält den zeitlich begrenzten Reset-Link.", ["UserName", "ResetLink", "ExpirationMinutes", "InitiativeName", "SupportContact"], ["ResetLink", "ExpirationMinutes"], "Passwort zurücksetzen", "Passwort zurücksetzen", "Hallo {{UserName}},", "du hast eine Zurücksetzung deines Passworts angefordert. Verwende dafür innerhalb von {{ExpirationMinutes}} Minuten diesen Link: {{ResetLink}}", "Falls du das nicht angefordert hast, kannst du diese E-Mail ignorieren.")
    ];

    public static IReadOnlyList<string> Types => Definitions.Select(x => x.Type).ToList();

    public static EmailTemplateDefinition GetDefinition(string type) => Definitions.FirstOrDefault(x => x.Type == type) ?? throw new InvalidOperationException("Unbekannter Template-Typ.");

    public async Task<EmailTemplateDto> GetAsync(string type, CancellationToken ct = default)
    {
        var saved = await db.EmailTemplates.AsNoTracking().SingleOrDefaultAsync(x => x.TemplateType == type, ct);
        return saved is null ? Default(type) : Dto(saved);
    }

    public async Task<RenderedEmail> RenderAsync(string type, object context, CancellationToken ct = default)
    {
        var values = Values(context);
        var template = await GetAsync(type, ct);
        try
        {
            return Render(template, values);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Template {Type} konnte nicht gerendert werden; Standard wird verwendet.", type);
            return Render(Default(type), values);
        }
    }

    public static EmailTemplateDto Default(string type) => GetDefinition(type).DefaultTemplate;

    public static object SampleContext(string type) => type switch
    {
        "TripDriverAssigned" => new DriverAssignmentTemplateContext("Max Mustermann", "17.07.2026", "13:30", "Musterstadt", "Bürgerbus Musterstadt"),
        "TripUpdated" => new TripUpdatedTemplateContext("Max Mustermann", "17.07.2026", "13:30", "Musterstadt", "Bürgerbus Musterstadt", "Datum: 16.07.2026 → 17.07.2026\nStartzeit: 12:30 → 13:30"),
        "TripChangedShortNotice" => new TripChangedShortNoticeTemplateContext("Max Mustermann", "17.07.2026", "13:30", "Bürgerbus Musterstadt", "Startzeit: 12:30 → 13:30\n1 Fahrgast ist dazugekommen"),
        "TripCancelled" or "TripDriverRemoved" => new TripEndedForDriverTemplateContext("Max Mustermann", "17.07.2026 und 24.07.2026", "17.07.2026, 13:30 Uhr\n24.07.2026, 13:30 Uhr", "Bürgerbus Musterstadt"),
        "TripReopened" => new TripReopenedTemplateContext("Max Mustermann", "17.07.2026", "17.07.2026, 13:30 Uhr", "Bürgerbus Musterstadt", "Der Fahrer hat sich abgemeldet."),
        "TripSelfRegistered" => new SelfRegistrationTemplateContext("Max Mustermann", "17.07.2026", "13:30", "Musterstadt", "Bürgerbus Musterstadt"),
        "RentalRequestReceived" => new RentalRequestReceivedTemplateContext("Max Mustermann", "Bürgerbus 1 (MU-ST 100)", "am 17.07.2026 von 09:00 bis 17:00 Uhr", "8", "Bürgerbus Musterstadt"),
        "RentalRequestAccepted" or "RentalRequestRejected" => new RentalRequestDecisionTemplateContext("Max Mustermann", "Bürgerbus 1 (MU-ST 100)", "am 17.07.2026 von 09:00 bis 17:00 Uhr", "Bürgerbus Musterstadt", "Nachricht der Disposition: Bitte melde dich vorher telefonisch."),
        "RentalRequestCancelled" => new RentalRequestCancelledTemplateContext("Max Mustermann", "Bürgerbus 1 (MU-ST 100)", "am 17.07.2026 von 09:00 bis 17:00 Uhr", "Bürgerbus Musterstadt"),
        "UserCreated" => new InvitationTemplateContext("Max Mustermann", PasswordResetTokenHelper.BuildInvitationLink("https://example.invalid", "test-token"), PasswordResetTokenHelper.InvitationLifetimeDays.ToString()),
        "PasswordReset" => new PasswordResetTemplateContext("Max Mustermann", PasswordResetTokenHelper.BuildResetLink("https://example.invalid", "test-token"), PasswordResetTokenHelper.ResetLifetimeMinutes.ToString(), "Bürgerbus Musterstadt", "Bürgerbus-Team"),
        _ => throw new InvalidOperationException("Unbekannter Template-Typ.")
    };

    private static EmailTemplateDefinition Definition(string type, string displayName, string description, string[] allowed, string[] required, string subject, string heading, string intro, string body, string closing) =>
        new(type, displayName, description, allowed, required, new EmailTemplateDto(0, type, subject, heading, intro, body, closing, "Ihr Bürgerbus-Team", "Diese Nachricht wurde automatisch erstellt.", DateTime.MinValue));

    private static RenderedEmail Render(EmailTemplateDto template, Dictionary<string, string> values)
    {
        string Replace(string value) => Regex.Replace(value, @"\{\{\s*([^} ]+)\s*\}\}", match => values.TryGetValue(match.Groups[1].Value, out var replacement) ? replacement : match.Value);
        var subject = Replace(template.Subject);
        var text = string.Join("\n\n", new[] { Replace(template.Heading), Replace(template.Intro), Replace(template.Body), Replace(template.Closing), Replace(template.Signature), Replace(template.Footer) }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var link = values.TryGetValue("ResetLink", out var resetLink) ? WebUtility.HtmlEncode(resetLink) : null;
        string Paragraph(string value)
        {
            var content = WebUtility.HtmlEncode(Replace(value)).Replace("\n", "<br />");
            // The full address stays visible, so the plain-text part keeps it and it can be copied.
            return $"<p>{(link is null ? content : content.Replace(link, $"<a href='{link}'>{link}</a>"))}</p>";
        }
        var html = $"<div style='font-family:Arial,sans-serif;line-height:1.6;color:#0f172a'><h2>{WebUtility.HtmlEncode(Replace(template.Heading))}</h2>{string.Join("", new[] { template.Intro, template.Body, template.Closing, template.Signature, template.Footer }.Where(value => !string.IsNullOrWhiteSpace(value)).Select(Paragraph))}</div>";
        return new RenderedEmail(subject, html, text);
    }

    private static Dictionary<string, string> Values(object context) => context switch
    {
        DriverAssignmentTemplateContext item => new() { ["DriverName"] = item.DriverName, ["RideDate"] = item.RideDate, ["RideTime"] = item.RideTime, ["Destination"] = item.Destination, ["InitiativeName"] = item.InitiativeName },
        SelfRegistrationTemplateContext item => new() { ["DriverName"] = item.DriverName, ["RideDate"] = item.RideDate, ["RideTime"] = item.RideTime, ["Destination"] = item.Destination, ["InitiativeName"] = item.InitiativeName },
        TripUpdatedTemplateContext item => new() { ["RecipientName"] = item.RecipientName, ["RideDate"] = item.RideDate, ["RideTime"] = item.RideTime, ["Destination"] = item.Destination, ["InitiativeName"] = item.InitiativeName, ["ChangedFieldsSummary"] = item.ChangedFieldsSummary },
        TripChangedShortNoticeTemplateContext item => new() { ["RecipientName"] = item.RecipientName, ["RideDate"] = item.RideDate, ["RideTime"] = item.RideTime, ["InitiativeName"] = item.InitiativeName, ["ChangedFieldsSummary"] = item.ChangedFieldsSummary },
        TripEndedForDriverTemplateContext item => new() { ["RecipientName"] = item.RecipientName, ["RideDate"] = item.RideDate, ["RideList"] = item.RideList, ["InitiativeName"] = item.InitiativeName },
        TripReopenedTemplateContext item => new() { ["RecipientName"] = item.RecipientName, ["RideDate"] = item.RideDate, ["RideList"] = item.RideList, ["InitiativeName"] = item.InitiativeName, ["Reason"] = item.Reason },
        RentalRequestReceivedTemplateContext item => new() { ["RecipientName"] = item.RecipientName, ["VehicleName"] = item.VehicleName, ["RentalPeriod"] = item.RentalPeriod, ["PersonCount"] = item.PersonCount, ["InitiativeName"] = item.InitiativeName },
        RentalRequestDecisionTemplateContext item => new() { ["RecipientName"] = item.RecipientName, ["VehicleName"] = item.VehicleName, ["RentalPeriod"] = item.RentalPeriod, ["InitiativeName"] = item.InitiativeName, ["DecisionMessage"] = item.DecisionMessage },
        RentalRequestCancelledTemplateContext item => new() { ["RecipientName"] = item.RecipientName, ["VehicleName"] = item.VehicleName, ["RentalPeriod"] = item.RentalPeriod, ["InitiativeName"] = item.InitiativeName },
        InvitationTemplateContext item => new() { ["UserName"] = item.UserName, ["ResetLink"] = item.ResetLink, ["ExpirationDays"] = item.ExpirationDays },
        PasswordResetTemplateContext item => new() { ["UserName"] = item.UserName, ["ResetLink"] = item.ResetLink, ["ExpirationMinutes"] = item.ExpirationMinutes, ["InitiativeName"] = item.InitiativeName, ["SupportContact"] = item.SupportContact },
        _ => throw new InvalidOperationException("Ungültiger Template-Kontext.")
    };

    private static EmailTemplateDto Dto(Models.EmailTemplate item) => new(item.Id, item.TemplateType, item.Subject, item.Heading, item.Intro, item.Body, item.Closing, item.Signature, item.Footer, item.UpdatedAtUtc);
}
