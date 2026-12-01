namespace Fleet.Infrastructure.Influx;

public sealed class InfluxOptions
{
    public const string SectionName = "Influx";

    public string Host { get; set; } = "http://localhost:8181";
    public string Database { get; set; } = "telemetry";

    // Empty for now (while running without auth)
    public string? Token { get; set;}
}