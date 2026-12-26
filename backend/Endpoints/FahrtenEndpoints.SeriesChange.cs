using BuergerbusAPI.DTOs;
using BuergerbusAPI.Models;
using BuergerbusAPI.Services;
using System.Text.Json;

namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    /// <summary>
    /// What the form of one ride of a series changes there, applied to another ride of the series. Only what the
    /// form changes is taken over, field by field, so the other ride keeps what was changed in it alone, such as an
    /// earlier pickup or a passenger who was removed there. Clock times stay clock times on the other day.
    /// </summary>
    private sealed class SeriesChange(Fahrten anchor, FahrtMetaDto form, List<CreateFahrtTeilnehmerDto> passengers, bool includeChanged)
    {
        private readonly FahrtMetaDto before = MetaOf(anchor);
        private readonly List<CreateFahrtTeilnehmerDto> stored = [.. anchor.Teilnehmer.OrderBy(passenger => passenger.Id).Select(RequestOf)];

        // The places of the form in their new order, if the form changes the order. Numbers alone do not: after somebody
        // was removed or added at the end, everybody is where they were.
        private readonly List<int>? order = OrderOf(anchor, passengers);

        // The form puts the passengers in order, even if it is the one they are in. Then the order of the other rides is set
        // from now on, too, each as it is at the moment. Otherwise each ride looks for itself whether its order still counts,
        // see SortByPickupAgain.
        private readonly bool setsPlaces = passengers.Any(passenger => passenger.Reihenfolge.HasValue);

        private static List<int>? OrderOf(Fahrten anchor, List<CreateFahrtTeilnehmerDto> passengers)
        {
            var before = anchor.Teilnehmer.ToDictionary(passenger => passenger.Id, passenger => FirstSegment(passenger)?.Reihenfolge);
            int? PlaceBefore(CreateFahrtTeilnehmerDto passenger) => passenger.Id is int id ? before.GetValueOrDefault(id) : null;
            List<int> Sorted(Func<CreateFahrtTeilnehmerDto, int?> placeOf)
                => [.. Enumerable.Range(0, passengers.Count).OrderBy(place => OrderKey(passengers[place] with { Reihenfolge = placeOf(passengers[place]) }))];

            var after = Sorted(passenger => passenger.Reihenfolge ?? PlaceBefore(passenger));
            return after.SequenceEqual(Sorted(PlaceBefore)) ? null : after;
        }

        // A date with a driver of its own, for example one who entered themselves, keeps that driver, unless the
        // dates changed on their own are included. A date without a driver has none to keep.
        public bool KeepsItsDriver(Fahrten ride)
            => ride != anchor && form.FahrerId != before.FahrerId && !includeChanged
               && ride.FahrerId is not null && ride.FahrerId != before.FahrerId && ride.FahrerId != form.FahrerId;

        public (FahrtMetaDto Fahrt, List<CreateFahrtTeilnehmerDto> Teilnehmer, List<int?> Places) For(Fahrten ride)
        {
            var days = (ride.Datum.Date - anchor.Datum.Date).Days;
            var (after, moved) = RideSeries.Shift(form, passengers, days);
            var meta = MetaOf(ride) with { InitiativeId = ride.InitiativeId };

            if (form.Titel != before.Titel) meta = meta with { Titel = after.Titel };
            if (form.Zielort != before.Zielort) meta = meta with { Zielort = after.Zielort };
            if (form.Fahrttyp != before.Fahrttyp) meta = meta with { Fahrttyp = after.Fahrttyp };
            if (form.Bemerkung != before.Bemerkung) meta = meta with { Bemerkung = after.Bemerkung };
            if (form.FahrerId != before.FahrerId && !KeepsItsDriver(ride)) meta = meta with { FahrerId = after.FahrerId };
            if (form.FahrzeugId != before.FahrzeugId) meta = meta with { FahrzeugId = after.FahrzeugId };
            if (!string.Equals(RideConflictService.NormalizeTour(form.Tour), RideConflictService.NormalizeTour(before.Tour), StringComparison.Ordinal))
                meta = meta with { Tour = after.Tour };
            if (IsDraft(form.Status) != IsDraft(before.Status)) meta = meta with { Status = after.Status };
            if (ClockOf(form.Startzeit, form.Datum) != ClockOf(before.Startzeit, before.Datum))
                meta = meta with { Startzeit = after.Startzeit };
            if (ClockOf(form.Endzeit, form.Datum) != ClockOf(before.Endzeit, before.Datum))
                meta = meta with { Endzeit = after.Endzeit, DatumBis = after.DatumBis };

            // In a theme ride the destination belongs to the ride: a new one is the destination of everybody, and
            // somebody new goes where this ride goes, which may differ from the ride of the form.
            var (result, places) = PassengersFor(ride, moved, IsThemeRide(meta.Fahrttyp) ? meta.Zielort : null, form.Zielort != before.Zielort);
            return (meta, result, places);
        }

        private (List<CreateFahrtTeilnehmerDto> Passengers, List<int?> Places) PassengersFor(
            Fahrten ride, List<CreateFahrtTeilnehmerDto> moved, string? themeDestination, bool isNewDestination)
        {
            CreateFahrtTeilnehmerDto ToDestination(CreateFahrtTeilnehmerDto passenger)
                => themeDestination is null ? passenger : passenger with { Zieladresse = themeDestination };

            var present = ride.Teilnehmer.OrderBy(passenger => passenger.Id).Select(RequestOf).ToList();
            var places = present.Select(_ => (int?)null).ToList();
            var placesInForm = present.Select(_ => (int?)null).ToList();
            var gone = new bool[present.Count];

            // Who of the form is who in the other ride, each one only once: as they were in the ride of the form,
            // and somebody new as entered now, so that nobody is there twice. Then those the form removes.
            var wanted = passengers.Select(request => request.Id is int id ? stored.Find(passenger => passenger.Id == id) ?? request : request).ToList();
            var removed = stored.Where(passenger => passengers.All(request => request.Id != passenger.Id)).ToList();
            var found = Match([.. wanted, .. removed], present, ride.Datum);

            foreach (var index in found.Skip(wanted.Count).OfType<int>())
                gone[index] = true;

            var added = new List<(CreateFahrtTeilnehmerDto Passenger, int Place)>();
            var before = present.ToList();
            if (isNewDestination) present = [.. present.Select(ToDestination)];
            for (var place = 0; place < passengers.Count; place++)
            {
                var earlier = passengers[place].Id is int id ? stored.Find(passenger => passenger.Id == id) : null;
                if (found[place] is int index)
                {
                    placesInForm[index] = place;
                    // In both rides: what the form changes for this passenger. Somebody new in the form who is
                    // already there stays as that ride has them.
                    if (earlier is not null)
                    {
                        present[index] = Merge(before[index], earlier, passengers[place], moved[place]);
                        if (isNewDestination) present[index] = ToDestination(present[index]);
                        present[index] = present[index] with { Rueckfahrt = WayBackFor(present[index], before[index], (earlier, passengers[place], moved[place])) };
                        places[index] = place;
                    }
                }
                else if (earlier is null)
                {
                    // New in the form, so new in the other ride too. Somebody who was there before and is missing
                    // in the other ride has been removed there or was never there: nothing to do.
                    var passenger = ToDestination(moved[place] with { Id = null, Reihenfolge = null });
                    added.Add((passenger with { Rueckfahrt = WayBackFor(passenger, null, (null, passengers[place], moved[place])) }, place));
                }
            }

            // Whom the form does not have goes to the new destination, too.
            for (var index = 0; index < present.Count; index++)
            {
                if (places[index] is null) present[index] = present[index] with { Rueckfahrt = WayBackFor(present[index], before[index], null) };
            }

            var result = present.Where((_, index) => !gone[index]).Concat(added.Select(item => item.Passenger)).ToList();
            List<int?> OfResult(List<int?> all) => [.. all.Where((_, index) => !gone[index]), .. added.Select(item => (int?)item.Place)];
            return (setsPlaces ? InOrder(result, OfResult(placesInForm)) : [.. result.Select(passenger => passenger with { Reihenfolge = null })], OfResult(places));
        }

        // Those of the form in its new order, then those only this ride has, in the order they are in there. If the form
        // keeps its order, everybody stays where they are.
        private List<CreateFahrtTeilnehmerDto> InOrder(List<CreateFahrtTeilnehmerDto> result, List<int?> resultPlaces)
        {
            var sorted = Enumerable.Range(0, result.Count)
                .OrderBy(index => order is not null && resultPlaces[index] is int place ? order.IndexOf(place) : int.MaxValue)
                .ThenBy(index => OrderKey(result[index]))
                .ToList();
            return [.. result.Select((passenger, index) => passenger with { Reihenfolge = sorted.IndexOf(index) + 1 })];
        }

        /// <summary>
        /// For each wanted passenger of the form the index of the same one among those present in another ride, or
        /// nothing. Of two who are alike the first entered is the first in the other ride, too, wherever they are in the
        /// form. The same regular passenger first, then the same name, where one of them may be a regular
        /// passenger and the other not; of two with the same name the one with the same pickup place and time, and
        /// of two without a name the one with the same phone number and aid, too.
        /// </summary>
        private List<int?> Match(List<CreateFahrtTeilnehmerDto> wanted, List<CreateFahrtTeilnehmerDto> present, DateTime presentDate)
        {
            bool IsSamePickupTime(CreateFahrtTeilnehmerDto who, CreateFahrtTeilnehmerDto other)
                => ClockOf(who.Startzeit, anchor.Datum) == ClockOf(other.Startzeit, presentDate);
            Func<CreateFahrtTeilnehmerDto, CreateFahrtTeilnehmerDto, bool>[] rules =
            [
                (who, other) => who.FahrgastId.HasValue && who.FahrgastId == other.FahrgastId,
                (who, other) => HasNoName(who) && HasNoName(other) && IsSamePickupPlace(who, other) && IsSamePickupTime(who, other)
                    && Text(who.Telefonnummer) == Text(other.Telefonnummer) && Text(who.Hilfsmittel) == Text(other.Hilfsmittel),
                (who, other) => IsSameName(who, other) && IsSamePickupPlace(who, other) && IsSamePickupTime(who, other),
                (who, other) => IsSameName(who, other) && (IsSamePickupPlace(who, other) || IsSamePickupTime(who, other)),
                IsSameName
            ];

            var found = wanted.Select(_ => (int?)null).ToList();
            var taken = new bool[present.Count];
            // Those of the form by age, then those new in it, then those it removes: somebody removed and entered again
            // is the same person.
            var byAge = Enumerable.Range(0, wanted.Count).OrderBy(index => index < passengers.Count ? wanted[index].Id ?? int.MaxValue : int.MaxValue).ToList();
            foreach (var rule in rules)
            {
                foreach (var index in byAge)
                {
                    for (var other = 0; found[index] is null && other < present.Count; other++)
                    {
                        if (!taken[other] && rule(wanted[index], present[other]))
                        {
                            found[index] = other;
                            taken[other] = true;
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// A passenger of another ride with what the form changes: from how the passenger was in the ride of the
        /// form to how the form has them now. Times are taken as clock times on the day of the other ride.
        /// </summary>
        private CreateFahrtTeilnehmerDto Merge(
            CreateFahrtTeilnehmerDto other, CreateFahrtTeilnehmerDto earlier, CreateFahrtTeilnehmerDto now, CreateFahrtTeilnehmerDto moved)
        {
            bool Changes(string? was, string? becomes) => Text(was) != Text(becomes);
            bool ChangesTime(DateTime? was, DateTime? becomes) => ClockOf(was, anchor.Datum) != ClockOf(becomes, anchor.Datum);

            var result = other;
            // Another person, or the same one saved as a regular passenger now. The address belongs to the master data.
            if (earlier.FahrgastId != now.FahrgastId || Changes(earlier.Vorname, now.Vorname) || Changes(earlier.Nachname, now.Nachname) || now.AlsStammgastSpeichern)
                result = result with { FahrgastId = now.FahrgastId, Vorname = now.Vorname, Nachname = now.Nachname, Adresse = now.Adresse, AlsStammgastSpeichern = now.AlsStammgastSpeichern };
            if (Changes(earlier.Zieladresse, now.Zieladresse)) result = result with { Zieladresse = now.Zieladresse };
            if (ChangesTime(earlier.Startzeit, now.Startzeit)) result = result with { Startzeit = moved.Startzeit };
            if (ChangesTime(earlier.Terminzeit, now.Terminzeit)) result = result with { Terminzeit = moved.Terminzeit };
            if (ChangesTime(earlier.Endzeit, now.Endzeit)) result = result with { Endzeit = moved.Endzeit };

            // What the earlier person had of their own in the other ride, such as a phone number or a way back, is
            // not passed on to somebody else: they take it as the form has it. For the way back see WayBackFor.
            if (TakesThePlace(other, earlier, now))
            {
                result = result with
                {
                    Telefonnummer = now.Telefonnummer, Abholadresse = now.Abholadresse, Hilfsmittel = now.Hilfsmittel,
                    Festnetznummer = now.Festnetznummer, Handynummer = now.Handynummer, Hinweise = now.Hinweise,
                    HatBegleitperson = now.HatBegleitperson
                };
            }

            if (Changes(earlier.Telefonnummer, now.Telefonnummer)) result = result with { Telefonnummer = now.Telefonnummer };
            if (Changes(earlier.Abholadresse, now.Abholadresse)) result = result with { Abholadresse = now.Abholadresse };
            if (Changes(earlier.Hilfsmittel, now.Hilfsmittel)) result = result with { Hilfsmittel = now.Hilfsmittel };
            if (Changes(earlier.Festnetznummer, now.Festnetznummer)) result = result with { Festnetznummer = now.Festnetznummer };
            if (Changes(earlier.Handynummer, now.Handynummer)) result = result with { Handynummer = now.Handynummer };
            if (Changes(earlier.Hinweise, now.Hinweise)) result = result with { Hinweise = now.Hinweise };
            if (earlier.HatBegleitperson != now.HatBegleitperson) result = result with { HatBegleitperson = now.HatBegleitperson };

            return result;
        }

        // Without a name, another phone number may be another person.
        private static bool TakesThePlace(CreateFahrtTeilnehmerDto other, CreateFahrtTeilnehmerDto earlier, CreateFahrtTeilnehmerDto now)
            => IsSomebodyElse(earlier, now) || (HasNoName(earlier) && Text(earlier.Telefonnummer) != Text(other.Telefonnummer));

        /// <summary>
        /// The way back in the other ride, where "now" already has its way there. An address that is the one of the way
        /// there goes along with it (F08), as in the form. One that the other ride has of its own stays, unless the form
        /// chooses another one. "other" is missing for somebody new, "changed" for somebody the form does not have.
        /// </summary>
        private CreateRueckfahrtDto? WayBackFor(
            CreateFahrtTeilnehmerDto now, CreateFahrtTeilnehmerDto? other,
            (CreateFahrtTeilnehmerDto? Earlier, CreateFahrtTeilnehmerDto Now, CreateFahrtTeilnehmerDto Moved)? changed)
        {
            var kept = other?.Rueckfahrt;
            var (start, destination) = (StartOf(other), DestinationOf(other));
            var earlier = changed?.Earlier;
            // Somebody else keeps the times of the other ride, as on the way there, and its start if that is where the
            // way there still ends.
            if (other is not null && earlier is not null && TakesThePlace(other, earlier, changed!.Value.Now))
            {
                if (earlier.Rueckfahrt is null) kept = null;
                if (kept is null || start is not { GoesAlong: true } along || Text(along.Address) != Text(now.Zieladresse)) start = null;
                destination = null;
            }
            // The other ride has none, and the form does not add one.
            else if (kept is null && other is not null && earlier?.Rueckfahrt is not null)
            {
                return null;
            }

            if (changed?.Now.Rueckfahrt is not { } chosen || changed.Value.Moved.Rueckfahrt is not { } moved)
            {
                return kept is null || earlier?.Rueckfahrt is not null ? null : kept with
                {
                    Abholadresse = PlaceFor(now.Zieladresse, start, null, null), Zieladresse = PlaceFor(now.Abholadresse, destination, null, null)
                };
            }

            // The times of a way back that the form adds belong together, so an arrival that is left empty there is empty.
            DateTime? TimeOf(Func<CreateRueckfahrtDto, DateTime?> time)
                => kept is null || earlier?.Rueckfahrt is not { } wayBack || ClockOf(time(wayBack), anchor.Datum) != ClockOf(time(chosen), anchor.Datum)
                    ? time(moved)
                    : time(kept);

            return new CreateRueckfahrtDto(
                PlaceFor(now.Zieladresse, start, StartOf(earlier), StartOf(changed.Value.Now)),
                PlaceFor(now.Abholadresse, destination, DestinationOf(earlier), DestinationOf(changed.Value.Now)),
                TimeOf(wayBack => wayBack.Startzeit), TimeOf(wayBack => wayBack.Endzeit));
        }

        // An address of the way back with the one of the way there that it goes along with.
        private readonly record struct ReturnPlace(string WayThere, string Address)
        {
            public bool GoesAlong => Text(WayThere) == Text(Address);
        }

        private static ReturnPlace? StartOf(CreateFahrtTeilnehmerDto? passenger)
            => passenger?.Rueckfahrt is { } back ? new(passenger.Zieladresse, back.Abholadresse) : null;

        private static ReturnPlace? DestinationOf(CreateFahrtTeilnehmerDto? passenger)
            => passenger?.Rueckfahrt is { } back ? new(passenger.Abholadresse, back.Zieladresse) : null;

        // "other" is the one of the other ride, "earlier" and "now" are those of the form before and after its change.
        private static string PlaceFor(string wayThere, ReturnPlace? other, ReturnPlace? earlier, ReturnPlace? now)
        {
            var isChanged = now is not null && Text(earlier?.Address) != Text(now.Value.Address);
            // The form may also leave an address behind that went along before.
            var isLeftBehind = earlier is { GoesAlong: true } && now is { GoesAlong: false };
            if (now is { GoesAlong: false } chosen && (isChanged || other is null))
                return chosen.Address;

            var isPutBack = isChanged && earlier is { GoesAlong: false };
            return other is { } own && !isPutBack && (!own.GoesAlong || isLeftBehind) ? own.Address : wayThere;
        }

        // As IsSomebodyElse for a stored passenger: a corrected first or last name is the same person, somebody chosen
        // from the list of regular passengers with another whole name is not. Here more depends on it, so small
        // letters, both names the wrong way round and a name entered later count as the same person, too.
        internal static bool IsSomebodyElse(CreateFahrtTeilnehmerDto earlier, CreateFahrtTeilnehmerDto now)
        {
            if (HasNoName(earlier))
                return false;

            if (earlier.FahrgastId.HasValue && now.FahrgastId.HasValue)
                return earlier.FahrgastId != now.FahrgastId;

            if (now.FahrgastId.HasValue)
                return !string.Equals(FullName(Text(earlier.Vorname), Text(earlier.Nachname)), FullName(Text(now.Vorname), Text(now.Nachname)),
                    StringComparison.OrdinalIgnoreCase);

            var was = FirstAndLastName(earlier.Vorname, earlier.Nachname);
            var isNow = FirstAndLastName(now.Vorname, now.Nachname);
            bool IsSame(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
            return !IsSame(was.First, isNow.First) && !IsSame(was.Last, isNow.Last)
                && !(IsSame(was.First, isNow.Last) && IsSame(was.Last, isNow.First));
        }

        private static bool HasNoName(CreateFahrtTeilnehmerDto passenger)
            => !passenger.FahrgastId.HasValue && Text($"{passenger.Vorname}{passenger.Nachname}").Length == 0;

        // Two regular passengers of the same name are two people.
        private static bool IsSameName(CreateFahrtTeilnehmerDto first, CreateFahrtTeilnehmerDto second)
            => !(first.FahrgastId.HasValue && second.FahrgastId.HasValue && first.FahrgastId != second.FahrgastId)
               && string.Equals(Text(first.Vorname), Text(second.Vorname), StringComparison.OrdinalIgnoreCase)
               && string.Equals(Text(first.Nachname), Text(second.Nachname), StringComparison.OrdinalIgnoreCase);

        private static bool IsSamePickupPlace(CreateFahrtTeilnehmerDto first, CreateFahrtTeilnehmerDto second)
            => string.Equals(Text(first.Abholadresse), Text(second.Abholadresse), StringComparison.OrdinalIgnoreCase);

        private static string Text(string? value) => (value ?? string.Empty).Trim();

        // The time after midnight of the ride's date, or nothing. See MetaOf for a draft without departure.
        internal static TimeSpan? ClockOf(DateTime? time, DateTime date)
            => time is { } value && value != default ? value - date.Date : null;
    }

    private static FahrtMetaDto MetaOf(Fahrten ride) => new(
        ride.Titel, ride.Datum, ride.DatumBis, ride.Zielort, ride.Fahrttyp,
        // A draft without departure is kept at midnight of its day, see ApplyRideMetadata.
        IsDraft(ride.Status) && ride.Startzeit == ride.Datum.Date ? default : ride.Startzeit,
        ride.Endzeit, ride.Bemerkung, IsDraft(ride.Status) ? "Gespeichert" : ride.Status,
        ride.FahrerId, ride.FahrzeugId, ride.InitiativeId, ride.Tour);

    // A passenger as the form would send it unchanged.
    private static CreateFahrtTeilnehmerDto RequestOf(FahrtTeilnehmer passenger)
    {
        var segment = FirstSegment(passenger);
        var wayBack = WayBack(passenger);
        return new CreateFahrtTeilnehmerDto(
            passenger.FahrgastId, passenger.Vorname, passenger.Nachname, passenger.Adresse, passenger.Telefonnummer, false,
            segment?.Abholadresse ?? string.Empty, segment?.Zieladresse ?? string.Empty, segment?.Startzeit, segment?.Endzeit,
            segment?.Reihenfolge, segment?.Status, passenger.HatBegleitperson, passenger.Hilfsmittel, segment?.Terminzeit,
            wayBack is null ? null : new CreateRueckfahrtDto(wayBack.Abholadresse, wayBack.Zieladresse, wayBack.Startzeit, wayBack.Endzeit),
            passenger.Id, passenger.Festnetznummer, passenger.Handynummer, passenger.Hinweise);
    }

    // Whether a change of one ride makes it differ from its series. Check marks do not, and neither does the driver:
    // a change of the series leaves a driver of its own where it is, see SeriesChange.KeepsItsDriver.
    private static string SeriesFingerprint(Fahrten ride) => JsonSerializer.Serialize(new
    {
        Fahrt = MetaOf(ride) with { Status = IsDraft(ride.Status) ? "Entwurf" : "Geplant", InitiativeId = null, FahrerId = null },
        // In the order they are shown in, so another order is a change and numbers that keep it are not.
        Teilnehmer = ride.Teilnehmer.Select(RequestOf).OrderBy(OrderKey)
            .Select(passenger => passenger with { Reihenfolge = null, Status = null, Adresse = null })
    });

    private static (int, DateTime, string, string, int) OrderKey(CreateFahrtTeilnehmerDto passenger)
        => PassengerOrder.Of(passenger.Reihenfolge, passenger.Startzeit, passenger.Nachname, passenger.Vorname, passenger.Id);

    private static void MarkChangedOnItsOwn(Fahrten ride, string? before)
    {
        if (before is not null && before != SeriesFingerprint(ride))
        {
            ride.SerieEinzelnGeaendert = true;
        }
    }
}
