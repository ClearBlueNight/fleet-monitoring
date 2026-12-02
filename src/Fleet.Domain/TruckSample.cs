namespace Fleet.Domain;

public sealed record GeoPosition(double Lat, double Lon, int Heading);
public sealed record EngineReading(double TempC, int Rpm, double OilPressureBar, double EngineHours);
public sealed record FuelReading(double LevelPct, double RateLph, double UsedL, double OdometerKm);

public sealed record TruckSample(
    DateTimeOffset EventTime,
    GeoPosition Position,
    double SpeedKmh,
    bool EngineOn,
    EngineReading Engine,
    FuelReading Fuel,
    double AccelMs2
)
{
    public bool Idling => EngineOn && SpeedKmh < StatusRules.MovingTresholdKmh;
}