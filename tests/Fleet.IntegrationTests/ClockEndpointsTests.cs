using System.Net;
using System.Net.Http.Json;
using Fleet.Contracts.Clock;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Fleet.IntegrationTests;

public sealed class ClockEndpointsTests : IDisposable
{
    private static readonly DateTimeOffset SimTime = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    private readonly FleetApiFactory _factory = new();
    private readonly HttpClient _ingest;
    private readonly HttpClient _dashboard;

    public ClockEndpointsTests()
    {
        _ingest = _factory.CreateClient();
        _ingest.DefaultRequestHeaders.Add("X-Api-Key", FleetApiFactory.IngestKey);
        _dashboard = _factory.CreateClient();
        _dashboard.DefaultRequestHeaders.Add("X-Api-Key", FleetApiFactory.DashboardKey);
    }

    public void Dispose()
    {
        _factory.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().KeyDelete(_factory.ClockKey);
        _ingest.Dispose();
        _dashboard.Dispose();
        _factory.Dispose();
    }

    private Task<HttpResponseMessage> Heartbeat(long simTimeMs, double speed, string state) =>
        _ingest.PostAsJsonAsync("/ingest/v1/clock", new ClockHeartbeatRequest(simTimeMs, speed, state));

    private Task<ClockDto?> ReadClock() => _dashboard.GetFromJsonAsync<ClockDto>("/api/v1/clock");

    [Fact]
    public async Task Without_a_simulator_the_clock_is_the_wall_clock()
    {
        var clock = await ReadClock();

        Assert.Equal("None", clock!.State);
        Assert.InRange((DateTimeOffset.UtcNow - clock.SimNow).Duration().TotalSeconds, 0, 5);
    }

    [Fact]
    public async Task A_heartbeat_sets_the_clock_and_it_can_be_read_back()
    {
        var post = await Heartbeat(SimTime.ToUnixTimeMilliseconds(), 30, "Running");
        var clock = await ReadClock();

        Assert.Equal(HttpStatusCode.NoContent, post.StatusCode);
        Assert.Equal("Running", clock!.State);
        Assert.Equal(30, clock.Speed);
        Assert.False(clock.Stale);
        Assert.InRange((clock.SimNow - SimTime).TotalSeconds, 0, 300);     // a few wall seconds, times 30
    }

    [Fact]
    public async Task A_paused_clock_does_not_advance()
    {
        await Heartbeat(SimTime.ToUnixTimeMilliseconds(), 30, "Paused");
        await Task.Delay(1500);

        var clock = await ReadClock();

        Assert.Equal(SimTime, clock!.SimNow);
        Assert.Equal("Paused", clock.State);
    }

    [Theory]
    [InlineData(1_797_000_000_000L, 30.0, "banana")]       // unknown state
    [InlineData(1_797_000_000_000L, 30.0, "7")]            // a number is not a state
    [InlineData(1_797_000_000_000L, 30.0, "None")]         // None is only ever computed, never sent
    [InlineData(1_797_000_000_000L, -1.0, "Running")]      // negative speed
    [InlineData(1_797_000_000_000L, 5000.0, "Running")]    // absurd speed
    [InlineData(0L, 30.0, "Running")]                      // the year 1970
    public async Task Invalid_heartbeats_are_rejected(long simTimeMs, double speed, string state)
    {
        var response = await Heartbeat(simTimeMs, speed, state);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Keys_and_scopes_are_enforced()
    {
        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/clock")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await _ingest.GetAsync("/api/v1/clock")).StatusCode);

        var wrong = await _dashboard.PostAsJsonAsync("/ingest/v1/clock",
            new ClockHeartbeatRequest(SimTime.ToUnixTimeMilliseconds(), 30, "Running"));
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
    }
}