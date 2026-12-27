using BuergerbusAPI.Data;
using BuergerbusAPI.Endpoints;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.ResponseCompression;
using System.IO.Compression;
using System.Net;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using System.Text;
using System.Threading.RateLimiting;
using System.Text.Json.Serialization;

/// <summary>
/// Einstiegspunkt der Anwendung.
/// Konfiguriert Services, Middleware, CORS, Swagger, registriert alle API-Endpunkte
/// und führt das initiale Datenbank-Seeding aus.
/// </summary>

const string livenessPath = "/health/live";
const string readinessPath = "/health/ready";

if (args is ["--healthcheck"])
{
    return await RunContainerHealthCheckAsync(readinessPath);
}

var builder = WebApplication.CreateBuilder(args);

ValidateJwtConfiguration(builder);

// Everything the application accepts is text, so no request needs more. The default would be 30 MB.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1024 * 1024);

var rawConnectionString = builder.Configuration.GetConnectionString("Default");
var connectionString = ExpandEnvPlaceholders(rawConnectionString);
var serverVersion = ResolveMySqlServerVersion();

// Add services to the container.
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseMySql(
        connectionString,
        serverVersion
    ));
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseReadinessCheck>("database", timeout: TimeSpan.FromSeconds(2));

builder.Services.AddScoped<IPasswordHasher<Benutzer>, PasswordHasher<Benutzer>>();
// What OWASP recommends for this method. Older hashes are renewed at the next login.
builder.Services.Configure<PasswordHasherOptions>(options => options.IterationCount = 220_000);
builder.Services.AddScoped<JwtService>();
builder.Services.AddScoped<RefreshSessionService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<SystemSettingsService>();
builder.Services.AddScoped<RetentionCleanupService>();
builder.Services.AddScoped<RideTimeValidationService>();
builder.Services.AddScoped<RideConflictService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<InitiativeScope>();
builder.Services.AddSingleton(new EmailSettings
{
    SmtpHost = GetRequiredSetting(builder, "EMAIL_SMTP_HOST"),
    SmtpPort = GetRequiredIntSetting(builder, "EMAIL_SMTP_PORT"),
    Username = builder.Configuration["EMAIL_SMTP_USERNAME"] ?? string.Empty,
    Password = builder.Configuration["EMAIL_SMTP_PASSWORD"] ?? string.Empty,
    FromAddress = GetRequiredSetting(builder, "EMAIL_FROM_ADDRESS"),
    FromName = GetRequiredSetting(builder, "EMAIL_FROM_NAME"),
    UseSsl = GetRequiredBoolSetting(builder, "EMAIL_USE_SSL"),
    FrontendUrl = GetRequiredSetting(builder, "FRONTEND_URL")
});
builder.Services.AddScoped<IEmailService, SmtpEmailService>();
builder.Services.AddScoped<EmailOutboxService>();
builder.Services.AddScoped<EmailTemplateService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<TripEmailNotificationService>();
builder.Services.AddScoped<MailRecipients>();
builder.Services.AddSingleton<MailBundleService>();
builder.Services.AddSingleton<DailyOverviewService>();
builder.Services.AddScoped<InitiativeDeletionService>();
builder.Services.AddScoped<ITemporaryParticipantCleanupService, TemporaryParticipantCleanupService>();
builder.Services.AddScoped<PageService>();
builder.Services.AddScoped<FooterService>();
builder.Services.AddHostedService<TemporaryParticipantCleanupBackgroundService>();
builder.Services.AddHostedService<RetentionCleanupBackgroundService>();
builder.Services.AddHostedService<EmailBackgroundWorker>();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// The rides of a month shrink to about a tenth. The browser always talks HTTPS, so it has to be allowed for that.
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);
// About a third of the size at the default level, for a few milliseconds more.
builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Optimal);

builder.Services.AddOpenApi(options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "BuergerbusAPI";
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[JwtBearerDefaults.AuthenticationScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT"
        };
        document.Security ??= [];
        document.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(JwtBearerDefaults.AuthenticationScheme, document)] = []
        });
        return Task.CompletedTask;
    });
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendCors", policy =>
    {
        var allowedOriginsRaw = builder.Configuration["CORS_ALLOWED_ORIGINS"];
        if (!builder.Environment.IsDevelopment()
            && string.Equals(allowedOriginsRaw?.Trim(), "*", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "CORS_ALLOWED_ORIGINS='*' ist in Staging/Production nicht erlaubt."
            );
        }

        if (string.Equals(allowedOriginsRaw?.Trim(), "*", StringComparison.Ordinal))
        {
            policy
                .AllowAnyOrigin()
                .AllowAnyHeader()
                .AllowAnyMethod();
            return;
        }

        if (builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(allowedOriginsRaw))
        {
            policy
                .SetIsOriginAllowed(_ => true)
                .AllowAnyHeader()
                .AllowAnyMethod();
            return;
        }

        var allowedOrigins = (allowedOriginsRaw ?? "http://localhost:5173")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        policy
            .WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            // The application checks its own tokens, so the clocks hardly differ.
            ClockSkew = TimeSpan.FromSeconds(30),

            ValidIssuer = builder.Configuration["JWT_ISSUER"],
            ValidAudience = builder.Configuration["JWT_AUDIENCE"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["JWT_SECRET"]!)
            )
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userIdValue = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                var versionValue = context.Principal?.FindFirst("authVersion")?.Value;
                var sessionValue = context.Principal?.FindFirst(JwtService.SessionClaim)?.Value;
                if (!int.TryParse(userIdValue, out var userId) || !int.TryParse(versionValue, out var version)
                    || !Guid.TryParse(sessionValue, out var session))
                {
                    context.Fail("Ungültiges Zugriffstoken.");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                // Nobody is logged in yet at this point, so the filter for the initiative would hide the account.
                // The token also ends with the login it belongs to, for example when the person logs out.
                var now = DateTime.UtcNow;
                var user = await db.Benutzer.AcrossInitiatives().AsNoTracking().FirstOrDefaultAsync(item => item.Id == userId
                    && db.RefreshSessions.Any(login => login.FamilyId == session && login.RevokedAtUtc == null && login.ExpiresAtUtc > now));
                if (user is null || !user.Aktiv || user.AuthVersion != version)
                {
                    context.Fail("Sitzung ist nicht mehr gültig.");
                    return;
                }

                // The initiative in the token decides which data is visible, so it has to be the current one.
                // Admins work across all initiatives and may go on after moving themselves.
                if (!AuthUtils.IsAdmin(context.Principal!) && AuthUtils.GetInitiativeId(context.Principal!) != user.InitiativeId)
                    context.Fail("Sitzung gehört zu einer früheren Initiative.");
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole("Admin"));
    // Applies wherever nothing else is stated, so a new endpoint is never open by mistake.
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

// Generous limits per address, because a training room or an office shares one. The strict
// limits per account and per link are in AuthAttemptLimiter. Behind a reverse proxy the
// address comes from the forwarded headers of the configured proxy.
builder.Services.AddSingleton<AuthAttemptLimiter>();
builder.Services.AddSingleton<BackgroundWork>();
builder.Services.AddRateLimiter(options =>
{
    options.OnRejected = async (context, _) => await TooManyAttemptsResult.From(context.Lease).ExecuteAsync(context.HttpContext);
    options.AddPolicy("auth-login", context => PerClientAddress(context, TimeSpan.FromMinutes(1)));
    options.AddPolicy("auth-forgot-password", context => PerClientAddress(context, TimeSpan.FromMinutes(15)));
    options.AddPolicy("auth-reset-password", context => PerClientAddress(context, TimeSpan.FromMinutes(15)));

    static RateLimitPartition<string> PerClientAddress(HttpContext context, TimeSpan window)
        => RateLimitPartition.GetFixedWindowLimiter(
            ClientConnection.Of(context),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = window, QueueLimit = 0 });
});

builder.Services.AddHostedService<FahrgastCleanupService>();

var app = builder.Build();

if (builder.Configuration["ReverseProxy:KnownProxy"] is { Length: > 0 } proxyAddress)
{
    if (!IPAddress.TryParse(proxyAddress, out var proxyIp))
        throw new InvalidOperationException("ReverseProxy:KnownProxy muss eine einzelne IP-Adresse sein.");

    var forwardedHeaders = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1,
        RequireHeaderSymmetry = true
    };
    forwardedHeaders.KnownIPNetworks.Clear();
    forwardedHeaders.KnownProxies.Clear();
    forwardedHeaders.KnownProxies.Add(proxyIp);
    app.UseForwardedHeaders(forwardedHeaders);
}
else if (!app.Environment.IsDevelopment())
{
    app.Logger.LogWarning(
        "ReverseProxy:KnownProxy ist nicht gesetzt. Hinter einem Reverse Proxy zählen die Anmeldegrenzen je Client-Adresse dann für alle zusammen.");
}

// An unexpected failure is in the log. The answer only says that something went wrong; in Development
// the page with the details takes its place.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
}

// The container checks readiness over local HTTP, including in Production. The reverse proxy passes on
// both paths for the monitoring: live answers as long as the application runs, ready needs the database too.
app.UseHealthChecks(livenessPath, new HealthCheckOptions { Predicate = _ => false });
app.UseHealthChecks(readinessPath);

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi("/swagger/{documentName}/swagger.json").AllowAnonymous();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("v1/swagger.json", "BuergerbusAPI v1"));
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// The size of a compressed answer can give away a secret that stands next to text of somebody else. Tokens only come
// in answers to POST and PUT, so only GET is compressed, see docs/security-implementation.md.
app.UseWhen(context => HttpMethods.IsGet(context.Request.Method), branch => branch.UseResponseCompression());

// Answers contain personal data and tokens; the browser must not keep them on a shared computer.
app.Use((context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    return next(context);
});

app.UseRouting();

app.UseCors("FrontendCors");

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapAdminNotificationEndpoints();
app.MapEmailTemplateEndpoints();
app.MapAdminAuditLogEndpoints();
app.MapAdminSettingsEndpoints();
app.MapNotificationEndpoints();
app.MapPublicPagesEndpoints();
app.MapPublicFooterEndpoints();
app.MapAdminPagesEndpoints();
app.MapAdminFooterEndpoints();
app.MapRoleEndpoints();
app.MapInitiativeEndpoints();
app.MapFahrzeugServiceEndpoints();
app.MapFahrgastEndpoints();
app.MapZieladresseEndpoints();
app.MapFahrerEndpoints();
app.MapAbwesenheitEndpoints();
app.MapDienstzeitEndpoints();

app.MapFahrtenEndpoints();
app.MapControllers(); 

try
{
    if (connectionString.Contains("${", StringComparison.Ordinal))
    {
        app.Logger.LogWarning(
            "SeedData wird übersprungen, da der ConnectionString noch nicht vollständig konfiguriert ist."
        );
    }
    else
    {
        await SeedData.InitializeAsync(app.Services);
    }
}
catch (SeedConfigurationException ex)
{
    app.Logger.LogError(ex, "Ungültige Seed-Konfiguration.");
    throw;
}
catch (Exception ex)
{
    app.Logger.LogCritical(ex, "Datenbankmigration oder Initialisierung fehlgeschlagen.");
    throw;
}

await app.RunAsync();
return 0;

static async Task<int> RunContainerHealthCheckAsync(string path)
{
    using var client = new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false
    })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    try
    {
        using var response = await client.GetAsync(
            $"http://127.0.0.1:8080{path}", HttpCompletionOption.ResponseHeadersRead);
        return response.StatusCode == HttpStatusCode.OK ? 0 : 1;
    }
    catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
    {
        return 1;
    }
}

static void ValidateJwtConfiguration(WebApplicationBuilder builder)
{
    var secret = builder.Configuration["JWT_SECRET"];
    if (string.IsNullOrWhiteSpace(secret) || secret.Trim().Length < 32)
    {
        throw new InvalidOperationException("JWT_SECRET is missing or invalid.");
    }

    // Whoever knows the key can sign in as anybody.
    if (ExampleValues.Contains(secret))
    {
        throw new InvalidOperationException("JWT_SECRET is an example value from a template. Generate an own one.");
    }

    var issuer = builder.Configuration["JWT_ISSUER"];
    if (string.IsNullOrWhiteSpace(issuer))
    {
        throw new InvalidOperationException("JWT_ISSUER is missing or invalid.");
    }

    var audience = builder.Configuration["JWT_AUDIENCE"];
    if (string.IsNullOrWhiteSpace(audience))
    {
        throw new InvalidOperationException("JWT_AUDIENCE is missing or invalid.");
    }

    var expiresRaw = builder.Configuration["JWT_EXPIRES_MINUTES"];
    if (!int.TryParse(expiresRaw, out var minutes) || minutes <= 0)
    {
        throw new InvalidOperationException("JWT_EXPIRES_MINUTES is missing or invalid.");
    }
}

static string ExpandEnvPlaceholders(string? value)
{
    var input = value ?? string.Empty;

    // Replace ${VAR} placeholders with matching env var values (if present).
    var replaced = Regex.Replace(input, "\\$\\{(?<name>[A-Za-z_][A-Za-z0-9_]*)\\}", match =>
    {
        var name = match.Groups["name"].Value;
        var env = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrEmpty(env) ? match.Value : env;
    });

    // Ensure DB_PORT placeholder doesn't break parsing.
    replaced = replaced.Replace("${DB_PORT}", "3306", StringComparison.Ordinal);

    // Ensure the 'port=' option is always numeric to avoid MySqlConnector format exceptions.
    replaced = Regex.Replace(replaced, "(?i)\\bport=(?<port>[^;]*)", match =>
    {
        var portText = match.Groups["port"].Value;
        return uint.TryParse(portText, out _) ? match.Value : "port=3306";
    });

    return replaced;
}

static ServerVersion ResolveMySqlServerVersion()
{
    // Include the database engine in configured versions, e.g. "11.4.5-mariadb".
    var configured = Environment.GetEnvironmentVariable("DB_SERVER_VERSION");
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return ServerVersion.Parse(configured.Trim());
    }

    return ServerVersion.Parse("11.0.0-mariadb");
}

static string GetRequiredSetting(WebApplicationBuilder builder, string key)
{
    var value = builder.Configuration[key] ?? Environment.GetEnvironmentVariable(key);
    if (string.IsNullOrWhiteSpace(value))
    {
        throw new InvalidOperationException($"{key} is missing or invalid.");
    }

    return value.Trim();
}

static int GetRequiredIntSetting(WebApplicationBuilder builder, string key)
{
    var value = GetRequiredSetting(builder, key);
    if (!int.TryParse(value, out var parsed) || parsed <= 0)
    {
        throw new InvalidOperationException($"{key} is missing or invalid.");
    }

    return parsed;
}

static bool GetRequiredBoolSetting(WebApplicationBuilder builder, string key)
{
    var value = GetRequiredSetting(builder, key);
    if (!bool.TryParse(value, out var parsed))
    {
        throw new InvalidOperationException($"{key} is missing or invalid.");
    }

    return parsed;
}
