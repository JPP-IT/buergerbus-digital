namespace BuergerbusAPI.Models;

/// <summary>
/// The mails somebody can do without (F12). The database keeps the numbers and the API uses the names, so neither may
/// change. What each of them covers is written in MailSelection.
/// </summary>
[Flags]
public enum Mailarten
{
    Keine = 0,
    NeueFahrten = 1,
    EigeneAnmeldungen = 2,
    Aenderungen = 4,
    KurzfristigeAenderungen = 8,
    Absagen = 16,
    FahrerGesucht = 32,
    Mietanfragen = 64,
    UebernommeneFahrten = 128
}
