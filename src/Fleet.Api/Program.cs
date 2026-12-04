using Fleet.Infrastructure.Redis;
using Fleet.Infrastructure.Cassandra;
using Fleet.Infrastructure.Influx;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;


var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddRedisInfrastructure(builder.Configuration);
builder.Services.AddCassandraInfrastructure(builder.Configuration);
builder.Services.AddInfluxInfrastructure(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = WriteHealthResponse
});

app.Run();

static Task WriteHealthResponse(HttpContext context, HealthReport report)
{
    var body = new
    {
        status = report.Status.ToString(),
        totalMs = (long)report.TotalDuration.TotalMilliseconds,
        checks = report.Entries.Select(e => new
        {
            name = e.Key,
            status = e.Value.Status.ToString(),
            description = e.Value.Description,
            error = e.Value.Exception?.Message,
            durationMs = (long)e.Value.Duration.TotalMilliseconds
        })
    };
 
    return context.Response.WriteAsJsonAsync(body);
}