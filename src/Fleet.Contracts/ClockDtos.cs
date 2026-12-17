namespace Fleet.Contracts.Clock;

public sealed record ClockHeartbeatRequest(long SimTimeMs, double Speed, string State);
public sealed record ClockDto(DateTimeOffset SimNow, double Speed, string State, bool Stale);