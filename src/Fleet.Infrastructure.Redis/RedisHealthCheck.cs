using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace Fleet.Infrastructure.Redis;

public sealed class RedisHealthCheck(IConnectionMultiplexer redis) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            if (!redis.IsConnected)
            {
                var firstLine = redis.GetStatus().Split('\n').FirstOrDefault()?.Trim();
                return HealthCheckResult.Unhealthy($"Redis is not connected. {firstLine}");
            }
            
            var latency = await redis.GetDatabase().PingAsync().WaitAsync(TimeSpan.FromSeconds(3), ct);
            return HealthCheckResult.Healthy($"PONG in {latency.TotalMilliseconds:F1}");
        }
        catch(Exception ex)
        {
            return HealthCheckResult.Unhealthy("Redis is not reachable", ex);
        }
    }
}