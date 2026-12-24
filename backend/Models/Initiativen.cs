namespace BuergerbusAPI.Models
{
    public class Initiativen
    {
        public int Id { get; set; }
        public required string Name { get; set; }
        public string? Beschreibung { get; set; }
        public DateTime AngelegtAm { get; set; }
        public DateTime? GeaendertAm { get; set; }

        /// <summary>Drivers may take open rides themselves and give them back (F18). Otherwise the disposition assigns them.</summary>
        public bool FahrerDuerfenUebernehmen { get; set; } = true;

        //Listen aller Hauptentitäten
        public List<Benutzer> Benutzer { get; set; } = new();
        public List<Fahrgast> Fahrgaeste { get; set; } = new();
        public List<Fahrzeug> Fahrzeuge { get; set; } = new();
        public List<Fahrten> Fahrten { get; set; } = new();
        public List<Wartungen> Wartungen { get; set; } = new();
        public List<Schaden> Schaeden { get; set; } = new();
       // public List<Teilstrecke> Teilstrecken { get; set; } = new();

    }
}
