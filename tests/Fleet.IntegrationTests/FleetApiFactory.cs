using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Fleet.IntegrationTests;

public sealed class FleetApiFactory : WebApplicationFactory<Program>
{
    public const string IngestKey = "test-ingest-key";
    public const string DashboardKey = "test-dashboard-key";

    public Guid CompanyId { get; } = Guid.NewGuid();
    public string ClockKey { get; } = $"fleet:test:{Guid.NewGuid()}:clock";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {   
        var password = Environment.GetEnvironmentVariable("REDIS_PASSWORD")
            ?? throw new InvalidOperationException("Set REDIS_PASSWORD to value from .env");

        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Redis:Password"] = password,
            ["Redis:SimulationClockKey"] = ClockKey,
            ["Influx:Database"] = "telemetry_test",

            ["ApiKeys:0:KeyHash"] = Hash(IngestKey),
            ["ApiKeys:0:CompanyId"] = CompanyId.ToString(),
            ["ApiKeys:0:Scope"] = "ingest",

            ["ApiKeys:1:KeyHash"] = Hash(DashboardKey),
            ["ApiKeys:1:CompanyId"] = CompanyId.ToString(),
            ["ApiKeys:1:Scope"] = "dashboard",
        }));
    }

    private static string Hash(string key) => 
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
