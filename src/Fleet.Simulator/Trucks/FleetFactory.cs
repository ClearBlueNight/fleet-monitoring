using Fleet.Simulator.Generation;
using Fleet.Simulator.Routes;
using Fleet.Simulator.Timeline;

namespace Fleet.Simulator.Trucks;

public sealed record SimulatedTruck(TruckProfile Profile, TruckTimeline Timeline, SampleGenerator Generator);

public static class FleetFactory
{
    public static readonly Guid[] CompanyIds =
    [
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        Guid.Parse("33333333-3333-3333-3333-333333333333"),
    ];

    public const int DefaultTrucksPerCompany = 8;

    public static IReadOnlyList<Route> LoadRoutes(string directory) =>
        Directory.GetFiles(directory, "*.json")
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(OsrmRouteLoader.Load)
            .ToList();
    
    public static IReadOnlyList<SimulatedTruck> Create(IReadOnlyList<Route> routes, 
        DateTimeOffset epoch, TimeSpan horizon, int trucksPerCompany = DefaultTrucksPerCompany)
    {
        if(routes.Count == 0)
            throw new ArgumentException("At least one route is required.", nameof(routes));

        var trucks = new List<SimulatedTruck>();

        for(var c = 0; c < CompanyIds.Length; c++)
        {
            for(var n = 1; n <= trucksPerCompany; n++)
            {
                var seed = (ulong)((c + 1) * 1000 + n);
                var route = routes[(c * trucksPerCompany + n - 1) % routes.Count];
                
                var profile = new TruckProfile(
                    CompanyId: CompanyIds[c],
                    TruckId: Guid.Parse($"{c + 1:D8}-0000-0000-0000-{n:D12}"),
                    Name: $"TR-{c + 1}{n:D2}",
                    RouteName: route.Name,
                    CruiseSpeedKmh: Math.Round(74 + 10 * Noise.Unit(seed, 0, 1), 1),
                    LitersPer100Km: Math.Round(30 + 8 * Noise.Unit(seed, 0, 2), 1),
                    BaseOdometerKm: Math.Round(80_000 + 300_000 * Noise.Unit(seed, 0, 3)),
                    BaseEngineHours: Math.Round(2_000 + 6_000 * Noise.Unit(seed, 0, 4)),
                    Seed: seed
                );

                var timeline = new TruckTimeline(route, epoch, horizon, profile.CruiseSpeedKmh);
                trucks.Add(new SimulatedTruck(profile, timeline, new SampleGenerator(profile, timeline)));
            }
        }

        return trucks;
    }
}