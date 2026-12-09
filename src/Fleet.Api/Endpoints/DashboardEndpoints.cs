using Fleet.Api.Security;
using Fleet.Application.Abstractions;
using Fleet.Contracts.Dashboard;
using Grpc.Core;

namespace Fleet.Api.Endpoints;

public static class DashboardEndpoints
{
    private static readonly TimeSpan MaxPositionRange = TimeSpan.FromDays(7);
    private static readonly TimeSpan MaxTelemetryRange = TimeSpan.FromDays(31);
    public static void MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        var company = app.MapGroup("/api/v1/companies/{companyId:guid}")
            .RequireAuthorization("Dashboard")
            .AddEndpointFilter<CompanyRouteFilter>();

        // Redis - live states
        company.MapGet("/fleet/stats", 
            async (Guid companyId, ILiveStateReader live, CancellationToken ct) =>
            {
                var counts = await live.GetStatusCountsAsync(companyId, ct);
                var byStatus = counts.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
                return Results.Ok(new FleetStatsDto(byStatus, byStatus.Values.Sum()));
            });

        company.MapGet("/trucks/{truckId:guid}",
            async (Guid companyId, Guid truckId, ILiveStateReader live, CancellationToken ct) =>
            {
                var s = await live.GetTruckAsync(companyId, truckId, ct);
                return s is null
                    ? Results.Problem(statusCode: 404, title: "Truck not found", detail: "No live state exists for this truck.")
                    : Results.Ok(new TruckStateDto(s.TruckId, s.Lat, s.Lon, s.Heading, s.SpeedKmh, s.EngineOn, s.status.ToString(), s.LastEventTime));
            });
 
        // Cassandra - previous locations 
        company.MapGet("/trucks/{truckId:guid}/positions", 
            async (Guid companyId, Guid truckId, DateTimeOffset from, DateTimeOffset to, int? pageSize, 
                    string? pageToken, IGpsHistoryReader reader, CancellationToken ct) =>
            {
                if(ValidateRange(from, to, MaxPositionRange) is { } bad) return bad;

                try
                {
                    var page = await reader.GetPositionsAsync(
                        companyId, truckId, from, to, Math.Clamp(pageSize ?? 500, 1, 1000), pageToken, ct
                    );

                    return Results.Ok(new GpsPageDto(
                        page.Points.Select(p => new GpsPointDto(p.Time, p.Lat, p.Lon, p.Heading)).ToList(),
                        page.NextPageToken
                    ));


                } 
                catch (ArgumentException ex) when (ex.ParamName == "token")
                {
                    return BadRequest("Invalid page token", "The 'pageToken' is not valid.");
                }
            });

        // InfluxDB - Telemetry
        company.MapGet("/trucks/{truckId:guid}/telemetry/engine",
            async (Guid companyId, Guid truckId, DateTimeOffset from, DateTimeOffset to, int? maxPoints, 
                    ITelemetryReader reader, CancellationToken ct) =>
            {
                if (ValidateRange(from, to, MaxTelemetryRange) is { } bad) return bad;

                var buckets = await reader.GetEngineSeriesAsync(
                    companyId, truckId, from, to, Math.Clamp(maxPoints ?? 800, 10, 2000), ct);

                return Results.Ok(buckets.Select(b => new EngineBucketDto(
                    b.Time, b.AvgTempC, b.MinTempC, b.MaxTempC, b.AvgRpm, b.AvgOilPressureBar)));
            });
    }

    private static IResult? ValidateRange(DateTimeOffset from, DateTimeOffset to, TimeSpan max)
    {
        if (to <= from) return BadRequest("Invalid range", "'to' must be later than 'from'.");
        if (to - from > max)
            return BadRequest("Range too large", $"At most {max.TotalDays:0} days per request.");
        return null;
    }

    private static IResult BadRequest(string title, string detail) =>
        Results.Problem(statusCode: 400, title: title, detail: detail);
}