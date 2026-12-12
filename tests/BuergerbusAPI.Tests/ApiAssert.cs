using System.Net;
using Xunit;

namespace BuergerbusAPI.Tests;

internal static class ApiAssert
{
    // Includes the response text, so a failed run shows the server's reason.
    internal static async Task StatusAsync(HttpStatusCode expected, HttpResponseMessage response)
    {
        if (response.StatusCode != expected)
            Assert.Fail($"Erwartet: {(int)expected}, erhalten: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }
}
