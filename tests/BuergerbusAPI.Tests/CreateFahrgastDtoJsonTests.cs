using System.Text.Json;
using BuergerbusAPI.DTOs;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrgäste")]
public sealed class CreateFahrgastDtoJsonTests
{
    [Fact]
    public void LowercaseJsonFieldsAreBoundToPhoneAndNotes()
    {
        const string json = """
        {
          "vorname": "Max",
          "nachname": "Mustermann",
          "adresse": "Musterweg 1",
          "email": null,
          "telefonnummer": "040 111111",
          "bemerkung": null,
          "festnetznummer": "040 222222",
          "handynummer": "0171 333333",
          "hinweise": "Hinweis Test",
          "letzteNutzung": null,
          "aktiv": true,
          "initiativeId": 1
        }
        """;

        var dto = JsonSerializer.Deserialize<CreateFahrgastDto>(json);

        Assert.NotNull(dto);
        Assert.Equal("040 111111", dto.Telefonnummer);
        Assert.Equal("040 222222", dto.Festnetznummer);
        Assert.Equal("0171 333333", dto.Handynummer);
        Assert.Equal("Hinweis Test", dto.Hinweise);
    }
}
