using Fleet.Application.Abstractions;
using Fleet.Application.Ingestion;
using Fleet.Contracts.Ingestion;
using Fleet.Domain;

namespace Fleet.UnitTests;

public class IngestionServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Truck = Guid.NewGuid();

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
    private sealed class FakeStores : ILiveStateStore, IGpsHistoryStore, ITelemetryStore
    {
        private DateTimeOffset? _newest;

        public List<TruckSample> LiveCalls { get; } = [];
        public List<TruckSample> GpsWritten { get; } = [];
        public List<TruckSample> TelemetryWritten { get; } = [];

        public Task<ApplyResult> ApplySampleAsync(
            Guid companyId, Guid truckId, TruckSample sample, TruckStatus status, CancellationToken ct)
        {
            LiveCalls.Add(sample);
            var applied = _newest is null || sample.EventTime > _newest;
            if (applied) _newest = sample.EventTime;
            return Task.FromResult(new ApplyResult(applied, null));
        }

        public Task AppendAsync(Guid companyId, Guid truckId, IReadOnlyList<TruckSample> samples, CancellationToken ct)
        {
            GpsWritten.AddRange(samples);
            return Task.CompletedTask;
        }

        public Task WriteAsync(Guid companyId, Guid truckId, IReadOnlyList<TruckSample> samples, CancellationToken ct)
        {
            TelemetryWritten.AddRange(samples);
            return Task.CompletedTask;
        }
    }

    private static (IngestionService Service, FakeStores Stores) Create()
    {
        var stores = new FakeStores();
        return (new IngestionService(stores, stores, stores, new FixedTimeProvider(Now)), stores);
    }

    private static SampleDto Dto(DateTimeOffset at, double lat = 52.5) => new(
        at, new PositionDto(lat, 13.4, 90), 80, true,
        new EngineDto(85, 1300, 4.0, 1000),
        new FuelDto(70, 27, 10, 50_000),
        0.2);

    private static IngestSamplesRequest Request(bool backfill, params SampleDto[] samples) => new(backfill, samples);

    [Fact]
    public async Task Valid_samples_are_written_to_all_three_stores()
    {
        var (service, stores) = Create();

        var response = await service.IngestAsync(Company, Truck,
            Request(false, Dto(Now.AddSeconds(-20)), Dto(Now.AddSeconds(-10))), default);

        Assert.Equal(2, response.Accepted);
        Assert.Equal(0, response.SkippedForLiveState);
        Assert.Empty(response.Rejected);
        Assert.Equal(2, stores.LiveCalls.Count);
        Assert.Equal(2, stores.GpsWritten.Count);
        Assert.Equal(2, stores.TelemetryWritten.Count);
    }

    [Fact]
    public async Task Invalid_sample_is_rejected_with_its_index_and_is_never_written()
    {
        var (service, stores) = Create();

        var response = await service.IngestAsync(Company, Truck,
            Request(false, Dto(Now.AddSeconds(-20)), Dto(Now.AddSeconds(-10), lat: 99)), default);

        Assert.Equal(1, response.Accepted);
        var rejected = Assert.Single(response.Rejected);
        Assert.Equal(1, rejected.Index);
        Assert.Equal("invalid_lat", rejected.Reason);
        Assert.Single(stores.GpsWritten);
        Assert.Single(stores.TelemetryWritten);
    }

    [Fact]
    public async Task Sample_older_than_the_retention_window_is_rejected_as_too_old()
    {
        var (service, stores) = Create();

        var response = await service.IngestAsync(Company, Truck,
            Request(false, Dto(Now - IngestionService.Retention - TimeSpan.FromMinutes(1))), default);

        Assert.Equal(0, response.Accepted);
        Assert.Equal("too_old", Assert.Single(response.Rejected).Reason);
        Assert.Empty(stores.GpsWritten);
    }

    [Fact]
    public async Task Backfill_skips_the_live_state_but_still_writes_history()
    {
        var (service, stores) = Create();

        var response = await service.IngestAsync(Company, Truck,
            Request(true, Dto(Now.AddDays(-3))), default);

        Assert.Equal(1, response.Accepted);
        Assert.Empty(stores.LiveCalls);
        Assert.Single(stores.GpsWritten);
        Assert.Single(stores.TelemetryWritten);
    }

    [Fact]
    public async Task Samples_reach_the_live_state_oldest_first_whatever_order_they_arrive_in()
    {
        var (service, stores) = Create();
        var t = Now.AddMinutes(-5);

        await service.IngestAsync(Company, Truck,
            Request(false, Dto(t.AddSeconds(20)), Dto(t), Dto(t.AddSeconds(10))), default);

        Assert.Equal(new[] { t, t.AddSeconds(10), t.AddSeconds(20) }, stores.LiveCalls.Select(s => s.EventTime));
    }

    [Fact]
    public async Task Late_sample_is_skipped_for_the_live_state_but_kept_in_history()
    {
        var (service, stores) = Create();
        await service.IngestAsync(Company, Truck, Request(false, Dto(Now.AddSeconds(-10))), default);

        var late = await service.IngestAsync(Company, Truck, Request(false, Dto(Now.AddSeconds(-60))), default);

        Assert.Equal(1, late.Accepted);
        Assert.Equal(1, late.SkippedForLiveState);
        Assert.Equal(2, stores.GpsWritten.Count);
        Assert.Equal(2, stores.TelemetryWritten.Count);
    }
}