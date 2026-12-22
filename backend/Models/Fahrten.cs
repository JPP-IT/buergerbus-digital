namespace BuergerbusAPI.Models
{
    public class Fahrten
    {
        public int Id { get; set; }
        // Populated by the ride command mapper before persistence.
        public string Titel { get; set; } = string.Empty;
        public DateTime Datum { get; set; }
        public string Zielort { get; set; } = string.Empty;
        public string Fahrttyp { get; set; } = string.Empty;
        // Abfahrtszeit: Beginn der Fahrt, als Ortszeit Europe/Berlin wie alle Zeiten einer Fahrt.
        public DateTime Startzeit { get; set; }
        // Optional. Ohne Endzeit gilt das geplante Ende aus RideTimes.PlannedEnd.
        public DateTime? Endzeit { get; set; }
        // Zeitpunkt des letzten Hakens in UTC. Er ist nicht das Ende der Fahrt.
        public DateTime? AbgeschlossenAm { get; set; }
        public string? Bemerkung { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime AngelegtAm {  get; set; }
        public int AngelegtVonUserId { get; set; }
        public Benutzer? AngelegtVonUser { get; set; }

       // 1..n - Fahrer..Fahrten
        public int? FahrerId { get; set; }
        public Fahrer? Fahrer { get; set; }

        // 1..n - Fahrzeug..Fahrten
        public int? FahrzeugId { get; set; }
        public Fahrzeug? Fahrzeug { get; set; }

        // Initiative muss in jeder Tabelle sein (Multi-Tenant System) => Landkreis als Datengrenze
        public int InitiativeId { get; set; }
        public Initiativen? Initiative { get; set; }

        public List<FahrtTeilnehmer> Teilnehmer { get; set; } = new();

        // Legacy-Navigation bleibt vorerst bestehen, bis die alte Spalte entfernt ist.
        public List<Teilstrecke> Teilstrecken { get; set; } = new();

        // für Vermietung
        public DateTime? DatumBis {get; set;}

        // A date of a recurring series, if it is one.
        public int? SerieId { get; set; }
        public FahrtSerie? Serie { get; set; }

        // This date was changed on its own. A change of the whole series leaves it as it is, unless asked to.
        public bool SerieEinzelnGeaendert { get; set; }

        // Rides of the same vehicle on the same day with the same tour are planned as one trip of the vehicle.
        // They may overlap without a notice about the vehicle. Visible to everybody, so no names.
        public string? Tour { get; set; }

        // Several people at work (F13), see RideVersion. Version counts the changes of the ride and its passengers,
        // HakenStand those of the check marks. SerieStand is the version of the series when this date last changed.
        public int Version { get; set; }
        public int HakenStand { get; set; }
        public int SerieStand { get; set; }

        // The last change in UTC. Without a user, the account has been deleted since.
        public DateTime? GeaendertAm { get; set; }
        public int? GeaendertVonUserId { get; set; }
    }
}
