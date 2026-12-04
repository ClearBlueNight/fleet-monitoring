using Fleet.Contracts.Ingestion;
using Fleet.Domain;

namespace Fleet.Application.Ingestion;

public static class SampleMapper
{
    public static TruckSample ToDomain(SampleDto d) => new(
        d.EventTime.ToUniversalTime(),
        new GeoPosition(d.Position.Lat, d.Position.Lon, d.Position.Heading),
        d.SpeedKmh,
        d.EngineOn,
        new EngineReading(d.Engine.TempC, d.Engine.Rpm, d.Engine.OilPressureBar, d.Engine.EngineHours),
        new FuelReading(d.Fuel.LevelPct, d.Fuel.RateLph, d.Fuel.UsedL, d.Fuel.OdometerKm),
        d.AccelMs2
    );
}