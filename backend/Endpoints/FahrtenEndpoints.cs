namespace BuergerbusAPI.Endpoints;

public static partial class FahrtenEndpoints
{
    public static IEndpointRouteBuilder MapFahrtenEndpoints(this IEndpointRouteBuilder app)
    {
        MapReadEndpoints(app);
        MapHistoryEndpoints(app);
        MapCalendarEndpoints(app);
        MapOccupancyEndpoints(app);
        MapBlockedPeriodEndpoints(app);
        MapWriteEndpoints(app);
        MapPassengerEndpoints(app);
        MapAssignmentEndpoints(app);
        MapCompletionEndpoints(app);
        MapSeriesEndpoints(app);
        MapRentalRequestEndpoints(app);

        return app;
    }
}
