using BuergerbusAPI.Data;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace BuergerbusAPI.Tests;

internal sealed class ApiTestHost(
    string? environment = null,
    string connectionString = "Server=127.0.0.1;Port=1;Database=${not-configured};User ID=test;Password=test")
    : WebApplicationFactory<AppDbContext>
{
    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Host configuration reaches the entry point before it validates settings.
        builder.UseEnvironment(environment ?? Environments.Development)
            .ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default"] = connectionString,
                    ["JWT_SECRET"] = "Synthetic integration test key for Buergerbus only",
                    ["JWT_ISSUER"] = "buergerbus-test",
                    ["JWT_AUDIENCE"] = "buergerbus-test",
                    ["JWT_EXPIRES_MINUTES"] = "30",
                    ["CORS_ALLOWED_ORIGINS"] = "http://localhost:5173",
                    ["EMAIL_SMTP_HOST"] = "localhost",
                    ["EMAIL_SMTP_PORT"] = "1",
                    ["EMAIL_FROM_ADDRESS"] = "buergerbus@example.invalid",
                    ["EMAIL_FROM_NAME"] = "Buergerbus test",
                    ["EMAIL_USE_SSL"] = "false",
                    ["FRONTEND_URL"] = "https://example.invalid"
                }));

        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            var workers = services.Where(service => service.ServiceType == typeof(IHostedService) &&
                (service.ImplementationType == typeof(EmailBackgroundWorker) ||
                 service.ImplementationType == typeof(FahrgastCleanupService) ||
                 service.ImplementationType == typeof(TemporaryParticipantCleanupBackgroundService)));

            foreach (var worker in workers.ToArray())
                services.Remove(worker);
        });
    }

    public HttpClient CreateApiClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });
}
