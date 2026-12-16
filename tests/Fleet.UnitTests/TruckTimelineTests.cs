using Fleet.Simulator.Geo;
using Fleet.Simulator.Routes;
using Fleet.Simulator.Timeline;

namespace Fleet.UnitTests;

public class TruckTimelineTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 6, 0, 0, TimeSpan.Zero);
    private static Route LongRoute() => new("long", new[] { (0.0, 0.0), (0.0, 9.0) });
    private static TruckTimeline LongTimeline() => new(LongRoute(), Start, TimeSpan.FromDays(10), 80);
    
    [Fact]
    public void The_same_inputs_always_give_the_same_timeline()
    {
        var a = LongTimeline();
        var b = LongTimeline();

        Assert.Equal(a.Segments, b.Segments);                 // records compare by value, element by element
        Assert.Equal(a.StateAt(Start.AddHours(30)), b.StateAt(Start.AddHours(30)));
    }

    [Fact]
    public void Segments_follow_each_other_without_gaps_or_overlaps()
    {
        var segments = LongTimeline().Segments;

        for (var i = 1; i < segments.Count; i++)
            Assert.Equal(segments[i - 1].End, segments[i].Start);
        Assert.True(segments[^1].End >= Start.AddDays(10));
    }
    
    [Fact]
    public void The_timeline_starts_with_loading_at_the_origin()
    {
        var moment = LongTimeline().StateAt(Start);

        Assert.Equal(Activity.Loading, moment.Activity);
        Assert.Equal(0, moment.Lat, precision: 6);
        Assert.Equal(0, moment.Lon, precision: 6);
        Assert.Equal(0, moment.CruiseSpeedKmh);
        Assert.Equal(0, moment.OdometerKm);
    }

    [Fact]
    public void The_first_leg_follows_the_break_and_rest_cycle()
    {
        var activities = LongTimeline().Segments.Take(8).Select(s => s.Activity);

        Assert.Equal(new[]
        {
            Activity.Loading,
            Activity.Driving,       // 4.5 h
            Activity.Break,         // 45 min
            Activity.Driving,       // 4.5 h  (9 h in total)
            Activity.DailyRest,     // 11 h
            Activity.Driving,       // the remaining 3.5 h
            Activity.Unloading,     // arrived
            Activity.Loading        // loading for the way back
        }, activities);
    }

    [Fact]
    public void Breaks_last_45_minutes_and_daily_rests_11_hours()
    {
        var segments = LongTimeline().Segments;

        Assert.All(segments.Where(s => s.Activity == Activity.Break),
            s => Assert.Equal(TimeSpan.FromMinutes(45), s.End - s.Start));
        Assert.All(segments.Where(s => s.Activity == Activity.DailyRest),
            s => Assert.Equal(TimeSpan.FromHours(11), s.End - s.Start));
    }

    [Fact]
    public void A_driver_never_exceeds_4_5_hours_without_a_break_or_9_hours_without_a_daily_rest()
    {
        double sinceBreak = 0, sinceRest = 0;

        foreach (var s in LongTimeline().Segments)
        {
            var hours = (s.End - s.Start).TotalHours;
            switch (s.Activity)
            {
                case Activity.Driving:
                    sinceBreak += hours;
                    sinceRest += hours;
                    Assert.True(sinceBreak <= 4.5 + 1e-6, $"{sinceBreak:F3} h without a break at {s.Start:u}");
                    Assert.True(sinceRest <= 9.0 + 1e-6, $"{sinceRest:F3} h without a daily rest at {s.Start:u}");
                    break;
                case Activity.Break:
                    sinceBreak = 0;
                    break;
                case Activity.DailyRest:
                    sinceBreak = 0;
                    sinceRest = 0;
                    break;
            }
        }
    }

    [Fact]
    public void Unloading_happens_at_the_end_of_the_route_after_one_full_route_length()
    {
        var route = LongRoute();
        var timeline = LongTimeline();
        var unloading = timeline.Segments.First(s => s.Activity == Activity.Unloading);

        var moment = timeline.StateAt(unloading.Start);

        Assert.Equal(9, moment.Lon, precision: 6);
        Assert.Equal(route.LengthKm, moment.OdometerKm, precision: 3);
    }

    [Fact]
    public void The_return_trip_starts_at_the_far_end_and_runs_backwards()
    {
        var timeline = LongTimeline();
        var drive = timeline.Segments.First(s => s.LegIndex == 1 && s.Activity == Activity.Driving);
        var unloadingAtOrigin = timeline.Segments.First(s => s.LegIndex == 1 && s.Activity == Activity.Unloading);

        var departure = timeline.StateAt(drive.Start);
        var arrival = timeline.StateAt(unloadingAtOrigin.Start);

        Assert.Equal(9, departure.Lon, precision: 6);         // the far end of the road
        Assert.Equal(270, departure.Heading);                 // driving west
        Assert.Equal(0, arrival.Lon, precision: 6);           // back at the start
    }

    [Fact]
    public void While_driving_the_truck_has_the_cruise_speed_and_covers_the_expected_distance()
    {
        var timeline = LongTimeline();
        var drive = timeline.Segments[1];                     // the first driving segment

        var moment = timeline.StateAt(drive.Start.AddMinutes(1));

        Assert.Equal(Activity.Driving, moment.Activity);
        Assert.Equal(80, moment.CruiseSpeedKmh);
        Assert.Equal(80.0 / 60, moment.OdometerKm, precision: 3);       // one minute at 80 km/h
        Assert.InRange(moment.Lon, 0.0119, 0.0121);                     // 1.33 km east of the start
        Assert.Equal(90, moment.Heading);
    }

    [Fact]
    public void The_truck_never_jumps_between_two_samples_a_minute_apart()
    {
        var timeline = LongTimeline();
        var previous = timeline.StateAt(Start);

        for (var t = Start.AddMinutes(1); t < Start.AddDays(5); t = t.AddMinutes(1))
        {
            var current = timeline.StateAt(t);
            var km = GeoMath.DistanceKm(previous.Lat, previous.Lon, current.Lat, current.Lon);

            Assert.True(km <= 80.0 / 60 + 0.01, $"jumped {km:F3} km at {t:u}");
            Assert.True(current.OdometerKm >= previous.OdometerKm, $"odometer went backwards at {t:u}");
            previous = current;
        }
    }

    [Fact]
    public void Asking_outside_the_timeline_throws()
    {
        var timeline = LongTimeline();

        Assert.Throws<ArgumentOutOfRangeException>(() => timeline.StateAt(Start.AddSeconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => timeline.StateAt(timeline.End));
    }

    [Fact]
    public void A_speed_of_zero_is_not_allowed()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TruckTimeline(LongRoute(), Start, TimeSpan.FromDays(1), 0));
    }
}