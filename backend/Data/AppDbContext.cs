using Microsoft.EntityFrameworkCore;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
/// <summary>
/// Zentraler Entity Framework Core Datenbankkontext.
/// Enthält alle DbSet-Definitionen und konfiguriert Beziehungen,
/// Schlüssel und Einschränkungen zwischen den Datenbanktabellen.
/// </summary>
namespace BuergerbusAPI.Data
{
    public partial class AppDbContext : DbContext
    {
        private readonly InitiativeScope? initiativeScope;

        // Ohne initiativeScope (EF-Werkzeuge) gilt keine Grenze je Initiative.
        public AppDbContext(DbContextOptions<AppDbContext> options, InitiativeScope? initiativeScope = null)
            : base(options)
        {
            this.initiativeScope = initiativeScope;
        }

        // Benutzer & Rechte
        public DbSet<Benutzer> Benutzer { get; set; }
        public DbSet<Rollen> Rollen { get; set; }
        public DbSet<BenutzerRolle> BenutzerRollen { get; set; }
        public DbSet<PasswordResetToken> PasswordResetTokens { get; set; }
        public DbSet<RefreshSession> RefreshSessions { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<NotificationRecipient> NotificationRecipients { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<AdminNotification> AdminNotifications { get; set; }
        public DbSet<SystemSettings> SystemSettings { get; set; }
        public DbSet<EmailOutbox> EmailOutbox { get; set; }
        public DbSet<EmailTemplate> EmailTemplates { get; set; }
        public DbSet<WaitingNews> WaitingNews { get; set; }

        // Fahrten-System
        public DbSet<Fahrten> Fahrten { get; set; }
        public DbSet<FahrtTeilnehmer> FahrtTeilnehmer { get; set; }
        public DbSet<Teilstrecke> Teilstrecken { get; set; }
        public DbSet<FahrtSerie> FahrtSerien { get; set; }
        public DbSet<Mietanfrage> Mietanfragen { get; set; }

        // Fahrer
        public DbSet<Fahrer> Fahrer { get; set; }
        public DbSet<Abwesenheit> Abwesenheiten { get; set; }
        public DbSet<Dienstzeit> Dienstzeiten { get; set; }

        // Fahrzeuge
        public DbSet<Fahrzeug> Fahrzeuge { get; set; }
        public DbSet<Wartungen> Wartungen { get; set; }
        public DbSet<Schaden> Schaeden { get; set; }
        public DbSet<Sperrzeit> Sperrzeiten { get; set; }

        // Fahrgäste
        public DbSet<Fahrgast> Fahrgaeste { get; set; }

        // Wiederverwendbare Zieladressen
        public DbSet<Zieladresse> Zieladressen { get; set; }

        // Initiative (Mandanten / Landkreise)
        public DbSet<Initiativen> Initiativen { get; set; }

        // Öffentliche Seiten und Footer
        public DbSet<SitePage> SitePages { get; set; }
        public DbSet<FooterLink> FooterLinks { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Benutzer <-> Rollen (n:m)

            modelBuilder.Entity<BenutzerRolle>()
                .HasKey(br => new { br.BenutzerId, br.RolleId });

            modelBuilder.Entity<BenutzerRolle>()
                .HasOne(br => br.Benutzer)
                .WithMany(b => b.BenutzerRollen)
                .HasForeignKey(br => br.BenutzerId);

            modelBuilder.Entity<BenutzerRolle>()
                .HasOne(br => br.Rolle)
                .WithMany(r => r.BenutzerRollen)
                .HasForeignKey(br => br.RolleId);

            // Benutzer <-> Fahrer (1:1)

            modelBuilder.Entity<Fahrer>()
                .HasOne(f => f.Benutzer)
                .WithOne(b => b.Fahrer)
                .HasForeignKey<Fahrer>(f => f.BenutzerId);

            // Fahrer -> Fahrten (1:n)

            modelBuilder.Entity<Fahrten>()
                .HasOne(f => f.Fahrer)
                .WithMany(f => f.Fahrten)
                .HasForeignKey(f => f.FahrerId)
                .OnDelete(DeleteBehavior.SetNull);

            // Fahrer -> Abwesenheiten (1:n). They go with the driver.

            modelBuilder.Entity<Abwesenheit>(entity =>
            {
                entity.Property(a => a.Art).HasConversion<string>().HasMaxLength(20);
                entity.HasOne(a => a.Fahrer).WithMany(f => f.Abwesenheiten).HasForeignKey(a => a.FahrerId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(a => a.Initiative).WithMany().HasForeignKey(a => a.InitiativeId);
            });

            // Fahrer -> Dienstzeiten (1:n). They go with the driver as well.

            modelBuilder.Entity<Dienstzeit>(entity =>
            {
                entity.HasOne(d => d.Fahrer).WithMany(f => f.Dienstzeiten).HasForeignKey(d => d.FahrerId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(d => d.Initiative).WithMany().HasForeignKey(d => d.InitiativeId);
            });

            // Fahrzeug -> Fahrten (1:n)

            modelBuilder.Entity<Fahrten>()
                .HasOne(f => f.Fahrzeug)
                .WithMany(fz => fz.Fahrten)
                .HasForeignKey(f => f.FahrzeugId)
                .OnDelete(DeleteBehavior.SetNull);


            // Fahrt -> Benutzer (1:1)
            modelBuilder.Entity<Fahrten>()
                .HasOne(f => f.AngelegtVonUser)
                .WithMany(b => b.AngelegteFahrten)
                .HasForeignKey(f => f.AngelegtVonUserId);

            // The ride stays when the account of whoever changed it last is deleted.
            modelBuilder.Entity<Fahrten>()
                .HasOne<Benutzer>()
                .WithMany()
                .HasForeignKey(f => f.GeaendertVonUserId)
                .OnDelete(DeleteBehavior.SetNull);
                 

            // Fahrzeug -> Wartungen (1:n)

            modelBuilder.Entity<Wartungen>()
                .HasOne(w => w.Fahrzeug)
                .WithMany(f => f.Wartungen)
                .HasForeignKey(w => w.FahrzeugId);

            // Fahrzeug -> Schäden (1:n)

            modelBuilder.Entity<Schaden>()
                .HasOne(s => s.Fahrzeug)
                .WithMany(f => f.Schaeden)
                .HasForeignKey(s => s.FahrzeugId);

            // Fahrzeug -> Sperrzeiten (1:n), F19. They go with the vehicle.

            modelBuilder.Entity<Sperrzeit>(entity =>
            {
                entity.ToTable("Sperrzeiten");
                entity.Property(item => item.Grund).HasMaxLength(Sperrzeit.MaxGrundLength);
                entity.HasIndex(item => new { item.FahrzeugId, item.Von });
                entity.HasOne(item => item.Fahrzeug).WithMany().HasForeignKey(item => item.FahrzeugId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(item => item.Initiative).WithMany().HasForeignKey(item => item.InitiativeId);
            });

            // Fahrt -> Teilstrecke (1:n)

            modelBuilder.Entity<Teilstrecke>()
                .HasOne(t => t.Fahrt)
                .WithMany(f => f.Teilstrecken)
                .HasForeignKey(t => t.FahrtId);

            // Fahrt -> FahrtTeilnehmer (1:n)

            modelBuilder.Entity<FahrtTeilnehmer>()
                .HasOne(tp => tp.Fahrt)
                .WithMany(f => f.Teilnehmer)
                .HasForeignKey(tp => tp.FahrtId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<FahrtTeilnehmer>()
                .Property(tp => tp.Hilfsmittel)
                .HasMaxLength(200);

            modelBuilder.Entity<FahrtTeilnehmer>()
                .Property(tp => tp.Hinweise)
                .HasMaxLength(Fahrgast.MaxHinweiseLength);

            modelBuilder.Entity<Fahrgast>()
                .Property(fg => fg.Hinweise)
                .HasMaxLength(Fahrgast.MaxHinweiseLength);

            // FahrtTeilnehmer -> Teilstrecke (1:n)

            modelBuilder.Entity<Teilstrecke>()
                .HasOne(t => t.FahrtTeilnehmer)
                .WithMany(tp => tp.Teilstrecken)
                .HasForeignKey(t => t.FahrtTeilnehmerId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Teilstrecke>()
                .Property(t => t.Art)
                .HasConversion<string>()
                .HasMaxLength(20);

            // Fahrgast -> Teilstrecke (1:n)

            modelBuilder.Entity<Teilstrecke>()
                .HasOne(t => t.Fahrgast)
                .WithMany(f => f.Teilstrecken)
                .HasForeignKey(t => t.FahrgastId)
                .OnDelete(DeleteBehavior.SetNull);

            // Initiative -> Benutzer (1:n)

            modelBuilder.Entity<Benutzer>()
                .HasOne(b => b.Initiative)
                .WithMany(i => i.Benutzer)
                .HasForeignKey(b => b.InitiativeId);

            modelBuilder.Entity<PasswordResetToken>()
                .HasOne(t => t.Benutzer)
                .WithMany(b => b.PasswordResetTokens)
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PasswordResetToken>()
                .HasIndex(t => t.TokenHash)
                .IsUnique();

            modelBuilder.Entity<RefreshSession>(entity =>
            {
                entity.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
                entity.Property(x => x.RevokedReason).HasMaxLength(100);
                entity.HasIndex(x => x.TokenHash).IsUnique(); entity.HasIndex(x => x.UserId); entity.HasIndex(x => x.ExpiresAtUtc); entity.HasIndex(x => x.FamilyId);
                entity.HasOne(x => x.Benutzer).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Notification>()
                .HasMany(n => n.Recipients)
                .WithOne(r => r.Notification)
                .HasForeignKey(r => r.NotificationId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Notification>()
                .HasIndex(n => n.CreatedAt);

            modelBuilder.Entity<Notification>()
                .HasIndex(n => new { n.InitiativeId, n.CreatedAt });

            modelBuilder.Entity<NotificationRecipient>()
                .HasIndex(r => new { r.NotificationId, r.UserId })
                .IsUnique();

            modelBuilder.Entity<NotificationRecipient>()
                .HasIndex(r => r.UserId);

            modelBuilder.Entity<AuditLog>()
                .ToTable("AuditLogs");

            modelBuilder.Entity<AuditLog>()
                .Property(log => log.Action)
                .HasMaxLength(100);

            modelBuilder.Entity<AuditLog>()
                .Property(log => log.EntityType)
                .HasMaxLength(100);

            modelBuilder.Entity<AuditLog>()
                .Property(log => log.EntityId)
                .HasMaxLength(100);

            modelBuilder.Entity<AuditLog>()
                .Property(log => log.Result)
                .HasMaxLength(50);

            modelBuilder.Entity<AuditLog>()
                .Property(log => log.CorrelationId)
                .HasMaxLength(100);

            modelBuilder.Entity<AuditLog>()
                .HasOne<Benutzer>()
                .WithMany()
                .HasForeignKey(log => log.UserId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<AuditLog>()
                .HasOne<Initiativen>()
                .WithMany()
                .HasForeignKey(log => log.InitiativeId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<AuditLog>()
                .HasIndex(log => new { log.TimestampUtc, log.Action });

            // The newest entries first, as the administration sees them. The action in the index above is in the way there.
            modelBuilder.Entity<AuditLog>()
                .HasIndex(log => log.TimestampUtc);

            // The history of one ride.
            modelBuilder.Entity<AuditLog>()
                .HasIndex(log => new { log.EntityType, log.EntityId });

            modelBuilder.Entity<AdminNotification>(entity =>
            {
                entity.ToTable("AdminNotifications");
                entity.Property(item => item.Title).HasMaxLength(150).IsRequired();
                entity.Property(item => item.Message).HasMaxLength(4000).IsRequired();
                entity.Property(item => item.Audience).HasConversion<string>().HasMaxLength(20);
                entity.Property(item => item.Priority).HasConversion<string>().HasMaxLength(20);
                entity.HasIndex(item => new { item.IsActive, item.ValidFromUtc, item.ValidUntilUtc });
                entity.HasIndex(item => new { item.InitiativeId, item.IsActive });
                entity.HasOne<Initiativen>().WithMany().HasForeignKey(item => item.InitiativeId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<SystemSettings>(entity =>
            {
                entity.ToTable("SystemSettings");
                entity.HasKey(item => item.Id);
            });

            modelBuilder.Entity<EmailOutbox>(entity =>
            {
                entity.ToTable("EmailOutbox");
                entity.Property(item => item.EmailType).HasMaxLength(80).IsRequired();
                entity.Property(item => item.Recipient).HasMaxLength(320).IsRequired();
                entity.Property(item => item.RecipientName).HasMaxLength(200);
                entity.Property(item => item.Subject).HasMaxLength(250).IsRequired();
                entity.Property(item => item.TemplateName).HasMaxLength(100).IsRequired();
                entity.Property(item => item.Status).HasMaxLength(20).IsRequired();
                entity.Property(item => item.LastError).HasMaxLength(300);
                entity.HasIndex(item => new { item.Status, item.NextAttemptUtc });
                entity.HasIndex(item => item.CreatedAtUtc);
                entity.HasIndex(item => item.ProcessingStartedAtUtc);
                entity.HasIndex(item => item.NotificationId);
            });

            modelBuilder.Entity<WaitingNews>(entity =>
            {
                entity.ToTable("WaitingNews");
                entity.HasOne<Benutzer>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<EmailTemplate>(entity =>
            {
                entity.ToTable("EmailTemplates"); entity.HasIndex(item => item.TemplateType).IsUnique();
                entity.Property(item => item.TemplateType).HasMaxLength(80).IsRequired(); entity.Property(item => item.Subject).HasMaxLength(250).IsRequired();
            });

            modelBuilder.Entity<Benutzer>()
                .Property(user => user.AuthVersion)
                .HasDefaultValue(1);

            modelBuilder.Entity<SitePage>()
                .HasIndex(page => page.Slug)
                .IsUnique();

            modelBuilder.Entity<FooterLink>()
                .HasOne(link => link.SitePage)
                .WithMany()
                .HasForeignKey(link => link.SitePageId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<FooterLink>()
                .HasIndex(link => link.SitePageId);

            modelBuilder.Entity<FooterLink>()
                .HasIndex(link => new { link.IsActive, link.SortOrder });

            // Initiative -> Fahrten (1:n)

            modelBuilder.Entity<Fahrten>()
                .HasOne(f => f.Initiative)
                .WithMany(i => i.Fahrten)
                .HasForeignKey(f => f.InitiativeId);

            modelBuilder.Entity<Fahrten>()
                .HasIndex(f => new { f.InitiativeId, f.Datum });

            modelBuilder.Entity<Fahrten>()
                .Property(f => f.Tour)
                .HasMaxLength(60);

            // Serie -> Fahrten (1:n). A ride stays when its series goes.

            modelBuilder.Entity<Fahrten>()
                .HasOne(f => f.Serie)
                .WithMany(s => s.Fahrten)
                .HasForeignKey(f => f.SerieId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<FahrtSerie>()
                .HasOne(s => s.Initiative)
                .WithMany()
                .HasForeignKey(s => s.InitiativeId);

            modelBuilder.Entity<FahrtSerie>()
                .Property(s => s.Regel)
                .HasConversion<string>()
                .HasMaxLength(20);

            // Mietanfragen (F16). They go with the account of the guest. The vehicle, the rental and whoever decided
            // may go without them.

            modelBuilder.Entity<Mietanfrage>(entity =>
            {
                entity.ToTable("Mietanfragen");
                entity.Property(item => item.Zweck).HasMaxLength(Mietanfrage.MaxZweckLength);
                entity.Property(item => item.Mieter).HasMaxLength(Mietanfrage.MaxMieterLength);
                entity.Property(item => item.Ansprechperson).HasMaxLength(Mietanfrage.MaxAnsprechpersonLength);
                entity.Property(item => item.Telefon).HasMaxLength(Mietanfrage.MaxTelefonLength);
                entity.Property(item => item.Bemerkung).HasMaxLength(Mietanfrage.MaxBemerkungLength);
                entity.Property(item => item.Antwort).HasMaxLength(Mietanfrage.MaxAntwortLength);
                entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(20);
                entity.HasIndex(item => new { item.InitiativeId, item.Status });
                entity.HasOne(item => item.Initiative).WithMany().HasForeignKey(item => item.InitiativeId);
                entity.HasOne(item => item.Gast).WithMany().HasForeignKey(item => item.GastId).OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(item => item.Fahrzeug).WithMany().HasForeignKey(item => item.FahrzeugId).OnDelete(DeleteBehavior.SetNull);
                entity.HasOne(item => item.Fahrt).WithMany().HasForeignKey(item => item.FahrtId).OnDelete(DeleteBehavior.SetNull);
                entity.HasOne<Benutzer>().WithMany().HasForeignKey(item => item.BearbeitetVonUserId).OnDelete(DeleteBehavior.SetNull);
            });

            // Initiative -> Fahrzeuge (1:n)

            modelBuilder.Entity<Fahrzeug>()
                .HasOne(f => f.Initiative)
                .WithMany(i => i.Fahrzeuge)
                .HasForeignKey(f => f.InitiativeId);

            // Initiative -> Fahrgäste (1:n)

            modelBuilder.Entity<Fahrgast>()
                .HasOne(f => f.Initiative)
                .WithMany(i => i.Fahrgaeste)
                .HasForeignKey(f => f.InitiativeId);

            // Initiative -> Zieladressen (1:n)

            modelBuilder.Entity<Zieladresse>(entity =>
            {
                entity.Property(z => z.Bezeichnung).HasMaxLength(Zieladresse.MaxBezeichnungLength);
                entity.Property(z => z.Adresse).HasMaxLength(Zieladresse.MaxAdresseLength);
                entity.Property(z => z.Hinweise).HasMaxLength(Zieladresse.MaxHinweiseLength);
                entity.HasOne(z => z.Initiative)
                    .WithMany()
                    .HasForeignKey(z => z.InitiativeId);
            });

            // Initiative -> Wartungen (1:n)

            modelBuilder.Entity<Wartungen>()
                .HasOne(w => w.Initiative)
                .WithMany(i => i.Wartungen)
                .HasForeignKey(w => w.InitiativeId);

            // Initiative -> Schäden (1:n)

            modelBuilder.Entity<Schaden>()
                .HasOne(s => s.Initiative)
                .WithMany(i => i.Schaeden)
                .HasForeignKey(s => s.InitiativeId);

            // Ein Stammgast hat je Fahrt höchstens eine Hinfahrt und eine Rückfahrt.

            modelBuilder.Entity<Teilstrecke>()
                .HasIndex(t => new { t.FahrtId, t.FahrgastId, t.Art })
                .IsUnique();

            MarkMomentsInUtc(modelBuilder);
            AddInitiativeFilters(modelBuilder);
        }
    }
}
