using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using MySqlConnector;

namespace BuergerbusAPI.Tests;

// Passes connections on to the test database. Switched off, the database is gone for the application,
// including the connections that are already open.
internal sealed class InterruptibleDatabase : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentDictionary<TcpClient, bool> open = new();
    private readonly string directConnectionString = TestDatabase.CreateIsolatedConnectionString();
    private readonly Task accepting;
    private volatile bool available = true;
    private volatile bool hangs;
    private readonly TaskCompletionSource stopped = new();

    public InterruptibleDatabase()
    {
        listener.Start();
        ConnectionString = new MySqlConnectionStringBuilder(directConnectionString)
        {
            Server = "127.0.0.1",
            Port = (uint)((IPEndPoint)listener.LocalEndpoint).Port
        }.ConnectionString;
        accepting = AcceptAsync();
    }

    public string ConnectionString { get; }

    public void SwitchOff()
    {
        available = false;
        foreach (var client in open.Keys)
            client.Dispose();
    }

    public void SwitchOn() => available = true;

    // The database still accepts connections, but does not answer anymore.
    public void Hang()
    {
        hangs = true;
        foreach (var client in open.Keys)
            client.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        SwitchOff();
        stopped.TrySetResult();
        listener.Stop();
        await accepting;
        await TestDatabase.DropQuietlyAsync(directConnectionString);
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
                _ = PassOnAsync(await listener.AcceptTcpClientAsync());
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // The listener was stopped.
        }
    }

    private async Task PassOnAsync(TcpClient client)
    {
        using var server = new TcpClient();
        open[client] = true;
        open[server] = true;
        try
        {
            if (!available)
                return;

            if (hangs)
            {
                await stopped.Task;
                return;
            }

            var target = new MySqlConnectionStringBuilder(directConnectionString);
            await server.ConnectAsync(target.Server, (int)target.Port);
            await Task.WhenAny(
                client.GetStream().CopyToAsync(server.GetStream()),
                server.GetStream().CopyToAsync(client.GetStream()));
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Interrupted on purpose.
        }
        finally
        {
            open.TryRemove(client, out _);
            open.TryRemove(server, out _);
            client.Dispose();
        }
    }
}
