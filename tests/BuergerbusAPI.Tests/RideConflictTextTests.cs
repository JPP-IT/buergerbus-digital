using BuergerbusAPI.DTOs;
using BuergerbusAPI.Services;
using Xunit;

namespace BuergerbusAPI.Tests;

/// <summary>What a driver is asked before taking a ride in spite of an overlap, and what the disposition reads about it.</summary>
[Trait("Bereich", "Fahrten")]
[Trait("Anforderung", "F18")]
public sealed class RideConflictTextTests
{
    private const string Ride = RideConflictService.Driver;
    private const string Absence = RideConflictService.Absence;
    private const string Tour = RideConflictService.Vehicle;
    private static readonly DateTime Day = new(2035, 5, 10);

    // The hints of an absence name its kind, for the driver and for whoever plans.
    private static List<RideOverlapDto> Overlaps(params string[] kinds)
        => [.. kinds.Select((kind, index) => new RideOverlapDto(kind, "Du bist am 10.05.2035 abwesend (Krank).", kind == Absence ? null : index + 1, Day, Day.AddDays(1)))];

    // One sentence above the list, about what weighs most: the driver cannot be in two places.
    [Theory]
    [InlineData("Du bist in diesem Zeitraum bereits eingeplant.", "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.", Ride)]
    [InlineData("Du bist in diesem Zeitraum bereits eingeplant.", "Der ausgewählte Fahrer ist in diesem Zeitraum bereits eingeplant.", Tour, Absence, Ride)]
    [InlineData("Du bist in diesem Zeitraum abwesend.", "Der ausgewählte Fahrer ist in diesem Zeitraum abwesend.", Absence)]
    [InlineData("Du bist in diesem Zeitraum abwesend.", "Der ausgewählte Fahrer ist in diesem Zeitraum abwesend.", Tour, Absence)]
    [InlineData("In derselben Tour ist schon ein anderer Fahrer eingeplant.", "In derselben Tour ist schon ein anderer Fahrer eingeplant.", Tour)]
    public void TheQuestionSpeaksToTheDriverOrToThePlanner(string toDriver, string toPlanner, params string[] kinds)
    {
        Assert.Equal(toDriver, RideConflictService.SummaryForDriver(Overlaps(kinds), isSelf: true));
        Assert.Equal(toPlanner, RideConflictService.SummaryForDriver(Overlaps(kinds)));
    }

    [Theory]
    [InlineData("eine andere Fahrt dieses Fahrers", Ride)]
    [InlineData("eine Abwesenheit dieses Fahrers", Absence)]
    [InlineData("ein anderer Fahrer in derselben Tour", Tour)]
    // Each kind once, however often and in whatever order it was found.
    [InlineData("eine andere Fahrt dieses Fahrers, eine Abwesenheit dieses Fahrers, ein anderer Fahrer in derselben Tour", Tour, Absence, Ride, Ride, Absence)]
    public void TheDispositionReadsWhatTheDriverHasConfirmed(string found, params string[] kinds)
        => Assert.Equal($"Achtung, in dieser Zeit ist schon eingetragen: {found}. Die Übernahme wurde trotzdem bestätigt. Bitte prüfe die Planung.",
            RideConflictService.NoteForDisposition(Overlaps(kinds)));

    [Fact]
    public void TheDispositionReadsThatNothingWasFound()
        => Assert.Equal("Beim Übernehmen wurde keine Überschneidung gefunden.", RideConflictService.NoteForDisposition([]));
}
