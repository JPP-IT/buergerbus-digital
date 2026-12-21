using BuergerbusAPI.Mappers;
using BuergerbusAPI.Models;
using Xunit;

namespace BuergerbusAPI.Tests;

[Trait("Bereich", "Fahrgäste")]
[Trait("Anforderung", "F02")]
public sealed class FahrgastMapperTests
{
    [Fact]
    public void CreateFahrgast_MapsPhoneAndNotesFields()
    {
        var now = DateTime.UtcNow;
        var model = new Fahrgast
        {
            Id = 42,
            Vorname = "Anna",
            Nachname = "Beispiel",
            Adresse = "Musterweg 1",
            Email = "anna@example.invalid",
            Telefonnummer = "040 123456",
            Bemerkung = "Bemerkung",
            Festnetznummer = "040 999888",
            Handynummer = "0171 1234567",
            Hinweise = "Bitte langsam fahren",
            AngelegtAm = now,
            GeaendertAm = null,
            LetzteNutzung = now,
            Aktiv = true,
            InitiativeId = 7,
            Initiative = new Initiativen { Id = 7, Name = "Initiative A", AngelegtAm = now }
        };

        var dto = FahrgastMapper.CreateFahrgast(model);

        Assert.Equal(model.Telefonnummer, dto.Telefonnummer);
        Assert.Equal(model.Festnetznummer, dto.Festnetznummer);
        Assert.Equal(model.Handynummer, dto.Handynummer);
        Assert.Equal(model.Hinweise, dto.Hinweise);
    }
}
