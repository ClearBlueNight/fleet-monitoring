using System.Globalization;
using Fleet.Application.Abstractions;
using Fleet.Domain;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Fleet.Infrastructure.Redis;

public sealed class RedisSimulationClockStore(IConnectionMultiplexer redis, IOptions<RedisOptions> options) : ISimulationClockStore
{
    private string Key => options.Value.SimulationClockKey;

    public async Task SetAsync(ClockSnapshot snapshot, CancellationToken ct)
    {
        await redis.GetDatabase().HashSetAsync(Key,
        [
            new HashEntry("sim_time_ms", snapshot.SimTime.ToUnixTimeMilliseconds()),
            new HashEntry("speed", snapshot.Speed.ToString("R", CultureInfo.InvariantCulture)),
            new HashEntry("wall_time_ms", snapshot.WallTime.ToUnixTimeMilliseconds()),
            new HashEntry("state", snapshot.State.ToString()),
        ]).WaitAsync(ct);
    }

    public async Task<ClockSnapshot?> GetAsync(CancellationToken ct)
    {
        var entries = await redis.GetDatabase().HashGetAllAsync(Key).WaitAsync(ct);
        if(entries.Length == 0) return null;

        var h = entries.ToDictionary(e => (string)e.Name!, e => (string)e.Value!);
        return new ClockSnapshot(
            DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(h["sim_time_ms"], CultureInfo.InvariantCulture)),
            double.Parse(h["speed"], CultureInfo.InvariantCulture),
            DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(h["wall_time_ms"], CultureInfo.InvariantCulture)),
            Enum.Parse<ClockState>(h["state"])
        );
    }
}