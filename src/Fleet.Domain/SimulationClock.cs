using System.ComponentModel.DataAnnotations;

namespace Fleet.Domain;

public enum ClockState { None, Backfilling, Running, Paused, Stopped }
public sealed record ClockSnapshot(DateTimeOffset SimTime, double Speed, DateTimeOffset WallTime, ClockState State);
public sealed record ClockReading(DateTimeOffset SimNow, double Speed, ClockState State, bool Stale);

public static class SimulationClock{
    public static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(10);

    public static ClockReading Read(ClockSnapshot? snapshot, DateTimeOffset wallNow)
    {
        if(snapshot is null)
            return new ClockReading(wallNow, 1.0, ClockState.None, Stale: false);

        var silence = wallNow - snapshot.WallTime;
        if(silence < TimeSpan.Zero) silence = TimeSpan.Zero; // server clock jitter: never run backwards
        var stale = silence > HeartbeatTimeout;

        var capped = silence < HeartbeatTimeout ? silence : HeartbeatTimeout;
        var advance = snapshot.State == ClockState.Running
            ? TimeSpan.FromTicks((long)(capped.Ticks * snapshot.Speed))
            : TimeSpan.Zero;

        return new ClockReading(
            snapshot.SimTime + advance,
            snapshot.Speed,
            stale ? ClockState.Stopped : snapshot.State,
            stale
        );
    }
}
