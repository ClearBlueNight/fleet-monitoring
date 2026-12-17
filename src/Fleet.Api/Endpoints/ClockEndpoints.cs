using Fleet.Application.Abstractions;
using Fleet.Contracts.Clock;
using Fleet.Domain;

namespace Fleet.Api.Endpoints;

public static class ClockEndpoints
{
    // Years 2000 to 2100, in milliseconds since 1970.
    private const long MinSimTimeMs = 946_684_800_000;
    private const long MaxSimTimeMs = 4_102_444_800_000;
    private const double MaxSpeed = 1000;

    public static void MapClockEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/ingest/v1/clock",
            async (ClockHeartbeatRequest request, ISimulationClockStore store, TimeProvider time, CancellationToken ct) =>
            {
                // Enum.TryParse accepts numbers such as "7" as well, so the IsDefined check matters.
                if (!Enum.TryParse<ClockState>(request.State, ignoreCase: true, out var state) || 
                    !Enum.IsDefined(state) || state == ClockState.None)
                    return Results.Problem(statusCode: 400, title: "Invalid state", 
                        detail: "State must be Backfilling, Running, Paused or Stopped.");

                if (!double.IsFinite(request.Speed) || request.Speed < 0 || request.Speed > MaxSpeed)
                    return Results.Problem(statusCode: 400, title: "Invalid speed", 
                        detail: $"Speed must be between 0 and {MaxSpeed}.");

                if (request.SimTimeMs is < MinSimTimeMs or > MaxSimTimeMs)
                    return Results.Problem(statusCode: 400, title: "Invalid simulation time", 
                        detail: "simTimeMs must be milliseconds since 1970, between the years 2000 and 2100.");

                await store.SetAsync(new ClockSnapshot(
                    DateTimeOffset.FromUnixTimeMilliseconds(request.SimTimeMs),
                    request.Speed,
                    time.GetUtcNow(),               // the server's arrival time, never the client's
                    state), ct);

                return Results.NoContent(); 
            })
            .RequireAuthorization("Ingest");

            // Anyone with a dashboard key asks what time it is in the simulation.
            app.MapGet("/api/v1/clock",
            async (ISimulationClockStore store, TimeProvider time, CancellationToken ct) =>
            {
                var reading = SimulationClock.Read(await store.GetAsync(ct), time.GetUtcNow());
                return Results.Ok(new ClockDto(reading.SimNow, reading.Speed, reading.State.ToString(), reading.Stale));
            })
            .RequireAuthorization("Dashboard");
    }
}