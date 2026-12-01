using System.Diagnostics;
using InfluxDB3.Client;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Fleet.Infrastructure.Influx;

public sealed class InfluxHealthCheck(IInfluxDBClient client, IOptions<InfluxOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var timer = Stopwatch.StartNew();
            await ReadOneRowAsync().WaitAsync(TimeSpan.FromSeconds(5), ct);
            return HealthCheckResult.Healthy($"Database '{options.Value.Database}' answered in {timer.ElapsedMilliseconds} ms");
        }
        catch(Exception ex)
        {
            return HealthCheckResult.Unhealthy("InfluxDB is not reachable", ex);
        }
    }

    private async Task ReadOneRowAsync()
    {
        await foreach (var row in client.Query(query: "SELECT 1"))
            break;
    }
}