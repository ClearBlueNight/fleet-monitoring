using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using Fleet.Application.Abstractions;
using Fleet.Domain;
using StackExchange.Redis;

namespace Fleet.Infrastructure.Redis;

public sealed class RedisLiveStateStore(IConnectionMultiplexer redis, TimeProvider time) 
    : ILiveStateStore, ILiveStateReader
{
    private IDatabase Db => redis.GetDatabase();

    public async Task<ApplyResult> ApplySampleAsync(Guid companyId, Guid truckId, TruckSample sample, TruckStatus status, CancellationToken ct)
    {
        var result = await Db.ScriptEvaluateAsync(
            LuaScripts.ApplySample,
            new RedisKey[]
            {
                RedisKeys.Truck(companyId, truckId),
                RedisKeys.Geo(companyId),
                RedisKeys.LastSeen(companyId)
            },
            new RedisValue[]
            {
                RedisKeys.StatusPrefix(companyId),
                truckId.ToString(),
                Ms(sample.EventTime),
                Num(sample.Position.Lat),
                Num(sample.Position.Lon),
                sample.Position.Heading.ToString(CultureInfo.InvariantCulture),
                Num(sample.SpeedKmh),
                sample.EngineOn ? "1" : "0",
                status.ToString(),
                Ms(time.GetUtcNow())
            }
        ).WaitAsync(ct);
    
        var reply = (RedisResult[])result!;
        var applied = (long)reply[0] == 1;
        var previous = Enum.TryParse<TruckStatus>((string?)reply[1], out var parsed) ? parsed : (TruckStatus?) null;
        return new ApplyResult(applied, previous);
    }


    public async Task<TruckLiveState?> GetTruckAsync(Guid companyId, Guid truckId, CancellationToken ct)
    {
        var entries = await Db.HashGetAllAsync(RedisKeys.Truck(companyId, truckId)).WaitAsync(ct);
        if(entries.Length == 0) return null;

        var h = entries.ToDictionary(e => (string)e.Name!, e => (string)e.Value!);
        return new TruckLiveState(
            truckId,
            double.Parse(h["lat"], CultureInfo.InvariantCulture),
            double.Parse(h["lon"], CultureInfo.InvariantCulture),
            int.Parse(h["heading"], CultureInfo.InvariantCulture),
            double.Parse(h["speed_kmh"], CultureInfo.InvariantCulture),
            h["engine_on"] == "1",
            Enum.Parse<TruckStatus>(h["status"]),
            DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(h["last_event_time"], CultureInfo.InvariantCulture))
            );
    }
    public async Task<IReadOnlyDictionary<TruckStatus, long>> GetStatusCountsAsync(Guid companyId, CancellationToken ct)
    {
        var statuses = Enum.GetValues<TruckStatus>();
        var counts = await Task.WhenAll(
            statuses.Select(s => Db.SetLengthAsync(RedisKeys.Status(companyId, s)))).WaitAsync(ct);
        return statuses.Zip(counts).ToDictionary(pair => pair.First, pair => pair.Second);
    }
    private static string Ms(DateTimeOffset t) => t.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
    private static string Num(double d) => d.ToString("R", CultureInfo.InvariantCulture);
}