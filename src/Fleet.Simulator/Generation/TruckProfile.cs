namespace Fleet.Simulator.Generation;

public sealed record TruckProfile(
    Guid CompanyId,
    Guid TruckId,
    string Name,
    string RouteName,
    double CruiseSpeedKmh,
    double LitersPer100Km,
    double BaseOdometerKm,
    double BaseEngineHours,
    ulong Seed
);