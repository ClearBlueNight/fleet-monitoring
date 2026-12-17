using Fleet.Api.Endpoints;
using Fleet.Api.Security;
using Fleet.Application.Ingestion;
using Fleet.Contracts.Ingestion;
using Fleet.Infrastructure.Cassandra;
using Fleet.Infrastructure.Influx;
using Fleet.Infrastructure.Redis;
using Google.Protobuf.WellKnownTypes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

const int MaxSamplesPerRequest = 1000;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddRedisInfrastructure(builder.Configuration);
builder.Services.AddCassandraInfrastructure(builder.Configuration);
builder.Services.AddInfluxInfrastructure(builder.Configuration);

builder.Services.AddSingleton<IngestionService>();

builder.Services.AddSingleton(sp => new ApiKeyDirectory(
    sp.GetRequiredService<IConfiguration>().GetSection("ApiKeys").Get<List<ApiKeyEntry>>() ?? []));
builder.Services
    .AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
        ApiKeyAuthenticationHandler.SchemeName, _ => { }
    );
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Ingest", policy => policy.RequireClaim("scope", "ingest"))
    .AddPolicy("Dashboard", policy => policy.RequireClaim("scope", "dashboard"));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health", new HealthCheckOptions{ ResponseWriter = WriteHealthResponse });

app.MapPost("/ingest/v1/vehicles/{truckId:guid}/samples",
    async (Guid truckId, IngestSamplesRequest request, System.Security.Claims.ClaimsPrincipal user, IngestionService ingestion, CancellationToken ct) =>
    {
        if (request.Samples is null || request.Samples.Count == 0)
            return Results.Problem(statusCode: 400, title: "No samples", detail: "The 'samples' array is empty.");
        if (request.Samples.Count > MaxSamplesPerRequest)
            return Results.Problem(statusCode: 400, title: "Too many samples",
                detail: $"At most {MaxSamplesPerRequest} samples per request.");

        var response = await ingestion.IngestAsync(user.CompanyId(), truckId, request, ct);
        return Results.Accepted(uri: null, value: response); 
    })
    .RequireAuthorization("Ingest");

app.MapClockEndpoints();
app.MapDashboardEndpoints();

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

public partial class Program { }