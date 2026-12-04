using Fleet.Application.Abstractions;
using Fleet.Domain;
using Fleet.Infrastructure.Influx;
using InfluxDB3.Client;
using InfluxDB3.Client.Config;

namespace Fleet.IntegrationTests;

public sealed class InfluxTelemetryStoreTests : IDisposable
{
    private readonly InfluxDBClient _client =
        new(new ClientConfig { Host = "http://localhost:8181", Database = "telemetry_test" });
    private readonly InfluxTelemetryStore _store;

    // One hour that starts on the full hour, two hours ago (inside the 7 day retention of the test database).
    private static readonly DateTimeOffset HourStart = StartOfHour();

    public InfluxTelemetryStoreTests() => _store = new InfluxTelemetryStore(_client);

    public void Dispose() => _client.Dispose();

    private static DateTimeOffset StartOfHour()
    {
        var now = DateTimeOffset.UtcNow;
        return new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero).AddHours(-2);
    }

    private static List<TruckSample> OneHour(double engineTemp) =>
        Enumerable.Range(0, 360).Select(i => new TruckSample(
            HourStart.AddSeconds(i * 10),
            new GeoPosition(52.5, 13.4, 90), 80, true,
            new EngineReading(engineTemp, 1500, 4.0, 1000),
            new FuelReading(70, 27, 10, 50_000),
            0.0)).ToList();

    // Writes are buffered by the server for about a second, so poll instead of sleeping blindly.
    private async Task<IReadOnlyList<EngineBucket>> ReadWhenVisible(
        Guid company, Guid truck, int maxPoints, int expectedBuckets)
    {
        IReadOnlyList<EngineBucket> rows = [];
        for (var attempt = 0; attempt < 20; attempt++)
        {
            rows = await _store.GetEngineSeriesAsync(
                company, truck, HourStart, HourStart.AddHours(1), maxPoints, default);
            if (rows.Count == expectedBuckets) break;
            await Task.Delay(500);
        }
        return rows;
    }

    [Fact]
    public async Task One_hour_of_samples_becomes_twelve_five_minute_buckets()
    {
        var company = Guid.NewGuid();
        var truck = Guid.NewGuid();
        await _store.WriteAsync(company, truck, OneHour(engineTemp: 80), default);

        var buckets = await ReadWhenVisible(company, truck, maxPoints: 12, expectedBuckets: 12);

        Assert.Equal(12, buckets.Count);
        Assert.Equal(HourStart, buckets[0].Time);
        Assert.All(buckets, b =>
        {
            Assert.Equal(80, b.AvgTempC, precision: 6);
            Assert.Equal(80, b.MinTempC, precision: 6);
            Assert.Equal(80, b.MaxTempC, precision: 6);
            Assert.Equal(1500, b.AvgRpm, precision: 6);
        });
        Assert.Equal(buckets.OrderBy(b => b.Time).Select(b => b.Time), buckets.Select(b => b.Time));
    }

    [Fact]
    public async Task Another_truck_of_the_same_company_is_not_mixed_in()
    {
        var company = Guid.NewGuid();
        var truckA = Guid.NewGuid();
        var truckB = Guid.NewGuid();
        await _store.WriteAsync(company, truckA, OneHour(engineTemp: 80), default);
        await _store.WriteAsync(company, truckB, OneHour(engineTemp: 50), default);

        var buckets = await ReadWhenVisible(company, truckA, maxPoints: 12, expectedBuckets: 12);

        Assert.All(buckets, b => Assert.Equal(80, b.AvgTempC, precision: 6));
    }

    [Theory]
    [InlineData(3_600, 12, 300)]       // 1 hour, 12 points   -> 5 minutes
    [InlineData(3_600, 1_000, 10)]     // never finer than the 10 s sampling interval
    [InlineData(86_400, 800, 110)]     // 1 day, 800 points   -> 108 s rounded up to 110
    [InlineData(604_800, 800, 760)]    // 7 days, 800 points  -> 756 s rounded up to 760
    public void Bucket_size_fits_the_requested_number_of_points(int rangeSeconds, int maxPoints, int expected)
    {
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected,
            InfluxTelemetryStore.BucketSeconds(from, from.AddSeconds(rangeSeconds), maxPoints));
    }
}