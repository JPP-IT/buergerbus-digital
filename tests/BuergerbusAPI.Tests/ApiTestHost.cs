using System.Collections.Concurrent;
using System.Net;
using BuergerbusAPI.Data;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuergerbusAPI.Tests;

internal sealed class ApiTestHost(
    string? environment = null,
    string connectionString = "Server=127.0.0.1;Port=1;Database=${not-configured};User ID=test;Password=test",
    string? knownProxy = null,
    IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<AppDbContext>
{
    // TestServer sets no client address. Tests that log in several times use one
    // address per client, so each client gets its own rate-limit partition.
    internal const string ClientAddressHeader = "X-Test-Client-Address";

    /// <summary>
    /// Acts as if the hour a message waits for others (F12.6) was over as soon as a request is answered. A test about what
    /// one change leads to then finds the mail in the outbox. Tests about waiting switch it off.
    /// </summary>
    internal bool SendsNewsAtOnce { get; set; }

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

        if (knownProxy is not null)
        {
            builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ReverseProxy:KnownProxy"] = knownProxy,
                    ["HTTPS_PORT"] = "443"
                }));
        }

        if (settings is not null)
            builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(settings));

        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            Type[] workerTypes = [typeof(EmailBackgroundWorker), typeof(FahrgastCleanupService),
                typeof(TemporaryParticipantCleanupBackgroundService), typeof(RetentionCleanupBackgroundService)];
            var workers = services.Where(service => service.ServiceType == typeof(IHostedService) &&
                workerTypes.Contains(service.ImplementationType)).ToArray();

            // So every test also shows that the application starts each worker exactly once.
            var notOnce = workerTypes.Where(type => workers.Count(worker => worker.ImplementationType == type) != 1).ToArray();
            if (notOnce.Length > 0)
                throw new InvalidOperationException(
                    $"Hintergrunddienst nicht genau einmal registriert: {string.Join(", ", notOnce.Select(type => type.Name))}");

            foreach (var worker in workers)
                services.Remove(worker);

            services.AddTransient<IStartupFilter, ClientAddressStartupFilter>();
            services.AddSingleton<BackgroundWork, FinishedBackgroundWork>();
            services.AddTransient<IStartupFilter>(_ => new FinishedBackgroundWorkStartupFilter(() => SendsNewsAtOnce));
        });
    }

    public HttpClient CreateApiClient(IPAddress? clientAddress = null)
    {
        // Like CreateClient without redirects, plus the version every client has to send back with a change.
        var client = CreateDefaultClient(new Uri("https://localhost"), new CookieContainerHandler(), new CurrentRideVersionHandler(this), new CurrentDataVersionHandler(this));
        if (clientAddress is not null)
            client.DefaultRequestHeaders.Add(ClientAddressHeader, clientAddress.ToString());

        return client;
    }

    private sealed class ClientAddressStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[ClientAddressHeader], out var address))
                    context.Connection.RemoteIpAddress = address;

                return nextMiddleware(context);
            });
            next(app);
        };
    }

    // Clients of this host get an answer once the work in the background is done as well, so a test can
    // look at the result right away.
    private sealed class FinishedBackgroundWork(IServiceScopeFactory scopes, ILogger<BackgroundWork> logger)
        : BackgroundWork(scopes, logger)
    {
        private readonly ConcurrentQueue<Task> started = [];

        public override Task Start(Func<IServiceProvider, Task> work)
        {
            var task = base.Start(work);
            started.Enqueue(task);
            return task;
        }

        public Task WaitAsync() => Task.WhenAll(started);
    }

    private sealed class FinishedBackgroundWorkStartupFilter(Func<bool> sendsNewsAtOnce) : IStartupFilter
    {
        // Of two requests at the same time each has to find its own mails.
        private readonly SemaphoreSlim turn = new(1);

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            var background = (FinishedBackgroundWork)app.ApplicationServices.GetRequiredService<BackgroundWork>();
            app.Use(async (context, nextMiddleware) =>
            {
                await nextMiddleware(context);
                await background.WaitAsync();
                if (!sendsNewsAtOnce() || HttpMethods.IsGet(context.Request.Method))
                    return;

                await turn.WaitAsync();
                try
                {
                    await background.Start(services => services.GetRequiredService<MailBundleService>().SendDueAsync(DateTime.UtcNow + MailBundleService.Interval));
                }
                finally
                {
                    turn.Release();
                }
            });
            next(app);
        };
    }
}
