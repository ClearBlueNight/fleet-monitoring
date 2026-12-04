namespace Fleet.Application.Abstractions;

public sealed record GpsPoint(DateTimeOffset Time, double Lat, double Lon, int Heading);
public sealed record GpsPage(IReadOnlyList<GpsPoint> Points, string? NextPageToken);

public interface IGpsHistoryReader
{
    Task<GpsPage> GetPositionsAsync(Guid companyId, Guid truckId, DateTimeOffset from, DateTimeOffset to, 
        int pageSize, string? pageToken, CancellationToken ct);
}

public sealed record EngineBucket(
    DateTimeOffset Time, double AvgTempC, double MinTempC, double MaxTempC, double AvgRpm, double AvgOilPressureBar);

public interface ITelemetryReader
{
    Task<IReadOnlyList<EngineBucket>> GetEngineSeriesAsync(
        Guid companyId, Guid truckId, DateTimeOffset from, DateTimeOffset to, int maxPoints, CancellationToken ct);
}

