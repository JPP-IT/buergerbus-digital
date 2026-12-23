namespace BuergerbusAPI.Models
{
    public class Teilstrecke
    {
        public int Id { get; set; }

        public required string Abholadresse { get; set; }
        public required string Zieladresse { get; set; }

        // Hinfahrt oder Rückfahrt eines Fahrgasts. Ältere Teilstrecken sind Hinfahrten.
        public TeilstreckenArt Art { get; set; } = TeilstreckenArt.Hinfahrt;

        // Optional für Planung, als Ortszeit Europe/Berlin: Startzeit ist die Abholung, Endzeit der Ausstieg.
        public DateTime? Startzeit { get; set; }
        public DateTime? Endzeit { get; set; }

        // Feste Termin- bzw. Ankunftszeit am Ziel; der Ausstieg liegt spätestens dann.
        public DateTime? Terminzeit { get; set; }

        // Platz des Fahrgasts in der Fahrt; leer, solange die Abholzeit entscheidet.
        public int? Reihenfolge { get; set; }
        public string? Status { get; set; }

        public int? FahrtTeilnehmerId { get; set; }
        public FahrtTeilnehmer? FahrtTeilnehmer { get; set; }

        // Teilstrecke .. Fahrt - n .. 1
        public int FahrtId { get; set; }
        public Fahrten? Fahrt { get; set; }

        // Legacy-Feld bleibt für die Übergangsphase erhalten.
        public int? FahrgastId { get; set; }
        public Fahrgast? Fahrgast { get; set; }

        // Initiative muss in jeder Tabelle sein (Multi-Tenant System) => Landkreis als Datengrenze
       // public int InitiativeId { get; set; }
       // public Initiativen Initiative { get; set; }
    }
}
