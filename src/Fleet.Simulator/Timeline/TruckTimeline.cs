using Fleet.Simulator.Routes;

namespace Fleet.Simulator.Timeline;

public enum Activity { Driving, Break, DailyRest, Unloading, Loading};

public sealed record Segment(
    DateTimeOffset Start,
    DateTimeOffset End,
    Activity Activity,
    int LegIndex,
    bool Reverse,
    double FromKm,
    double ToKm,
    double OdometerAtStartKm
);

public sealed record TruckMoment(
    Activity Activity,
    double Lat,
    double Lon, 
    int Heading,
    double CruiseSpeedKmh,
    double OdometerKm,
    int LegIndex,
    DateTimeOffset SegmentStart,
    DateTimeOffset SegmentEnd,
    int SegmentIndex
);

public sealed class TruckTimeline
{
    private const double BreakAfterHours = 4.5;
    private const double RestAfterHours = 9.0;
    private const double Epsilon = 1e-9;

    private static readonly TimeSpan BreakDuration = TimeSpan.FromMinutes(45);
    private static readonly TimeSpan DailyRestDuration = TimeSpan.FromHours(11);
    private static readonly TimeSpan LoadingDuration = TimeSpan.FromHours(1);

    private readonly Route _route;
    private readonly double _cruiseSpeedKmh;
    private readonly Segment[] _segments;
    private readonly DateTimeOffset[] _starts; // Start of every segment

    public IReadOnlyList<Segment> Segments => _segments;
    public DateTimeOffset Start => _segments[0].Start;
    public DateTimeOffset End => _segments[^1].End;

    public TruckTimeline(Route route, DateTimeOffset start, TimeSpan horizon, double cruiseSpeedKmh)
    {
        if(cruiseSpeedKmh <= 0)
            throw new ArgumentOutOfRangeException(nameof(cruiseSpeedKmh), "Speed must be positive.");

        _route = route;
        _cruiseSpeedKmh = cruiseSpeedKmh;
        _segments = Build(route, start, horizon, cruiseSpeedKmh).ToArray();
        _starts = _segments.Select(s => s.Start).ToArray();
    }

    public TruckMoment StateAt(DateTimeOffset t)
    {
        if(t < Start || t >= End)
            throw new ArgumentOutOfRangeException(nameof(t), $"The timeline covers {Start:u} to {End:u}.");

        var index = Array.BinarySearch(_starts, t);
        if(index < 0) index = ~index - 1;
        var segment = _segments[index];

        var fraction = (t - segment.Start) / (segment.End - segment.Start);
        var drivenKm = segment.FromKm + (segment.ToKm - segment.FromKm) * fraction;
        var position = _route.PositionAt(drivenKm, segment.Reverse);

        return new TruckMoment(
            segment.Activity,
            position.Lat, position.Lon, position.Heading,
            segment.Activity == Activity.Driving ? _cruiseSpeedKmh : 0,
            segment.OdometerAtStartKm + Math.Abs(drivenKm - segment.FromKm),
            segment.LegIndex,
            segment.Start, segment.End,
            index
        );
    }

    private static List<Segment> Build(Route route, DateTimeOffset start, TimeSpan horizon, double speed)
    {
        var segments = new List<Segment>();
        var end = start + horizon;
        var cursor = start;
        var odometerKm = 0.0;
    
        void Add(Activity activity, TimeSpan duration, int leg, double fromKm, double toKm)
        {
            if(duration <= TimeSpan.Zero) return;
            segments.Add(new Segment(cursor, cursor + duration, activity, leg, leg % 2 == 1, fromKm, toKm, odometerKm));
            cursor += duration;
            odometerKm += Math.Abs(toKm - fromKm);
        }

        var leg = 0;
        var hoursSinceBreak = 0.0;
        var hoursSinceRest = 0.0;

        Add(Activity.Loading, LoadingDuration, leg, 0, 0);
        while(cursor < end)
        {
            var drivenKm = 0.0;

            while (route.LengthKm - drivenKm > Epsilon && cursor < end)
            {
                // Drive until the first of: arrival, the break limit, the daily limit
                var hoursToArrival = (route.LengthKm - drivenKm) / speed;
                var chunkHours = Math.Min(hoursToArrival, Math.Min(BreakAfterHours - hoursSinceBreak, RestAfterHours - hoursSinceRest));
                var chunkKm = Math.Min(chunkHours * speed, route.LengthKm - drivenKm);

                Add(Activity.Driving, TimeSpan.FromHours(chunkHours), leg, drivenKm, drivenKm + chunkKm);
                drivenKm += chunkKm;
                hoursSinceBreak += chunkHours;
                hoursSinceRest += chunkHours;

                if(route.LengthKm - drivenKm <= Epsilon) break; // Arrived
                if(RestAfterHours - hoursSinceRest <= Epsilon) // daily limit first: it also counts as a break
                {
                    Add(Activity.DailyRest, DailyRestDuration, leg, drivenKm, drivenKm);
                    hoursSinceBreak = 0;
                    hoursSinceRest = 0;
                }
                else if(BreakAfterHours - hoursSinceBreak <= Epsilon)
                {
                    Add(Activity.Break, BreakDuration, leg, drivenKm, drivenKm);
                    hoursSinceBreak = 0;
                }
            }

            if(route.LengthKm - drivenKm > Epsilon) break; // the horizon ended mid-leg
            Add(Activity.Unloading, LoadingDuration, leg, route.LengthKm, route.LengthKm);
            leg++;
            Add(Activity.Loading, LoadingDuration, leg, 0, 0); // load for the way back
        }

        return segments;
    }
}