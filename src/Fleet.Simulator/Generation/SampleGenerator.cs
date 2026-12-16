using System.Diagnostics.CodeAnalysis;
using Fleet.Contracts.Ingestion;
using Fleet.Simulator.Timeline;

namespace Fleet.Simulator.Generation;

public sealed class SampleGenerator
{
    public static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(10);

    private const double RampSeconds = 120; // speeding up / slowing down at the ends of a drive
    private const double IdleAtStopSeconds = 300; // engine idles 5 min at breaks and loading, then off
    private const double IdleLitersPerHour = 6.0;
    private const double TankUsableLiters = 480; // refuel after 480 L: the level goes 100% -> 20% -> 100%
    private const double TankCapacityLiters = 600;
    private const double HarshBrakingChance = 1.0 / 1500; // per driving sample
    private const double GpsJitterDegrees = 0.00002; // about 2 metres

    private readonly TruckProfile _profile;
    private readonly TruckTimeline _timeline;
    private readonly double[] _engineHoursAtSegmentStart;
    private readonly double[] _idleHoursAtSegmentStart;
    private readonly double _phaseA;
    private readonly double _phaseB;

    public SampleGenerator(TruckProfile profile, TruckTimeline timeline)
    {
        _profile = profile;
        _timeline = timeline;

        _phaseA = 2 * Math.PI * Noise.Unit(profile.Seed, 0, 100);
        _phaseB = 2 * Math.PI * Noise.Unit(profile.Seed, 0, 101);

        var segments = timeline.Segments;
        _engineHoursAtSegmentStart = new double[segments.Count];
        _idleHoursAtSegmentStart = new double[segments.Count];
        double engineHours = 0;
        double idleHours = 0;
        for(var i = 0; i < segments.Count; i++)
        {
            _engineHoursAtSegmentStart[i] = engineHours;
            _idleHoursAtSegmentStart[i] = idleHours;
            var seconds = (segments[i].End - segments[i].Start).TotalSeconds;
            engineHours += EngineOnSeconds(segments[i], seconds) / 3600;
            idleHours += IdleSeconds(segments[i], seconds) / 3600;
        }
    }

    public SampleDto Generate(DateTimeOffset t)
    {
        var moment = _timeline.StateAt(t);
        var segment = _timeline.Segments[moment.SegmentIndex];
        var elapsed = (t - segment.Start).TotalSeconds;
        var tick = t.ToUnixTimeSeconds() / (long)SampleInterval.TotalSeconds;
        var seconds = t.ToUnixTimeMilliseconds() / 1000.0;
        var seed = _profile.Seed;

        var speed = SpeedKmh(moment, t);
        var previousSpeed = SpeedAt(t - SampleInterval);
        var accel = (speed - previousSpeed) / 3.6 / SampleInterval.TotalSeconds;

        var harshBraking = moment.Activity == Activity.Driving && speed > 30 && Noise.Unit(seed, tick, 1) < HarshBrakingChance;
        if(harshBraking)
        {
            accel = -(3.5 + 2.0 * Noise.Unit(seed, tick, 2));
            speed = Math.Max(0, speed - 20);
        }

        var engineOn = moment.Activity switch
        {
            Activity.Driving => true,
            Activity.DailyRest => false,
            _ => elapsed < IdleAtStopSeconds
        };

        var rpm = !engineOn ? 0
            : speed < 3 ? 650 + 40 * Noise.Unit(seed, tick, 3)
            : 900 + 8.0 * speed + 60 * (Noise.Unit(seed, tick, 3) - 0.5);

        double temperature;
        if(!engineOn) temperature = 35;
        else if (moment.Activity == Activity.Driving)
        {
            var target = 84 + 8 * (speed / Math.Max(1, moment.CruiseSpeedKmh)) + 
                        1.5 * Math.Sin(2 * Math.PI * seconds / 600 + _phaseB);
            temperature = 35 + (target - 35) * (1 - Math.Exp(-elapsed / 600));
        }
        else temperature = 80;

        var oilPressure = !engineOn ? 0
            : Math.Clamp(1.2 + 0.0016 * rpm + 0.25 * (Noise.Unit(seed, tick, 4) - 0.5), 0, 10);

        var odometerKm = _profile.BaseOdometerKm + moment.OdometerKm;
        var engineHours = _profile.BaseEngineHours + _engineHoursAtSegmentStart[moment.SegmentIndex] + EngineOnSeconds(segment, elapsed) / 3600;

        var idleHours = _idleHoursAtSegmentStart[moment.SegmentIndex] + IdleSeconds(segment, elapsed) / 3600;
        var fuelUsedL = moment.OdometerKm * _profile.LitersPer100Km / 100 + idleHours * IdleLitersPerHour;
        var fuelLevelPct = 100 - (fuelUsedL % TankUsableLiters) / TankCapacityLiters * 100;

        var fuelRateLph = !engineOn ? 0
            : speed < 3 ? IdleLitersPerHour
            : speed * _profile.LitersPer100Km / 100;

        var lat = moment.Lat + (Noise.Unit(seed, tick, 5) - 0.5) * 2 * GpsJitterDegrees;
        var lon = moment.Lon + (Noise.Unit(seed, tick, 6) - 0.5) * 2 * GpsJitterDegrees;

        if (moment.Heading < 0 || moment.Heading > 359)
        {
            throw new Exception(
                $"Invalid heading: {moment.Heading}, " +
                $"at {t:u}, activity: {moment.Activity}, " +
                $"segment: {moment.SegmentIndex}, " +
                $"leg: {moment.LegIndex}"
            );
        }

        return new SampleDto(
            t,
            new PositionDto(Math.Round(lat, 6), Math.Round(lon, 6), moment.Heading),
            Math.Round(speed, 1),
            engineOn,
            new EngineDto(Math.Round(temperature, 1), (int)Math.Round(rpm), Math.Round(oilPressure, 2), Math.Round(engineHours, 3)),
            new FuelDto(Math.Round(fuelLevelPct, 1), Math.Round(fuelRateLph, 1), Math.Round(fuelUsedL, 2), Math.Round(odometerKm, 2)),
            Math.Round(accel, 2)
        );
    }

    private double SpeedAt(DateTimeOffset when)
    {
        var clamped = when < _timeline.Start ? _timeline.Start : when;
        return SpeedKmh(_timeline.StateAt(clamped), clamped); 
    }

    private double SpeedKmh(TruckMoment moment, DateTimeOffset t)
    {
        if(moment.Activity != Activity.Driving) return 0;

        var sinceStart = (t - moment.SegmentStart).TotalSeconds;
        var untilEnd = (moment.SegmentEnd - t).TotalSeconds;
        var ramp = Math.Min(1.0, Math.Min(sinceStart, untilEnd) / RampSeconds);

        var seconds = t.ToUnixTimeMilliseconds() / 1000.0;
        var variation = 6 * Math.Sin(2 * Math.PI * seconds / 900 + _phaseA) +
                        3 * Math.Sin(2 * Math.PI * seconds / 211 + _phaseB);

        return Math.Clamp((moment.CruiseSpeedKmh + variation) * ramp, 0, 110);
    }

    private static double EngineOnSeconds(Segment segment, double elapsedSeconds) => segment.Activity switch
    {
        Activity.Driving => elapsedSeconds,
        Activity.DailyRest => 0,
        _ => Math.Min(elapsedSeconds, IdleAtStopSeconds)
    };

    private static double IdleSeconds(Segment segment, double elapsedSeconds) => 
        segment.Activity == Activity.Driving ? 0 : EngineOnSeconds(segment, elapsedSeconds);
}