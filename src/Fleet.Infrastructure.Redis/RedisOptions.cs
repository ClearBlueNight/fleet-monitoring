namespace Fleet.Infrastructure.Redis;

public sealed class RedisOptions
{
    public const string SectionName = "Redis";
    public string Host { get; set; } = "localhost:6379";
    public string? Password { get; set; }

    public string SimulationClockKey { get; set; } = "fleet:sim:clock";
}