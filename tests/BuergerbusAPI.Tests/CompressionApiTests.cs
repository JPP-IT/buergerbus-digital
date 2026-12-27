using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using BuergerbusAPI.Tests.Seed;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Betrieb")]
[Trait("Anforderung", "P6")]
public sealed class CompressionApiTests(SeededApiFixture api) : IClassFixture<SeededApiFixture>
{
    private const string Both = "br, gzip";

    private static string Rides => $"/api/v1/rides?from={TestData.FirstDay:yyyy-MM-dd}&to={TestData.LastDay:yyyy-MM-dd}";

    [MariaDbTheory]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task RidesAreCompressedOverHttps(string encoding)
    {
        var client = await api.ClientAsync(TestAccounts.DisponentA);
        using var plain = await SendAsync(client, HttpMethod.Get, Rides, null);
        using var compressed = await SendAsync(client, HttpMethod.Get, Rides, encoding);

        Assert.Empty(plain.Content.Headers.ContentEncoding);
        Assert.Equal([encoding], compressed.Content.Headers.ContentEncoding);
        // Otherwise a cache in between could give the compressed answer to somebody who cannot read it.
        Assert.Contains("Accept-Encoding", compressed.Headers.Vary);
        Assert.True(compressed.Headers.CacheControl?.NoStore);

        var expected = await plain.Content.ReadAsByteArrayAsync();
        var received = await compressed.Content.ReadAsByteArrayAsync();
        Assert.True(received.Length < expected.Length / 2, $"{received.Length} of {expected.Length} bytes");
        Assert.Equal(expected, Decompress(received, encoding));
    }

    // The size of a compressed answer can give away what is in it, so those with tokens stay as they are.
    [MariaDbFact]
    public async Task AnswersWithTokensAreNotCompressed()
    {
        var (id, email) = await api.CreateExtraAccountAsync(AuthUtils.AdminRole);
        using var client = api.CreateAnonymousClient();
        using var login = await SendAsync(client, HttpMethod.Post, "/api/v1/auth/login", Both,
            JsonContent.Create(new LoginRequest(email, SeededApiFixture.Password)));
        AssertPlainToken(login, (await login.Content.ReadFromJsonAsync<LoginResponseDto>())!.Token);

        using var renewal = await SendAsync(client, HttpMethod.Post, "/api/v1/auth/refresh", Both);
        var token = (await renewal.Content.ReadFromJsonAsync<RefreshTokenResponseDto>())!.Token;
        AssertPlainToken(renewal, token);

        // Who changes the own roles gets a new token as well.
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        using var roles = await SendAsync(client, HttpMethod.Put, $"/api/v1/users/{id}/roles", Both,
            JsonContent.Create(new UpdateRolesRequest([AuthUtils.AdminRole, AuthUtils.DisponentRole], null)));
        AssertPlainToken(roles, (await roles.Content.ReadFromJsonAsync<UserRolesDto>())!.NewToken);
    }

    private static void AssertPlainToken(HttpResponseMessage response, string? token)
    {
        Assert.Empty(response.Content.Headers.ContentEncoding);
        Assert.False(string.IsNullOrEmpty(token));
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string path, string? encodings, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(new Uri("https://localhost"), path)) { Content = content };
        if (encodings is not null)
            request.Headers.Add("Accept-Encoding", encodings);
        var response = await client.SendAsync(request);
        await ApiAssert.StatusAsync(HttpStatusCode.OK, response);
        return response;
    }

    private static byte[] Decompress(byte[] content, string encoding)
    {
        using var source = new MemoryStream(content);
        using Stream reader = encoding == "br"
            ? new BrotliStream(source, CompressionMode.Decompress)
            : new GZipStream(source, CompressionMode.Decompress);
        using var target = new MemoryStream();
        reader.CopyTo(target);
        return target.ToArray();
    }
}
