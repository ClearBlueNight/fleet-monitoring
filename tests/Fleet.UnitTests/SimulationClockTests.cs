using Fleet.Domain;

namespace Fleet.UnitTests;

public class SimulationClockTests
{
    private static readonly DateTimeOffset Wall = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Sim = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    private static ClockSnapshot Snapshot(ClockState state, double speed = 30) => new(Sim, speed, Wall, state);
    [Fact]
    public void Without_a_simulator_the_clock_is_the_wall_clock()
    {
        var reading = SimulationClock.Read(null, Wall);

        Assert.Equal(Wall, reading.SimNow);
        Assert.Equal(ClockState.None, reading.State);
        Assert.False(reading.Stale);
    }

    [Fact]
    public void A_running_clock_advances_at_the_chosen_speed()
    {
        var reading = SimulationClock.Read(Snapshot(ClockState.Running, speed: 30), Wall.AddSeconds(5));

        Assert.Equal(Sim.AddSeconds(150), reading.SimNow);          // 5 s of wall time x 30
        Assert.Equal(ClockState.Running, reading.State);
        Assert.False(reading.Stale);
    }

    [Theory]
    [InlineData(ClockState.Paused)]
    [InlineData(ClockState.Backfilling)]
    [InlineData(ClockState.Stopped)]
    public void A_clock_that_is_not_running_stands_still(ClockState state)
    {
        var reading = SimulationClock.Read(Snapshot(state), Wall.AddSeconds(5));

        Assert.Equal(Sim, reading.SimNow);
        Assert.Equal(state, reading.State);
    }

    [Fact]
    public void A_running_clock_whose_heartbeats_stopped_is_reported_stopped_and_stops_extrapolating()
    {
        var reading = SimulationClock.Read(Snapshot(ClockState.Running, speed: 30), Wall.AddSeconds(60));

        Assert.Equal(Sim.AddSeconds(300), reading.SimNow);          // only the 10 s timeout x 30
        Assert.Equal(ClockState.Stopped, reading.State);
        Assert.True(reading.Stale);
    }

    [Fact]
    public void A_paused_clock_with_no_heartbeats_stays_frozen_and_is_reported_stopped()
    {
        var reading = SimulationClock.Read(Snapshot(ClockState.Paused), Wall.AddMinutes(5));

        Assert.Equal(Sim, reading.SimNow);
        Assert.Equal(ClockState.Stopped, reading.State);
        Assert.True(reading.Stale);
    }

    [Fact]
    public void A_heartbeat_from_the_future_does_not_run_the_clock_backwards()
    {
        var reading = SimulationClock.Read(Snapshot(ClockState.Running, speed: 30), Wall.AddSeconds(-3));

        Assert.Equal(Sim, reading.SimNow);
        Assert.False(reading.Stale);
    }
}