using MySqlConnector;
using Xunit;

namespace BuergerbusAPI.Tests;

internal static class TestDatabase
{
    internal const string ConnectionVariable = "BUERGERBUS_TEST_MARIADB";
    internal const string RequiredVariable = "BUERGERBUS_TEST_MARIADB_REQUIRED";

    internal static bool IsConfigured
        => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable));

    // In the pipeline a missing database must fail the run instead of skipping tests.
    internal static bool IsRequired
        => string.Equals(Environment.GetEnvironmentVariable(RequiredVariable), "true", StringComparison.OrdinalIgnoreCase);

    internal static string? SkipReason
        => IsConfigured || IsRequired ? null : $"{ConnectionVariable} ist nicht gesetzt.";

    internal static string CreateIsolatedConnectionString()
    {
        var configured = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(configured))
            throw new InvalidOperationException($"{ConnectionVariable} ist nicht gesetzt.");

        var connection = new MySqlConnectionStringBuilder(configured);
        if (connection.Server is not ("localhost" or "127.0.0.1" or "::1"))
            throw new InvalidOperationException($"{ConnectionVariable} muss auf eine lokale MariaDB zeigen.");

        connection.Database = $"buergerbus_test_{Guid.NewGuid():N}";
        connection.Pooling = false;
        return connection.ConnectionString;
    }
}

public sealed class MariaDbFactAttribute : FactAttribute
{
    public MariaDbFactAttribute() => Skip = TestDatabase.SkipReason;
}

public sealed class MariaDbTheoryAttribute : TheoryAttribute
{
    public MariaDbTheoryAttribute() => Skip = TestDatabase.SkipReason;
}
