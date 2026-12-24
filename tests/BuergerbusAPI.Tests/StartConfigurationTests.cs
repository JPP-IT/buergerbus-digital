using System.Collections.Concurrent;
using BuergerbusAPI.Data;
using BuergerbusAPI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuergerbusAPI.Tests;

// Values from the templates in this public repository must not reach a running installation.
[Trait("Bereich", "Betrieb")]
[Trait("Anforderung", "P6")]
public sealed class StartConfigurationTests
{
    // Nothing listens there. A start that gets as far as the database would wait for it.
    private const string NoDatabase = "Server=127.0.0.1;Port=1;Database=test;User ID=test;Password=test";

    [Theory]
    [InlineData(".env.example", "Development")]
    [InlineData(".env.example", "Staging")]
    [InlineData(".env.production.example", "Production")]
    public async Task AKeyFromTheTemplatesStopsTheStart(string template, string environment)
    {
        await using var host = new ApiTestHost(environment,
            settings: new Dictionary<string, string?> { ["JWT_SECRET"] = ReadTemplate(template, "JWT_SECRET") });

        var error = Assert.Throws<InvalidOperationException>(() => _ = host.Server);

        Assert.Contains("JWT_SECRET", error.Message);
    }

    // Generated keys and passwords may contain any character.
    [Theory]
    [InlineData("<CHANGE_ME>", true)]
    [InlineData(" <own value> ", true)]
    [InlineData("admin@<domain>", true)]
    [InlineData("k3<v9_Zr>7qLw", false)]
    public void AnOwnValueMayContainAngleBrackets(string value, bool example)
        => Assert.Equal(example, ExampleValues.Contains(value));

    [Theory]
    [InlineData("Staging", "SEED_ADMIN_PASSWORD", ".env.example")]
    [InlineData("Production", "SEED_ADMIN_PASSWORD", ".env.production.example")]
    [InlineData("Production", "SEED_ADMIN_EMAIL", ".env.production.example")]
    public async Task OutsideDevelopmentAnExampleForTheFirstAdminStopsTheStart(string environment, string key, string template)
    {
        await using var host = new ApiTestHost(environment, NoDatabase, settings: OwnSeed(key, ReadTemplate(template, key)));

        var error = Assert.Throws<SeedConfigurationException>(() => _ = host.Server);

        Assert.Contains(key, error.Message);
    }

    // Compose hands over an empty text for a value that is missing in the .env file.
    [MariaDbFact]
    public async Task OutsideDevelopmentTheFirstStartNeedsAllValuesAndLaterOnesNone()
    {
        var database = TestDatabase.CreateIsolatedConnectionString();
        try
        {
            foreach (var key in SeedKeys)
            {
                foreach (var missing in new[] { null, "" })
                {
                    await using var incomplete = new ApiTestHost("Production", database, settings: OwnSeed(key, missing));
                    var error = Assert.Throws<SeedConfigurationException>(() => _ = incomplete.Server);
                    Assert.Contains(key, error.Message);
                }
            }

            await using (var complete = new ApiTestHost("Production", database, settings: OwnSeed()))
                _ = complete.Server;

            await using var later = new ApiTestHost("Production", database, settings: SeedKeys.ToDictionary(key => key, _ => (string?)""));
            _ = later.Server;
        }
        finally
        {
            await TestDatabase.DropQuietlyAsync(database);
        }
    }

    [Theory]
    [InlineData("Production", null, true)]
    [InlineData("Staging", null, true)]
    [InlineData("Production", "192.0.2.10", false)]
    [InlineData("Development", null, false)]
    public async Task TheLogSaysWhenTheProxyIsMissing(string environment, string? knownProxy, bool expected)
    {
        var log = new WarningLog();
        await using var host = new ApiTestHost(environment, knownProxy: knownProxy);
        await using var logged = host.WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(log)));

        _ = logged.Server;

        Assert.Equal(expected, log.Messages.Any(message => message.Contains("ReverseProxy:KnownProxy")));
    }

    private static readonly string[] SeedKeys = ["SEED_INITIATIVE_NAME", "SEED_ADMIN_EMAIL", "SEED_ADMIN_PASSWORD"];

    private static Dictionary<string, string?> OwnSeed(string? changedKey = null, string? value = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["SEED_INITIATIVE_NAME"] = "Default",
            ["SEED_ADMIN_EMAIL"] = "first-admin@example.invalid",
            ["SEED_ADMIN_PASSWORD"] = "Synthetic start value for tests"
        };
        if (changedKey is not null)
            settings[changedKey] = value;
        return settings;
    }

    private static string ReadTemplate(string file, string key)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, file)))
            directory = directory.Parent;
        Assert.NotNull(directory);
        return File.ReadLines(Path.Combine(directory.FullName, file)).Single(line => line.StartsWith($"{key}=", StringComparison.Ordinal))[(key.Length + 1)..];
    }

    private sealed class WarningLog : ILoggerProvider, ILogger
    {
        public ConcurrentBag<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Messages.Add(formatter(state, exception));
        }
    }
}
