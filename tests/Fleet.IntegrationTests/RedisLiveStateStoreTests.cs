using Fleet.Domain;
using Fleet.Infrastructure.Redis;
using StackExchange.Redis;

namespace Fleet.IntegrationTests;

public sealed class RedisLiveStateStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid _company = Guid.NewGuid();
    private readonly ConnectionMultiplexer _mux;
    private readonly RedisLiveStateStore _store;

    public RedisLiveStateStoreTests()
    {
        var password = Environment.GetEnvironmentVariable("REDIS_PASSWORD")
            ?? throw new InvalidOperationException("Set REDIS_PASSWORD (same val as in .env)");

        var config = ConfigurationOptions.Parse("localhost:6379");
        config.Password = password;
        _mux = ConnectionMultiplexer.Connect(config);
        _store = new RedisLiveStateStore(_mux, TimeProvider.System);
    }

    public void Dispose()
    {
        var server = _mux.GetServer(_mux.GetEndPoints()[0]);
        foreach(var key in server.Keys(pattern: $"fleet:{_company}:*").ToArray())
            _mux.GetDatabase().KeyDelete(key);
        _mux.Dispose();
    }

    private static TruckSample Sample(DateTimeOffset at, double lat = 52.52, double speed = 80, bool engineOn = true) =>
        new(at, new Domain.GeoPosition(lat, 13.405, 90), speed, engineOn,
            new EngineReading(85, 1300, 4.0, 1000),
            new FuelReading(70, 27, 10, 50_000),
            0.2);
    
    [Fact]
    public async Task First_sample_is_applied_and_can_be_read_back()
    {
        var truck = Guid.NewGuid();

        var result = await _store.ApplySampleAsync(_company, truck, Sample(T0), TruckStatus.Moving, default);
        var state = await _store.GetTruckAsync(_company, truck, default);

        Assert.True(result.Applied);
        Assert.Null(result.PreviousStatus);
        Assert.NotNull(state);
        Assert.Equal(52.52, state!.Lat);
        Assert.Equal(TruckStatus.Moving, state.status);
        Assert.Equal(T0, state.LastEventTime);
    }

    [Fact]
    public async Task Older_sample_is_rejected_and_doesn_not_overwrite_state()
    {
        var truck = Guid.NewGuid();
        await _store.ApplySampleAsync(_company, truck, Sample(T0, lat:52.52), TruckStatus.Moving, default);

        var stale = await _store.ApplySampleAsync(_company, truck, Sample(T0.AddSeconds(-1), lat:1.0), TruckStatus.Stopped, default);
        var state = await _store.GetTruckAsync(_company, truck, default);

        Assert.False(stale.Applied);
        Assert.Equal(52.52, state!.Lat);
        Assert.Equal(TruckStatus.Moving, state.status);        
    }

    [Fact]
    public async Task Sample_with_the_same_timestamp_is_rejected()
    {
        var truck = Guid.NewGuid();
        await _store.ApplySampleAsync(_company, truck, Sample(T0), TruckStatus.Moving, default);

        var duplicate = await _store.ApplySampleAsync(_company, truck, Sample(T0), TruckStatus.Moving, default);
        Assert.False(duplicate.Applied);
    }

    [Fact]
    public async Task Status_change_moves_the_truck_between_the_status_counts()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await _store.ApplySampleAsync(_company, a, Sample(T0), TruckStatus.Moving, default);        
        await _store.ApplySampleAsync(_company, b, Sample(T0, speed: 0), TruckStatus.Idle, default);        

        var before = await _store.GetStatusCountsAsync(_company, default);
        Assert.Equal(1, before[TruckStatus.Moving]);
        Assert.Equal(1, before[TruckStatus.Idle]);

        var change = await _store.ApplySampleAsync(_company, a, Sample(T0.AddSeconds(10), speed:0), TruckStatus.Idle, default );

        var after = await _store.GetStatusCountsAsync(_company, default);
        Assert.Equal(TruckStatus.Moving, change.PreviousStatus);
        Assert.Equal(0, after[TruckStatus.Moving]);
        Assert.Equal(2, after[TruckStatus.Idle]);
    }

    [Fact]
    public async Task Unknown_truck_returns_null()
    {
        var state = await _store.GetTruckAsync(_company, Guid.NewGuid(), default);
        Assert.Null(state);
    }
}