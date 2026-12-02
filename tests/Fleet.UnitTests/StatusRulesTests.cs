using Fleet.Domain;

namespace Fleet.UnitTests;

public class StatusRulesTests
{
    [Theory]
    [InlineData(false, 0.0, TruckStatus.Stopped)]
    [InlineData(true, 0.0, TruckStatus.Idle)]
    [InlineData(true, 2.9, TruckStatus.Idle)]
    [InlineData(true, 3.0, TruckStatus.Moving)]
    [InlineData(true, 85.0, TruckStatus.Moving)]
    public void Determine_returns_expected_status(bool engingOn, double speedKmh, TruckStatus expected)
    {
        Assert.Equal(expected, StatusRules.Determine(engingOn, speedKmh));
    }

    [Fact]
    public void Idling_is_true_only_when_engine_runs_and_truck_is_slow()
    {
        var idle = SampleValidatorTest.Valid() with { EngineOn = true, SpeedKmh = 0 };
        var moving = SampleValidatorTest.Valid() with { EngineOn = true, SpeedKmh = 80 };
        var off = SampleValidatorTest.Valid() with { EngineOn = false, SpeedKmh = 0 };
        
        Assert.True(idle.Idling);
        Assert.False(moving.Idling);
        Assert.False(off.Idling);
    }
}