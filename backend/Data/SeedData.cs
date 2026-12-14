using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
/// <summary>
/// Initialisiert die Datenbank beim Anwendungsstart.
/// Führt Migrationen aus und erstellt Standarddaten wie Rollen,
/// Initiativen und den initialen Administrator.
/// </summary>
namespace BuergerbusAPI.Data;

public static class SeedData
{
    public static async Task InitializeAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();

        var logger = scope.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("SeedAdminUser");

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<Benutzer>>();

        var maxAttempts = 10;
        if (int.TryParse(Environment.GetEnvironmentVariable("DB_SEED_MAX_ATTEMPTS"), out var configuredAttempts)
            && configuredAttempts > 0)
        {
            maxAttempts = configuredAttempts;
        }

        var delayMs = 1000;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync();
                break;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                logger.LogWarning(
                    ex,
                    "DB noch nicht bereit (Attempt {Attempt}/{MaxAttempts}). Retry in {DelayMs}ms...",
                    attempt,
                    maxAttempts,
                    delayMs
                );

                await Task.Delay(delayMs);
                delayMs = Math.Min(delayMs * 2, 10_000);
            }
        }

        var email = Environment.GetEnvironmentVariable("SEED_ADMIN_EMAIL")
                    ?? "admin@example.com";

        var password = Environment.GetEnvironmentVariable("SEED_ADMIN_PASSWORD")
                       ?? "Admin123!";

        var initiativeName = Environment.GetEnvironmentVariable("SEED_INITIATIVE_NAME")
                             ?? "Default";

        var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
        ValidateProductionSeedConfiguration(env, email, password, initiativeName);

        var now = DateTime.UtcNow;

        var requiredRoleNames = new[] { "Admin", "Disponent", "Fahrer", "Gast" };
        var existingRoles = await db.Rollen.ToListAsync();

        foreach (var roleName in requiredRoleNames)
        {
            if (existingRoles.Any(r => string.Equals(r.Rollenname, roleName, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var newRole = new Rollen { Rollenname = roleName };
            db.Rollen.Add(newRole);
            existingRoles.Add(newRole);

            logger.LogInformation("Seed-Rolle {RoleName} wurde erstellt.", roleName);
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync();
        }

        await SeedPagesAndFooterAsync(db, now, logger);

        var adminRole = existingRoles.FirstOrDefault(r =>
            string.Equals(r.Rollenname, "Admin", StringComparison.OrdinalIgnoreCase));

        if (adminRole is null)
        {
            adminRole = new Rollen { Rollenname = "Admin" };
            db.Rollen.Add(adminRole);
            await db.SaveChangesAsync();

            logger.LogInformation("Seed-Rolle {RoleName} wurde erstellt.", adminRole.Rollenname);
        }

        var initiative = await db.Initiativen.FirstOrDefaultAsync();
        if (initiative is null)
        {
            initiative = new Initiativen
            {
                Name = initiativeName,
                AngelegtAm = DateTime.UtcNow,
            };

            db.Initiativen.Add(initiative);
            await db.SaveChangesAsync();
        }

        // Only an installation without an admin gets one here. Otherwise every start would
        // return rights that an admin has taken away, or an account that was deleted.
        // Somebody who is only invited cannot log in yet and does not count (see UserMapper.IsInvited).
        var hasAdmin = await db.Benutzer.AnyAsync(u => u.Aktiv && (u.AktiviertAm != null || u.PasswortHash != "")
            && u.BenutzerRollen.Any(br => br.RolleId == adminRole.Id));
        if (hasAdmin)
        {
            logger.LogInformation("Seed: Ein aktiver Admin ist vorhanden. SEED_ADMIN_EMAIL und SEED_ADMIN_PASSWORD ändern nichts mehr.");
            return;
        }

        var audit = scope.ServiceProvider.GetRequiredService<AuditService>();
        var user = await db.Benutzer
            .Include(u => u.BenutzerRollen)
                .ThenInclude(br => br.Rolle)
            .FirstOrDefaultAsync(u => u.Email == email);

        if (user is { Aktiv: false })
        {
            logger.LogWarning("Seed: Es gibt keinen aktiven Admin, und das Konto aus SEED_ADMIN_EMAIL ist deaktiviert. Für einen neuen Admin eine andere Adresse eintragen.");
            return;
        }

        // The account or the role is stored only together with its log entry.
        await using var transaction = await db.Database.BeginTransactionAsync();

        if (user is null)
        {
            user = new Benutzer
            {
                Nutzername = email,
                Email = email,
                InitiativeId = initiative.Id,
                PasswortHash = "",
                Aktiv = true,
                AngelegtAm = DateTime.UtcNow,
                AktiviertAm = DateTime.UtcNow,
                AktiveRolle = adminRole.Rollenname,
                BenutzerRollen = [new BenutzerRolle { Rolle = adminRole }]
            };

            user.PasswortHash = passwordHasher.HashPassword(user, password);

            db.Benutzer.Add(user);
            await db.SaveChangesAsync();
            await audit.WriteAsync("Created", "User", "Success", entityId: user.Id.ToString(), initiativeId: user.InitiativeId,
                metadata: new { username = user.Nutzername, role = adminRole.Rollenname });

            logger.LogInformation(
                "Seed-Admin-Benutzer {Email} wurde erstellt (InitiativeId={InitiativeId}).",
                email,
                user.InitiativeId
            );
        }
        else if (user.BenutzerRollen.All(br => br.RolleId != adminRole.Id))
        {
            var previousRoles = user.BenutzerRollen.Select(br => br.Rolle!.Rollenname).Order().ToList();
            user.BenutzerRollen.Add(new BenutzerRolle { Rolle = adminRole });
            user.AktiveRolle = adminRole.Rollenname;
            user.AuthVersion++;
            await db.SaveChangesAsync();
            await audit.WriteAsync("RolesChanged", "User", "Success", entityId: user.Id.ToString(), initiativeId: user.InitiativeId,
                metadata: new { username = user.Nutzername, previousRoles, roles = previousRoles.Append(adminRole.Rollenname).Order() });

            logger.LogInformation(
                "Seed: Benutzer {Email} wurde Rolle {RoleName} zugeordnet.",
                user.Email,
                adminRole.Rollenname
            );
        }

        await transaction.CommitAsync();
    }

    private static async Task SeedPagesAndFooterAsync(AppDbContext db, DateTime now, ILogger logger)
    {
        var standardPages = new[]
        {
            new { Slug = "impressum", Title = "Impressum", Content = "Angaben gemäß § 5 TMG.", SortOrder = 1 },
            new { Slug = "datenschutz", Title = "Datenschutz", Content = "Hinweise zum Datenschutz.", SortOrder = 2 },
            new { Slug = "kontakt", Title = "Kontakt", Content = "Kontaktdaten und Ansprechpartner.", SortOrder = 3 },
        };

        var pagesBySlug = await db.SitePages.ToDictionaryAsync(page => page.Slug, StringComparer.OrdinalIgnoreCase);

        foreach (var pageData in standardPages)
        {
            if (pagesBySlug.ContainsKey(pageData.Slug))
            {
                continue;
            }

            var page = new SitePage
            {
                Id = Guid.NewGuid(),
                Slug = pageData.Slug,
                Title = pageData.Title,
                Content = pageData.Content,
                IsPublished = true,
                ShowInFooter = true,
                FooterSortOrder = pageData.SortOrder,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.SitePages.Add(page);
            pagesBySlug[page.Slug] = page;
            logger.LogInformation("Seed-Seite {Slug} wurde erstellt.", page.Slug);
        }

        await db.SaveChangesAsync();

        var footerSeeds = new[]
        {
            (Label: "Impressum", Slug: "impressum", SortOrder: 1),
            (Label: "Datenschutz", Slug: "datenschutz", SortOrder: 2),
            (Label: "Kontakt", Slug: "kontakt", SortOrder: 3),
        };

        foreach (var footerSeed in footerSeeds)
        {
            if (!pagesBySlug.TryGetValue(footerSeed.Slug, out var page))
            {
                continue;
            }

            var exists = await db.FooterLinks.AnyAsync(link => link.SitePageId == page.Id);
            if (exists)
            {
                continue;
            }

            db.FooterLinks.Add(new FooterLink
            {
                Id = Guid.NewGuid(),
                Label = footerSeed.Label,
                LinkType = FooterLinkType.InternalPage,
                SitePageId = page.Id,
                ExternalUrl = null,
                SortOrder = footerSeed.SortOrder,
                IsActive = true,
                OpenInNewTab = false,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await db.SaveChangesAsync();
    }

    private static void ValidateProductionSeedConfiguration(
        IWebHostEnvironment env,
        string seedAdminEmail,
        string seedAdminPassword,
        string seedInitiativeName)
    {
        if (!env.IsProduction())
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(seedAdminEmail)
            || string.IsNullOrWhiteSpace(seedAdminPassword)
            || string.Equals(seedAdminPassword, "Admin123!", StringComparison.Ordinal)
            || ContainsChangeMe(seedAdminEmail)
            || ContainsChangeMe(seedAdminPassword)
            || ContainsChangeMe(seedInitiativeName))
        {
            throw new SeedConfigurationException(
                "Production requires real SEED_ADMIN_EMAIL, SEED_ADMIN_PASSWORD and SEED_INITIATIVE_NAME values."
            );
        }
    }

    private static bool ContainsChangeMe(string? value)
    {
        return value?.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase) == true;
    }
}

public sealed class SeedConfigurationException : InvalidOperationException
{
    public SeedConfigurationException(string message)
        : base(message)
    {
    }
}
