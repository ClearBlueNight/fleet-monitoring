using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cassandra;
using Fleet.Contracts.Dashboard;
using Fleet.Contracts.Ingestion;
using Fleet.Infrastructure.Cassandra;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Fleet.IntegrationTests;

public sealed class IngestAndReadEndToEndTests : IDisposable
{
    private readonly FleetApiFactory _factory = new();
    private readonly HttpClient _ingest;
    private readonly HttpClient _dashboard;
    private readonly Guid _truck = Guid.NewGuid();

    private readonly DateTimeOffset _t0 = StartOfMinuteHalfAnHourAgo();

    public IngestAndReadEndToEndTests()
    {
        _ingest = _factory.CreateClient();
        _ingest.DefaultRequestHeaders.Add("X-Api-Key", FleetApiFactory.IngestKey);
        _dashboard = _factory.CreateClient();
        _dashboard.DefaultRequestHeaders.Add("X-Api-Key", FleetApiFactory.DashboardKey);
    }

    public void Dispose()
    {
        var redis = _factory.Services.GetRequiredService<IConnectionMultiplexer>();
        var server = redis.GetServer(redis.GetEndPoints()[0]);
        foreach (var key in server.Keys(pattern: $"Fleet:{_factory.CompanyId}:*").ToArray())
            redis.GetDatabase().KeyDelete(key);

        var provider = _factory.Services.GetRequiredService<CassandraSessionProvider>();
        var session = provider.GetSessionAsync().GetAwaiter().GetResult();
        var delete = session.Prepare(
            "DELETE FROM gps_by_truck_day WHERE company_id = ? AND truck_id = ? AND day = ?"
        );
        foreach( var t in new[] { _t0, _t0.AddSeconds(29)})
            session.Execute(delete.Bind(_factory.CompanyId, _truck, new LocalDate(t.Year, t.Month, t.Day)));

        _ingest.Dispose();
        _dashboard.Dispose();
        _factory.Dispose();
    }

    // Helper methods
    private static DateTimeOffset StartOfMinuteHalfAnHourAgo()
    {
        var t = DateTimeOffset.UtcNow.AddMinutes(-30);
        return new DateTimeOffset(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, TimeSpan.Zero);
    }

    private string Base => $"/api/v1/companies/{_factory.CompanyId}";
    private static string Z(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
    private static SampleDto Sample(DateTimeOffset at, double lat = 52.52, double speed = 80) =>
        new(at, new PositionDto(lat, 13.405, 90), speed, true,
            new EngineDto(86, 1400, 4.1, 1234.5),
            new FuelDto(71, 27, 12, 50_100),
            0.3);

    private SampleDto[] ThreeSamples() => [Sample(_t0), Sample(_t0.AddSeconds(10)), Sample(_t0.AddSeconds(20))];
    private Task<HttpResponseMessage> Ingest(bool backfill, params SampleDto[] samples) =>
        _ingest.PostAsJsonAsync($"/ingest/v1/vehicles/{_truck}/samples", new IngestSamplesRequest(backfill, samples));
    private static async Task<T> Read<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>())!;

    private string PositionsUrl => $"{Base}/trucks/{_truck}/positions?from={Z(_t0.AddMinutes(-1))}&to={Z(_t0.AddMinutes(1))}";
    private string EngineUrl => $"{Base}/trucks/{_truck}/telemetry/engine?from={Z(_t0)}&to={Z(_t0.AddSeconds(60))}&maxPoints=10";

     private async Task<EngineBucketDto[]> EngineBucketsWhenVisible(int expected)
    {
        EngineBucketDto[] buckets = [];
        for (var i = 0; i < 20; i++)
        {
            buckets = await Read<EngineBucketDto[]>(await _dashboard.GetAsync(EngineUrl));
            if (buckets.Length == expected) break;
            await Task.Delay(500);
        }
        return buckets;
    }

    // 
    [Fact]
    public async Task Ingesting_three_samples_is_accepted()
    {
        var response = await Ingest(false, ThreeSamples());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await Read<IngestSamplesResponse>(response);
        Assert.Equal(3, body.Accepted);
        Assert.Equal(0, body.SkippedForLiveState);
        Assert.Empty(body.Rejected);
    }

    [Fact]
    public async Task Live_state_shows_the_newest_sample_and_the_fleet_stats_count_it()
    {
        await Ingest(false, ThreeSamples());

        var truck = await Read<TruckStateDto>(await _dashboard.GetAsync($"{Base}/trucks/{_truck}"));
        Assert.Equal("Moving", truck.Status);
        Assert.Equal(_t0.AddSeconds(20), truck.LastEventTime);

        var stats = await Read<FleetStatsDto>(await _dashboard.GetAsync($"{Base}/fleet/stats"));
        Assert.Equal(1, stats.TrucksByStatus["Moving"]);
        Assert.Equal(1, stats.Total);                      // own random company: nobody else's trucks
    }

    [Fact]
    public async Task History_returns_the_three_positions_in_time_order()
    {
        await Ingest(false, ThreeSamples());

        var page = await Read<GpsPageDto>(await _dashboard.GetAsync(PositionsUrl));

        Assert.Equal(3, page.Points.Count);
        Assert.Equal(new[] { _t0, _t0.AddSeconds(10), _t0.AddSeconds(20) }, page.Points.Select(p => p.Time));
        Assert.Null(page.NextPageToken);
    }

    [Fact]
    public async Task Engine_telemetry_returns_three_ten_second_buckets()
    {
        await Ingest(false, ThreeSamples());

        var buckets = await EngineBucketsWhenVisible(expected: 3);

        Assert.Equal(3, buckets.Length);
        Assert.All(buckets, b => Assert.Equal(86, b.AvgTempC, precision: 6));
    }

    [Fact]
    public async Task Sending_the_same_batch_twice_creates_no_duplicates()
    {
        await Ingest(false, ThreeSamples());

        var second = await Read<IngestSamplesResponse>(await Ingest(false, ThreeSamples()));

        Assert.Equal(3, second.Accepted);
        Assert.Equal(3, second.SkippedForLiveState);       // Redis: nothing newer
        var page = await Read<GpsPageDto>(await _dashboard.GetAsync(PositionsUrl));
        Assert.Equal(3, page.Points.Count);                // Cassandra: overwritten, not doubled
    }

    [Fact]
    public async Task Backfill_writes_history_but_leaves_the_live_state_alone()
    {
        var response = await Ingest(true, ThreeSamples());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _dashboard.GetAsync($"{Base}/trucks/{_truck}")).StatusCode);
        var page = await Read<GpsPageDto>(await _dashboard.GetAsync(PositionsUrl));
        Assert.Equal(3, page.Points.Count);
    }

    [Fact]
    public async Task Invalid_sample_is_reported_with_its_index_and_reason()
    {
        var response = await Ingest(false, Sample(_t0), Sample(_t0.AddSeconds(10), lat: 99));

        var body = await Read<IngestSamplesResponse>(response);
        Assert.Equal(1, body.Accepted);
        var rejected = Assert.Single(body.Rejected);
        Assert.Equal(1, rejected.Index);
        Assert.Equal("invalid_lat", rejected.Reason);
    }

    // security and input checks
     [Fact]
    public async Task No_key_gives_401()
    {
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Base}/fleet/stats")).StatusCode);
    }

    [Fact]
    public async Task A_key_with_the_wrong_scope_gives_403()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _ingest.GetAsync($"{Base}/fleet/stats")).StatusCode);

        var response = await _dashboard.PostAsJsonAsync(
            $"/ingest/v1/vehicles/{_truck}/samples", new IngestSamplesRequest(false, [Sample(_t0)]));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Another_companys_url_gives_403_even_with_a_valid_key()
    {
        var other = $"/api/v1/companies/{Guid.NewGuid()}/fleet/stats";
        Assert.Equal(HttpStatusCode.Forbidden, (await _dashboard.GetAsync(other)).StatusCode);
    }

    [Fact]
    public async Task Bad_input_gives_400()
    {
        var reversed = $"{Base}/trucks/{_truck}/positions?from={Z(_t0.AddHours(1))}&to={Z(_t0)}";
        Assert.Equal(HttpStatusCode.BadRequest, (await _dashboard.GetAsync(reversed)).StatusCode);

        var badToken = $"{PositionsUrl}&pageToken=garbage";
        Assert.Equal(HttpStatusCode.BadRequest, (await _dashboard.GetAsync(badToken)).StatusCode);

        var empty = await Ingest(false);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    // the contract
    [Fact]
    public async Task Responses_use_the_documented_property_names()
    {
        await Ingest(false, ThreeSamples());
        await EngineBucketsWhenVisible(expected: 3);

        static void Require(JsonElement element, params string[] names)
        {
            foreach (var name in names)
                Assert.True(element.TryGetProperty(name, out _), $"missing JSON property '{name}'");
        }

        using var stats = JsonDocument.Parse(await _dashboard.GetStringAsync($"{Base}/fleet/stats"));
        Require(stats.RootElement, "trucksByStatus", "total");

        using var truck = JsonDocument.Parse(await _dashboard.GetStringAsync($"{Base}/trucks/{_truck}"));
        Require(truck.RootElement, "truckId", "lat", "lon", "heading", "speedKmh", "engineOn", "status", "lastEventTime");

        using var positions = JsonDocument.Parse(await _dashboard.GetStringAsync(PositionsUrl));
        Require(positions.RootElement, "points", "nextPageToken");
        Require(positions.RootElement.GetProperty("points")[0], "time", "lat", "lon", "heading");

        using var engine = JsonDocument.Parse(await _dashboard.GetStringAsync(EngineUrl));
        Require(engine.RootElement[0], "time", "avgTempC", "minTempC", "maxTempC", "avgRpm", "avgOilPressureBar");
    }
}