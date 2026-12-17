using Fleet.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Fleet.Infrastructure.Redis;

public static class RedisServiceCollectionExtensions
{
    public static IServiceCollection AddRedisInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RedisOptions>(configuration.GetSection(RedisOptions.SectionName));

        services.AddSingleton<IConnectionMultiplexer>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<RedisOptions>>().Value;

            var config = ConfigurationOptions.Parse(options.Host);
            config.Password = options.Password;
            config.AbortOnConnectFail = false;
            config.ConnectTimeout = 3000;
            return ConnectionMultiplexer.Connect(config);
        });

        services.AddSingleton<RedisLiveStateStore>();
        services.AddSingleton<ILiveStateStore>(sp => sp.GetRequiredService<RedisLiveStateStore>());
        services.AddSingleton<ILiveStateReader>(sp => sp.GetRequiredService<RedisLiveStateStore>());
        services.AddSingleton<ISimulationClockStore, RedisSimulationClockStore>();
        services.AddHealthChecks().AddCheck<RedisHealthCheck>("redis");
        return services;
    }
}