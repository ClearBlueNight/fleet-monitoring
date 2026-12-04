using Cassandra;
using Fleet.Domain;
using Fleet.Infrastructure.Cassandra;
using Microsoft.Extensions.Options;

namespace Fleet.IntegrationTests;

public sealed class CassandraGpsHistoryStoreTests : IDisposable
{
    private static readonly DateTimeOffset Dec2Start = new(2026, 11, 30, 23, 59, 50, TimeSpan.Zero);
    private static readonly DateTimeOffset Dec3Start = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly Guid _company = Guid.NewGuid();
    private readonly Guid _truck = Guid.NewGuid();
    private readonly CassandraSessionProvider _provider;
    private readonly CassandraGpsHistoryStore _store;

    public CassandraGpsHistoryStoreTests()
    {
        _provider = new CassandraSessionProvider(
            Options.Create(new CassandraOptions { UseLocalhostTranslator = true }));
        _store = new CassandraGpsHistoryStore(_provider);
    }

    public void Dispose()
    {
        var session = _provider.GetSessionAsync().GetAwaiter().GetResult();
        var delete = session.Prepare(
            "DELETE FROM gps_by_truck_day WHERE company_id = ? AND truck_id = ? AND day = ?");
        foreach (var day in new[] { new LocalDate(2026, 11, 30), new LocalDate(2026, 12, 1) })
            session.Execute(delete.Bind(_company, _truck, day));
        _provider.Dispose();
    }

    private static TruckSample Sample(DateTimeOffset at, double lat) =>
        new(at, new GeoPosition(lat, 13.4, 90), 80, true,
            new EngineReading(85, 1300, 4.0, 1000),
            new FuelReading(70, 27, 10, 50_000),
            0.0);

    private Task Seed() => _store.AppendAsync(_company, _truck,
        new[] { Sample(Dec2Start, 1), Sample(Dec3Start, 2), Sample(Dec3Start.AddSeconds(10), 3) }, default);

    [Fact]
    public async Task Range_across_two_days_returns_points_in_time_order()
    {
        await Seed();

        var page = await _store.GetPositionsAsync(
            _company, _truck, Dec3Start.AddHours(-1), Dec3Start.AddHours(1), 100, null, default);

        Assert.Equal(new[] { 1.0, 2.0, 3.0 }, page.Points.Select(p => p.Lat));
        Assert.Null(page.NextPageToken);
    }

    [Fact]
    public async Task Paging_continues_across_the_day_boundary()
    {
        await Seed();
        var from = Dec3Start.AddHours(-1);
        var to = Dec3Start.AddHours(1);

        var first = await _store.GetPositionsAsync(_company, _truck, from, to, 2, null, default);
        Assert.Equal(new[] { 1.0, 2.0 }, first.Points.Select(p => p.Lat));
        Assert.NotNull(first.NextPageToken);

        var second = await _store.GetPositionsAsync(_company, _truck, from, to, 2, first.NextPageToken, default);
        Assert.Equal(new[] { 3.0 }, second.Points.Select(p => p.Lat));
        Assert.Null(second.NextPageToken);
    }

    [Fact]
    public async Task End_of_the_range_is_exclusive()
    {
        await Seed();

        var page = await _store.GetPositionsAsync(
            _company, _truck, Dec3Start, Dec3Start.AddSeconds(10), 100, null, default);

        Assert.Equal(new[] { 2.0 }, page.Points.Select(p => p.Lat));
    }

    [Fact]
    public async Task Appending_the_same_samples_twice_does_not_create_duplicates()
    {
        await Seed();
        await Seed();

        var page = await _store.GetPositionsAsync(
            _company, _truck, Dec3Start.AddHours(-1), Dec3Start.AddHours(1), 100, null, default);

        Assert.Equal(3, page.Points.Count);
    }

    [Fact]
    public async Task Malformed_page_token_is_rejected()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _store.GetPositionsAsync(
            _company, _truck, Dec3Start, Dec3Start.AddHours(1), 10, "garbage", default));
    }
}