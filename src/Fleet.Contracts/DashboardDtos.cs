namespace Fleet.Contracts.Dashboard;

public sealed record TruckStateDto(
    Guid TruckId, double Lat, double Lon, int Heading, double SpeedKmh, bool EngineOn, string Status, DateTimeOffset LastEventTime);

public sealed record FleetStatsDto(IReadOnlyDictionary<string, long> TrucksByStatus, long Total);
public sealed record GpsPointDto(DateTimeOffset Time, double Lat, double Lon, int Heading);
public sealed record GpsPageDto(IReadOnlyList<GpsPointDto> Points, string? NextPageToken);

public sealed record EngineBucketDto(
    DateTimeOffset Time, double AvgTempC, double MinTempC, double MaxTempC, double AvgRpm, double AvgOilPressureBar);
    