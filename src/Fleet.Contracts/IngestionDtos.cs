namespace Fleet.Contracts.Ingestion;

public sealed record PositionDto(double Lat, double Lon, int Heading);
public sealed record EngineDto(double TempC, int Rpm, double OilPressureBar, double EngineHours);
public sealed record FuelDto(double LevelPct, double RateLph, double UsedL, double OdometerKm);
public sealed record SampleDto(
    DateTimeOffset EventTime,
    PositionDto Position,
    double SpeedKmh,
    bool EngineOn,
    EngineDto Engine,
    FuelDto Fuel,
    double AccelMs2
);

public sealed record IngestSamplesRequest(bool IsBackfill, IReadOnlyList<SampleDto> Samples);
public sealed record RejectedSampleDto(int Index, string Reason);
public sealed record IngestSamplesResponse(
    int Accepted,
    int SkippedForLiveState,
    IReadOnlyList<RejectedSampleDto> Rejected);
