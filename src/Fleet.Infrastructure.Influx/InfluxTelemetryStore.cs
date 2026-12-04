using System.Globalization;
using Fleet.Application.Abstractions;
using Fleet.Domain;
using InfluxDB3.Client;

namespace Fleet.Infrastructure.Influx;

public sealed class InfluxTelemetryStore(IInfluxDBClient client) : ITelemetryStore, ITelemetryReader
{
    public const int LinesPerRequest = 10_000;
    public const int SampleIntervalSeconds = 10;

    public async Task WriteAsync(Guid companyId, Guid truckId, IReadOnlyList<TruckSample> samples, CancellationToken ct)
    {
        var tags = $"company_id={companyId},truck_id={truckId}";
        var lines = new List<string>(samples.Count * 3);

        foreach(var s in samples)
        {
            var ns = (s.EventTime.ToUnixTimeMilliseconds() * 1_000_000L).ToString(CultureInfo.InvariantCulture);

            lines.Add($"engine,{tags} engine_temp_c={Num(s.Engine.TempC)},rpm={Int(s.Engine.Rpm)}i," +
                      $"oil_pressure_bar={Num(s.Engine.OilPressureBar)},engine_hours={Num(s.Engine.EngineHours)} {ns}");

            lines.Add($"fuel,{tags} fuel_level_pct={Num(s.Fuel.LevelPct)},fuel_rate_lph={Num(s.Fuel.RateLph)}," +
                      $"fuel_used_l={Num(s.Fuel.UsedL)},odometer_km={Num(s.Fuel.OdometerKm)} {ns}");

            lines.Add($"driving,{tags} speed_kmh={Num(s.SpeedKmh)},accel_ms2={Num(s.AccelMs2)}," +
                      $"idling={(s.Idling ? "true" : "false")} {ns}");
        }

        var requests = lines.Chunk(LinesPerRequest)
            .Select(chunk => client.WriteRecordAsync(record: string.Join("\n", chunk)));
        await Task.WhenAll(requests).WaitAsync(ct);
    }

    public async Task<IReadOnlyList<EngineBucket>> GetEngineSeriesAsync(
        Guid companyId, Guid truckId, DateTimeOffset from, DateTimeOffset to, int maxPoints, CancellationToken ct)
    {
        var bucketSeconds = BucketSeconds(from, to, maxPoints);

        var sql = 
            $"SELECT date_bin(INTERVAL '{bucketSeconds} seconds', time) AS bucket, " +
            "avg(engine_temp_c), min(engine_temp_c), max(engine_temp_c), avg(rpm), avg(oil_pressure_bar) " +
            "FROM engine " +
            "WHERE company_id = $company AND truck_id = $truck AND time >= $from AND time < $to " +
            "GROUP BY bucket ORDER BY bucket";

        var parameters = new Dictionary<string, object>
        {
            ["company"] = companyId.ToString(),
            ["truck"] = truckId.ToString(),
            ["from"] = Iso(from),
            ["to"] = Iso(to),
        };

        var result = new List<EngineBucket>();
        await foreach(var row in client.Query(query: sql, namedParameters: parameters).WithCancellation(ct))
            result.Add(new EngineBucket(ToTime(row[0]!), D(row[1]!), D(row[2]!), D(row[3]!), D(row[4]!), D(row[5]!)));
        return result;
    }

    public static int BucketSeconds(DateTimeOffset from, DateTimeOffset to, int maxPoints)
    {
        var rangeSeconds = Math.Max(1.0, (to - from).TotalSeconds);
        var raw = (int)Math.Ceiling(rangeSeconds / Math.Max(1, maxPoints));
        var rounded = (int)Math.Ceiling(raw / (double)SampleIntervalSeconds) * SampleIntervalSeconds;
        return Math.Max(SampleIntervalSeconds, rounded);
    }

    private static string Num(double d) => d.ToString("R", CultureInfo.InvariantCulture);
    private static string Int(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static string Iso(DateTimeOffset t) =>
        t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static double D(object value) => Convert.ToDouble(value, CultureInfo.InvariantCulture);

    // Influx returns a raw 'time' column as nanoseconds (long) but date_bin as a date.
    private static DateTimeOffset ToTime(object value) => value switch
    {
        DateTimeOffset dto => dto.ToUniversalTime(),
        DateTime dt => new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)),
        long ns => DateTimeOffset.UnixEpoch.AddTicks(ns / 100),
        _ => throw new InvalidOperationException($"Unexpected time type {value.GetType()}")
    };
}