using Fleet.Application.Ingestion;
using Fleet.Simulator.Generation;
using Fleet.Simulator.Timeline;
using Fleet.Simulator.Trucks;

namespace Fleet.UnitTests;

public class SampleGeneratorTests
{
    private static readonly DateTimeOffset Epoch = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<SimulatedTruck> BuildFleet() =>
        FleetFactory.Create(FleetFactory.LoadRoutes(TestPaths.RoutesDirectory()), Epoch, TimeSpan.FromDays(30));

    private static IEnumerable<DateTimeOffset> Ticks(DateTimeOffset from, TimeSpan length)
    {
        for (var t = from; t < from + length; t += SampleGenerator.SampleInterval)
            yield return t;
    }

    [Fact]
    public void Noise_is_deterministic_and_stays_in_the_unit_interval()
    {
        for (var tick = 0L; tick < 10_000; tick++)
        {
            var value = Noise.Unit(42, tick, 1);
            Assert.InRange(value, 0.0, 0.9999999999);
            Assert.Equal(value, Noise.Unit(42, tick, 1));
        }
        Assert.NotEqual(Noise.Unit(42, 5, 1), Noise.Unit(42, 5, 2));       // another channel
        Assert.NotEqual(Noise.Unit(42, 5, 1), Noise.Unit(43, 5, 1));       // another seed
    }

    [Fact]
    public void The_fleet_has_24_trucks_in_three_companies_with_unique_ids()
    {
        var fleet = BuildFleet();

        Assert.Equal(24, fleet.Count);
        Assert.Equal(24, fleet.Select(t => t.Profile.TruckId).Distinct().Count());
        Assert.Equal(3, fleet.Select(t => t.Profile.CompanyId).Distinct().Count());
        Assert.All(fleet, t => Assert.InRange(t.Profile.CruiseSpeedKmh, 74, 84));
    }

    [Fact]
    public void Two_independently_built_fleets_produce_identical_samples()
    {
        var a = BuildFleet();
        var b = BuildFleet();
        var t = Epoch.AddDays(3).AddHours(7).AddSeconds(30);

        for (var i = 0; i < a.Count; i++)
            Assert.Equal(a[i].Generator.Generate(t), b[i].Generator.Generate(t));
    }

    [Fact]
    public void Every_sample_of_a_week_passes_the_backend_validation()
    {
        var truck = BuildFleet()[0];
        var cutoff = Epoch.AddDays(-1);

        foreach (var t in Ticks(Epoch.AddDays(1), TimeSpan.FromDays(7)))
        {
            var sample = SampleMapper.ToDomain(truck.Generator.Generate(t));
            var error = SampleValidator.Validate(sample, cutoff);
            Assert.True(error is null, $"{error} at {t:u}");
        }
    }

    [Fact]
    public void Totals_never_decrease()
    {
        var truck = BuildFleet()[5];
        double odometer = 0, engineHours = 0, fuelUsed = 0;

        foreach (var t in Ticks(Epoch, TimeSpan.FromDays(3)))
        {
            var s = truck.Generator.Generate(t);

            Assert.True(s.Fuel.OdometerKm >= odometer, $"odometer decreased at {t:u}");
            Assert.True(s.Engine.EngineHours >= engineHours, $"engine hours decreased at {t:u}");
            Assert.True(s.Fuel.UsedL >= fuelUsed, $"fuel used decreased at {t:u}");

            odometer = s.Fuel.OdometerKm;
            engineHours = s.Engine.EngineHours;
            fuelUsed = s.Fuel.UsedL;
        }
    }

    [Fact]
    public void A_daily_rest_shows_a_stopped_truck_with_the_engine_off()
    {
        var truck = BuildFleet()[0];
        var rest = truck.Timeline.Segments.First(s => s.Activity == Activity.DailyRest);

        var sample = truck.Generator.Generate(rest.Start.AddHours(5));

        Assert.False(sample.EngineOn);
        Assert.Equal(0, sample.SpeedKmh);
        Assert.Equal(0, sample.Engine.Rpm);
        Assert.Equal(0, sample.Engine.OilPressureBar);
        Assert.Equal(0, sample.Fuel.RateLph);
    }

    [Fact]
    public void A_drive_starts_and_ends_slowly_and_cruises_in_the_middle()
    {
        var truck = BuildFleet()[0];
        var drive = truck.Timeline.Segments.First(s => s.Activity == Activity.Driving && (s.End - s.Start) > TimeSpan.FromHours(3));
        var middle = drive.Start + (drive.End - drive.Start) / 2;

        Assert.Equal(0, truck.Generator.Generate(drive.Start).SpeedKmh);
        Assert.InRange(truck.Generator.Generate(drive.Start.AddSeconds(30)).SpeedKmh, 1, 40);
        Assert.InRange(truck.Generator.Generate(middle).SpeedKmh, truck.Profile.CruiseSpeedKmh - 10, truck.Profile.CruiseSpeedKmh + 10);
        Assert.InRange(truck.Generator.Generate(drive.End.AddSeconds(-30)).SpeedKmh, 1, 40);
    }

    [Fact]
    public void The_engine_warms_up_after_starting()
    {
        var truck = BuildFleet()[0];
        var drive = truck.Timeline.Segments.First(s => s.Activity == Activity.Driving && (s.End - s.Start) > TimeSpan.FromHours(3));

        var cold = truck.Generator.Generate(drive.Start.AddMinutes(1)).Engine.TempC;
        var warm = truck.Generator.Generate(drive.Start.AddMinutes(30)).Engine.TempC;

        Assert.InRange(cold, 30, 60);
        Assert.InRange(warm, 80, 100);
    }

    [Fact]
    public void Driving_fuel_consumption_matches_the_trucks_profile()
    {
        var truck = BuildFleet()[3];
        var drive = truck.Timeline.Segments
            .Where(s => s.Activity == Activity.Driving)
            .OrderByDescending(s => s.End - s.Start)
            .First();

        var from = truck.Generator.Generate(drive.Start.AddMinutes(10));
        var to = truck.Generator.Generate(drive.End.AddMinutes(-10));

        var liters = to.Fuel.UsedL - from.Fuel.UsedL;
        var km = to.Fuel.OdometerKm - from.Fuel.OdometerKm;
        var litersPer100Km = liters / km * 100;

        Assert.InRange(litersPer100Km,
            truck.Profile.LitersPer100Km - 0.05,
            truck.Profile.LitersPer100Km + 0.05);
    }
    
    [Fact]
    public void The_tank_level_stays_between_the_refuel_limits()
    {
        var truck = BuildFleet()[0];

        foreach (var t in Ticks(Epoch, TimeSpan.FromDays(4)))
            Assert.InRange(truck.Generator.Generate(t).Fuel.LevelPct, 19.9, 100.0);
    }

    [Fact]
    public void Harsh_braking_is_rare_but_present_over_a_week()
    {
        var truck = BuildFleet()[0];

        var harsh = Ticks(Epoch.AddDays(1), TimeSpan.FromDays(7))
            .Count(t => truck.Generator.Generate(t).AccelMs2 < -3.0);

        Assert.InRange(harsh, 5, 80);
    }
}