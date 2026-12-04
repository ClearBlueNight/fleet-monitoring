using Fleet.Application.Abstractions;
using InfluxDB3.Client;
using InfluxDB3.Client.Config;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Fleet.Infrastructure.Influx;

public static class InfluxServiceCollectionExtensions
{
    public static IServiceCollection AddInfluxInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<InfluxOptions>(configuration.GetSection(InfluxOptions.SectionName));

        services.AddSingleton<IInfluxDBClient>(sp =>
        {
            var o = sp.GetRequiredService<IOptions<InfluxOptions>>().Value;
            var config = new ClientConfig { Host = o.Host, Database = o.Database };
            if(!string.IsNullOrWhiteSpace(o.Token))
                config.Token = o.Token;
            return new InfluxDBClient(config);
        });
        services.AddSingleton<InfluxTelemetryStore>();
        services.AddSingleton<ITelemetryStore>(sp => sp.GetRequiredService<InfluxTelemetryStore>());
        services.AddSingleton<ITelemetryReader>(sp => sp.GetRequiredService<InfluxTelemetryStore>());

        services.AddHealthChecks().AddCheck<InfluxHealthCheck>("influxdb");
        return services;
    }
}