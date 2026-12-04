namespace Fleet.Domain;

public sealed record TruckLiveState( 
    Guid TruckId, double Lat, double Lon, int Heading, double SpeedKmh, bool EngineOn, TruckStatus status, DateTimeOffset LastEventTime 
);

