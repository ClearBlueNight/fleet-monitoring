using Fleet.Applicaiton.Ingestion;
using Fleet.Domain;

namespace Fleet.UnitTests;

public class SampleValidatorTest
{
    private static readonly DateTimeOffset Cutoff = new (2026, 11, 1, 0, 0 ,0 , TimeSpan.Zero);

    public static TruckSample Valid() => new
    (
        new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
        new GeoPosition(52.52, 13.405, 90),
        80,
        true,
        new EngineReading(85, 1300, 4.0, 1000),
        new FuelReading(70, 27, 10, 50_000),
        0.2
    );

    [Fact]
    public void Valid_sample_passes()
    {
        Assert.Null(SampleValidator.Validate(Valid(), Cutoff));
    }

    [Theory]
    [InlineData(91.0, "invalid_lat")]
    [InlineData(-91.0, "invalid_lat")]
    public void Latitude_out_of_range_is_rejected(double lat, string expected)
    {
        var sample = Valid() with { Position = Valid().Position with { Lat = lat } };    
        Assert.Equal(expected, SampleValidator.Validate(sample, Cutoff));
    }

    [Fact]
    public void NaN_is_rejected_even_though_it_passes_every_range_comparison()
    {
        var sample = Valid() with { Position = Valid().Position with { Lat = double.NaN } };
        Assert.Equal("invalid_number", SampleValidator.Validate(sample, Cutoff));
    }

    [Fact]
    public void Sample_older_than_the_retention_cutoff_is_rejected()
    {
        var sample = Valid() with { EventTime = Cutoff.AddSeconds(-1) };
        Assert.Equal("too_old", SampleValidator.Validate(sample, Cutoff));
    }

    [Fact]
    public void Speed_above_200_is_rejected()
    {
        var sample = Valid() with { SpeedKmh = 250 };
        Assert.Equal("invalid_speed", SampleValidator.Validate(sample, Cutoff));
    }

    [Fact]
    public void Fuel_level_above_100_precent_is_rejected()
    {
        var sample =  Valid() with { Fuel = Valid().Fuel with { LevelPct = 101 } };
        Assert.Equal("invalid_fuel_level", SampleValidator.Validate(sample, Cutoff));
    }
}