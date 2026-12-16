using Fleet.Domain;

namespace Fleet.Application.Ingestion;

public static class SampleValidator
{
    public static string? Validate(TruckSample s, DateTimeOffset earliestAllowed)
    {
        if(!double.IsFinite(s.Position.Lat) || !double.IsFinite(s.Position.Lon) || !double.IsFinite(s.SpeedKmh) ||
           !double.IsFinite(s.Engine.TempC) || !double.IsFinite(s.AccelMs2))
            return "invalid_number";

        if(s.EventTime < earliestAllowed) return "too_old";
        if(s.Position.Lat is < -90 or > 90) return "invalid_lat";
        if(s.Position.Lon is < -180 or > 180) return "invalid_lon";
        if(s.Position.Heading is < 0 or > 359) return "invalid_heading";
        if(s.SpeedKmh is < 0 or > 200) return "invalid_speed";
        if(s.Engine.TempC is < -40 or > 150) return "invalid_engine_temp";
        if(s.Engine.Rpm is < 0 or > 4000) return "invalid_rpm";
        if(s.Engine.OilPressureBar is < 0 or > 10) return "invalid_oil_pressure";
        if(s.Fuel.LevelPct is < 0 or > 100) return "invalid_fuel_level";
        return null; 
    }
}