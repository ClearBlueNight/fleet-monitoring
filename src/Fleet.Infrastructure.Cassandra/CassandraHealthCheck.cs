using Cassandra;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Fleet.Infrastructure.Cassandra;

public sealed class CassandraHealthCheck(CassandraSessionProvider provider) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var version = await ReadVersionAsync(ct).WaitAsync(TimeSpan.FromSeconds(5), ct);
            return HealthCheckResult.Healthy($"Cassandra {version}, keyspace connected");
        }
        catch(Exception ex)
        {
            return HealthCheckResult.Unhealthy("Cassandra is not reachable", ex);
        }
    }

    private async Task<string> ReadVersionAsync(CancellationToken ct)
    {
        var session = await provider.GetSessionAsync(ct);
        var rows = await session.ExecuteAsync(new SimpleStatement("SELECT release_version FROM system.local"));
        return rows.First().GetValue<string>("release_version");
    }
}