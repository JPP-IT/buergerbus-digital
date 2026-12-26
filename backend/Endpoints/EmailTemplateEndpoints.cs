using BuergerbusAPI.Data;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace BuergerbusAPI.Endpoints;

public static class EmailTemplateEndpoints
{
    public static IEndpointRouteBuilder MapEmailTemplateEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/admin/email/templates", async (EmailTemplateService templates, CancellationToken ct) =>
        {
            var items = new List<EmailTemplateAdminDto>();
            foreach (var definition in EmailTemplateService.Definitions)
            {
                var template = await templates.GetAsync(definition.Type, ct);
                items.Add(ToAdminDto(template, definition));
            }
            return Results.Ok(items);
        }).RequireAuthorization("AdminOnly");

        app.MapPut("/api/v1/admin/email/templates/{type}", async (string type, EmailTemplateDto request, HttpContext context, AppDbContext db, AuditService audit, CancellationToken ct) =>
        {
            EmailTemplateDefinition definition;
            try { definition = EmailTemplateService.GetDefinition(type); }
            catch (InvalidOperationException) { return Results.BadRequest("Unbekannter Template-Typ."); }
            var item = await db.EmailTemplates.SingleOrDefaultAsync(x => x.TemplateType == type, ct) ?? new EmailTemplate { TemplateType = type };
            if (RejectLength(request, item) is { } tooLong) return Results.BadRequest(tooLong);
            if (!Valid(request, definition, out var error)) return Results.BadRequest(error);
            if (!int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Results.Forbid();

            if (item.Id == 0) db.EmailTemplates.Add(item);
            Apply(item, request); item.UpdatedAtUtc = DateTime.UtcNow; item.UpdatedByUserId = userId;
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("EMAIL_TEMPLATE_UPDATED", "EmailTemplate", "success", userId, item.Id.ToString(), metadata: new { TemplateType = type });
            return Results.Ok(ToAdminDto(ToDto(item), definition));
        }).RequireAuthorization("AdminOnly");

        app.MapPost("/api/v1/admin/email/templates/{type}/reset", async (string type, HttpContext context, AppDbContext db, AuditService audit, CancellationToken ct) =>
        {
            try { _ = EmailTemplateService.GetDefinition(type); }
            catch (InvalidOperationException) { return Results.NotFound(); }
            var item = await db.EmailTemplates.SingleOrDefaultAsync(x => x.TemplateType == type, ct);
            if (item is not null) { db.EmailTemplates.Remove(item); await db.SaveChangesAsync(ct); }
            var userId = int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (int?)null;
            await audit.WriteAsync("EMAIL_TEMPLATE_RESET", "EmailTemplate", "success", userId, metadata: new { TemplateType = type });
            return Results.NoContent();
        }).RequireAuthorization("AdminOnly");

        app.MapPost("/api/v1/admin/email/templates/{type}/preview", async (string type, [FromBody] EmailTemplateDto? draft, AppDbContext db, EmailTemplateService templates, CancellationToken ct) =>
        {
            try
            {
                if (await RejectDraftAsync(db, type, draft, ct) is { } error) return Results.BadRequest(error);
                var rendered = await RenderSampleAsync(templates, type, draft, ct);
                return Results.Ok(new { rendered.Subject, rendered.Html, rendered.PlainText });
            }
            catch (InvalidOperationException) { return Results.NotFound(); }
        }).RequireAuthorization("AdminOnly");

        app.MapPost("/api/v1/admin/email/templates/{type}/test-send", async (string type, TestMailRequest request, HttpContext context, AppDbContext db, EmailTemplateService templates, EmailOutboxService outbox, AuditService audit, CancellationToken ct) =>
        {
            var email = request.Email?.Trim() ?? "";
            if (InputRules.RejectEmail(email) is { } refusal) return Results.BadRequest(refusal);
            try
            {
                if (await RejectDraftAsync(db, type, request.Template, ct) is { } error) return Results.BadRequest(error);
                var rendered = await RenderSampleAsync(templates, type, request.Template, ct);
                var delivery = await outbox.EnqueueAsync($"Test:{type}", email, null, rendered.Subject, rendered.Html, isUrgent: true, ct: ct);
                var userId = int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (int?)null;
                await audit.WriteAsync("EMAIL_TEMPLATE_TEST_SENT", "EmailTemplate", "success", userId, delivery.Id.ToString(), metadata: new { TemplateType = type, TestDeliveryId = delivery.Id });
                return Results.Ok(new { delivery.Id });
            }
            catch (InvalidOperationException) { return Results.NotFound(); }
        }).RequireAuthorization("AdminOnly");

        return app;
    }

    // The preview and the test mail show what is in the form, so a change can be checked before it goes out in real mails.
    private static async Task<RenderedEmail> RenderSampleAsync(EmailTemplateService templates, string type, EmailTemplateDto? draft, CancellationToken ct)
        => draft is null ? await templates.RenderAsync(type, EmailTemplateService.SampleContext(type), ct) : EmailTemplateService.RenderDraft(type, draft);

    private static async Task<string?> RejectDraftAsync(AppDbContext db, string type, EmailTemplateDto? draft, CancellationToken ct)
    {
        var definition = EmailTemplateService.GetDefinition(type);
        if (draft is null) return null;
        var stored = await db.EmailTemplates.AsNoTracking().SingleOrDefaultAsync(x => x.TemplateType == type, ct) ?? new EmailTemplate { TemplateType = type };
        return RejectLength(draft, stored) ?? (Valid(draft, definition, out var error) ? null : error);
    }

    private static string? RejectLength(EmailTemplateDto item, EmailTemplate stored)
        => InputRules.RejectLength("Betreff", item.Subject, InputRules.SubjectLength, stored.Subject)
            ?? InputRules.RejectLength("Überschrift", item.Heading, InputRules.MessageLength, stored.Heading)
            ?? InputRules.RejectLength("Einleitung", item.Intro, InputRules.MessageLength, stored.Intro)
            ?? InputRules.RejectLength("Haupttext", item.Body, InputRules.MessageLength, stored.Body)
            ?? InputRules.RejectLength("Abschluss", item.Closing, InputRules.MessageLength, stored.Closing)
            ?? InputRules.RejectLength("Signatur", item.Signature, InputRules.MessageLength, stored.Signature)
            ?? InputRules.RejectLength("Fußzeile", item.Footer, InputRules.MessageLength, stored.Footer);

    private static bool Valid(EmailTemplateDto item, EmailTemplateDefinition definition, out string error)
    {
        error = string.Empty;
        if (new[] { item.Subject, item.Heading, item.Intro, item.Body, item.Signature, item.Footer }.Any(string.IsNullOrWhiteSpace)) { error = "Pflichtfelder dürfen nicht leer sein."; return false; }
        var placeholders = EmailTemplateService.PlaceholdersIn(item.Subject, item.Heading, item.Intro, item.Body, item.Closing, item.Signature, item.Footer);
        if (placeholders.Any(name => !definition.AllowedPlaceholders.Contains(name))) { error = "Unbekannter Platzhalter."; return false; }
        if (definition.RequiredPlaceholders.Any(name => !placeholders.Contains(name))) { error = $"Erforderlicher Platzhalter fehlt: {string.Join(", ", definition.RequiredPlaceholders.Where(name => !placeholders.Contains(name)).Select(name => $"{{{{{name}}}}}"))}."; return false; }
        // These are long. Anywhere else they would be cut off or missing.
        if (definition.Type is EmailTemplateService.NewsBundle or EmailTemplateService.DailyOverview && definition.RequiredPlaceholders[0] is var name && !EmailTemplateService.PlaceholdersIn(item.Body).Contains(name)) { error = $"{{{{{name}}}}} muss im Haupttext stehen."; return false; }
        return true;
    }

    private static void Apply(EmailTemplate target, EmailTemplateDto source) { target.Subject = source.Subject.Trim(); target.Heading = source.Heading.Trim(); target.Intro = source.Intro.Trim(); target.Body = source.Body.Trim(); target.Closing = source.Closing?.Trim() ?? ""; target.Signature = source.Signature.Trim(); target.Footer = source.Footer.Trim(); }
    private static EmailTemplateDto ToDto(EmailTemplate item) => new(item.Id, item.TemplateType, item.Subject, item.Heading, item.Intro, item.Body, item.Closing, item.Signature, item.Footer, item.UpdatedAtUtc);
    private static EmailTemplateAdminDto ToAdminDto(EmailTemplateDto item, EmailTemplateDefinition definition) => new(item.Id, item.TemplateType, definition.DisplayName, definition.Description, definition.AllowedPlaceholders, definition.RequiredPlaceholders, item.Subject, item.Heading, item.Intro, item.Body, item.Closing, item.Signature, item.Footer, item.UpdatedAtUtc);
}
