using System.Collections.Concurrent;
using BuergerbusAPI.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuergerbusAPI.Tests;

// Values from the templates in this public repository must not reach a running installation.
[Trait("Bereich", "Betrieb")]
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

    // SEED_ADMIN_PASSWORD is not set here, so the start would fall back to the password for Development.
    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public async Task OutsideDevelopmentTheFirstAdminNeedsAnOwnPassword(string environment)
    {
        await using var host = new ApiTestHost(environment, NoDatabase);

        Assert.Throws<SeedConfigurationException>(() => _ = host.Server);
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
