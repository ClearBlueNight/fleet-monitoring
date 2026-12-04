using Fleet.Application.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Fleet.Infrastructure.Cassandra;

public static class CassandraServiceCollectionExtensions
{
    public static IServiceCollection AddCassandraInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<CassandraOptions>(configuration.GetSection(CassandraOptions.SectionName));
        services.AddSingleton<CassandraSessionProvider>();
        services.AddSingleton<CassandraGpsHistoryStore>();
        services.AddSingleton<IGpsHistoryStore>(sp => sp.GetRequiredService<CassandraGpsHistoryStore>());
        services.AddSingleton<IGpsHistoryReader>(sp => sp.GetRequiredService<CassandraGpsHistoryStore>());
        services.AddHealthChecks().AddCheck<CassandraHealthCheck>("cassandra");
        return services;
    }
    
}