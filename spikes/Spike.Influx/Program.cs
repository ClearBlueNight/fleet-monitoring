using System.Diagnostics;
using System.Globalization;
using InfluxDB3.Client;
using InfluxDB3.Client.Config;

// Connect
using var client = new InfluxDBClient(new ClientConfig
{
    Host = "http://localhost:8181",
    Database = "telemetry"      // 30day retention
});

const string company = "11111111-1111-1111-1111-111111111111";
const string truck   = "00000000-0000-0000-0000-000000000001";

string Num(double d) => d.ToString("R", CultureInfo.InvariantCulture);
string Ns(DateTimeOffset ts) => 
    (ts.ToUnixTimeMilliseconds() * 1_000_000L).ToString(CultureInfo.InvariantCulture);
string Iso(DateTimeOffset d) =>
    d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

List<string> BuildDay(DateTimeOffset dayStart)
{
    var lines = new List<string>(8640 * 3);
    var tags = $"company_id={company},truck_id={truck}";

    for(var i = 0; i < 8640; i++)
    {
        var ns = Ns(dayStart.AddSeconds(i * 10));
        var hours = i * 10 / 3600.0;

        var idling = i % 1000 < 20;
        var speed = idling ? 0.0 : 70 + 20 * Math.Sin(i / 100.0);
        var accel = i % 500 == 0 ? -4.0 : 0.5 * Math.Sin(i / 20.0); // hard stop

        lines.Add($"engine,{tags} engine_temp_c={Num(85 + 10 * Math.Sin(i / 360.0))}," +
                  $"rpm={1200 + (int)(400 * Math.Sin(i / 50.0))}i," +
                  $"oil_pressure_bar={Num(4 + 0.5 * Math.Sin(i / 200.0))}," +
                  $"engine_hours={Num(1000 + hours)} {ns}");

        lines.Add($"fuel,{tags} fuel_level_pct={Num(100 - i * 0.005)}," +
                  $"fuel_rate_lph={Num(27 + 5 * Math.Sin(i / 150.0))}," +
                  $"fuel_used_l={Num(hours * 27)}," +
                  $"odometer_km={Num(50_000 + hours * 70)} {ns}");

        lines.Add($"driving,{tags} speed_kmh={Num(speed)}," +
                  $"accel_ms2={Num(accel)}," +
                  $"idling={(idling ? "true" : "false")} {ns}");
    }
    return lines;
}

async Task WriteDay(DateTimeOffset dayStart)
{
    var lines = BuildDay(dayStart);
    foreach(var chunk in lines.Chunk(5000)) // 5k page
        await client.WriteRecordAsync(record: string.Join("\n", chunk));
}

var todayStart = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
var oldDay = todayStart.AddDays(-6);
var recentDay = todayStart.AddDays(-1);

var sw = Stopwatch.StartNew();
await WriteDay(oldDay);
await WriteDay(recentDay);
sw.Stop();
Console.WriteLine($"Wrote {2 * 8640 * 3:N0} lines in {sw.ElapsedMilliseconds:N0} ms " + 
                  $"({2 * 8640 * 3 / sw.Elapsed.TotalSeconds:N0}) lines/s");

await Task.Delay(2000); // server flush write ~1per 1s

async Task<long> CountAsync(string table, DateTimeOffset from, DateTimeOffset to)
{
    var sql = $"SELECT count(*) FROM {table} " + 
              $"WHERE truck_id = '{truck}' AND time >= '{Iso(from)}' AND time < '{Iso(to)}'";
    await foreach(var row in client.Query(query: sql))
        return Convert.ToInt64(row[0]);

    return -1;
}

foreach(var table in new[] { "engine", "fuel", "driving"})
{
    var oldCount = await CountAsync(table, oldDay, oldDay.AddDays(1));
    var recentCount = await CountAsync(table, recentDay, recentDay.AddDays(1));
    var bothCount = await CountAsync(table, oldDay, todayStart);
    Console.WriteLine($"{table, -8} 6 days ago: {oldCount}, yesterday: {recentCount}, whole range: {bothCount}");
}

Console.WriteLine("(expected [8640, 8640, 17280] for every table)");

async Task PrintAsync(string title, string sql, Dictionary<string, object>? parameters = null)
{
    Console.WriteLine($"-- {title}");
    try
    {
        await foreach (var row in client.Query(query: sql, namedParameters: parameters))
            Console.WriteLine("     " + string.Join(" | ", row.Select(v => v?.ToString() ?? "null")));
    }
    catch(Exception ex)
    {
        Console.WriteLine($"    ERROR: {ex.GetType().Name}: {ex.Message}");
    }
}

var rangeFrom = Iso(recentDay);
var rangeTo = Iso(recentDay.AddDays(1));
var dayFilter = $"truck_id = '{truck}' AND time >= '{rangeFrom}' AND time < '{rangeTo}'";

// Time-bucket aggregation
await PrintAsync("engine temp per 5 min, 10:00-11:00 (Expected 12 rows)",
    $"SELECT date_bin(INTERVAL '5 minutes', time) AS bucket, " + 
    $"avg(engine_temp_c) AS avg_temp, min(engine_temp_c) AS min_temp, max(engine_temp_c) AS max_temp " + 
    $"FROM engine WHERE truck_id = '{truck}' " + 
    $"AND time >= '{Iso(recentDay.AddHours(10))}' AND time < '{Iso(recentDay.AddHours(11))}' " + 
    $"GROUP BY bucket ORDER BY bucket");

// Q params: which forms does the server accept?
var countSql = "SELECT count(*) FROM engine WHERE truck_id = $truck AND time >= $from AND time < $to";

await PrintAsync("param: tag as string, time as string (expected 8640)", countSql, 
    new Dictionary<string, object> { ["truck"] = truck, ["from"] = rangeFrom, ["to"] = rangeTo });

// Doesnt accet this one
// await PrintAsync("param: tag as string, time as string (expected 8640)", countSql, 
//     new Dictionary<string, object> 
//         { ["truck"] = truck, ["from"] = recentDay.UtcDateTime, ["to"] = recentDay.AddDays(1).UtcDateTime });

// Fuel efficiency 
await PrintAsync("fuel efficiency yesterday",
    $"SELECT max(fuel_used_l) - min(fuel_used_l) AS fuel_l, " +
    $"max(odometer_km) - min(odometer_km) AS km, " +
    $"100.0 * (max(fuel_used_l) - min(fuel_used_l)) / NULLIF(max(odometer_km) - min(odometer_km), 0) AS l_per_100km " +
    $"FROM fuel WHERE {dayFilter}");

// Idling and harsh braking
await PrintAsync("idle samples yesterday (expected 180)",
    $"SELECT sum(CASE WHEN idling THEN 1 ELSE 0 END) AS idle_samples FROM driving WHERE {dayFilter}");

await PrintAsync("harsh braking count (expected 18)",
    $"SELECT count(*) FROM driving WHERE accel_ms2 < -3.0 AND {dayFilter}");

await PrintAsync("first 3 harsh brakes (expected 00:00:00, 01:23:20, 02:46:40)",
    $"SELECT time, accel_ms2 FROM driving WHERE accel_ms2 < -3.0 AND {dayFilter} ORDER BY time LIMIT 3");

// Rewrite both days: bigger batches, in parallel, same data
async Task WriteParallel(params DateTimeOffset[] days)
{
    var all = days.SelectMany(BuildDay).ToList();
    var writes = all.Chunk(13_000).Select(c => client.WriteRecordAsync(record: string.Join("\n", c)));
    await Task.WhenAll(writes);
}

sw.Restart();
await WriteParallel(oldDay, recentDay);
sw.Stop();
Console.WriteLine($"Parallel rewrite of {2 * 8640 * 3:N0} lines: {sw.ElapsedMilliseconds:N0} ms " +
                  $"({2 * 8640 * 3 / sw.Elapsed.TotalSeconds:N0} lines/s)");

await Task.Delay(2000);
Console.WriteLine($"engine rows after rewrite (expected 17280, not doubled): " +
                  $"{await CountAsync("engine", oldDay, todayStart)}");

// correcting a single point
var fixTs = recentDay.AddHours(10);
var fixFilter = $"truck_id = '{truck}' AND time = '{Iso(fixTs)}'";

await PrintAsync("BEFORE correction (temp | rpm | oil pressure)", 
    $"SELECT engine_temp_c, rpm, oil_pressure_bar, FROM engine WHERE {fixFilter}");

// same table + same tags + same timestamp, but ONLY one field
await client.WriteRecordAsync(
    record: $"engine,company_id={company},truck_id={truck} engine_temp_c=999 {Ns(fixTs)}");
await Task.Delay(2000);

await PrintAsync("AFTER correction (temp should be 999; are rpm and oil pressure kept or null?)",
    $"SELECT engine_temp_c, rpm, oil_pressure_bar FROM engine WHERE {fixFilter}");
Console.WriteLine($"engine rows after correction (expected 17280): " +
                  $"{await CountAsync("engine", oldDay, todayStart)}");

// Retention: a point older than this database's 30-day retention
var tooOld = todayStart.AddDays(-40);
try
{
    await client.WriteRecordAsync(
        record: $"engine.company_id={company},truck_id={truck} engine_temp_c=1 {Ns(tooOld)}");
    
    Console.WriteLine("40-day-old point: write ACCEPTED");
}
catch( Exception ex)
{
    Console.WriteLine($"40-day-old point: write REJECTED - {ex.GetType().Name}: {ex.Message}");
}
await Task.Delay(2000);
await PrintAsync("rows older than 35 days (0 = rejected or filtered out, 1 = stored)",
    $"SELECT count(*) FROM engine WHERE time < '{Iso(todayStart.AddDays(-35))}'");

// Delete a whole table (scratch table, nothing we need)
await client.WriteRecordAsync(record: $"scratch_test,truck_id={truck} v=1 {Ns(todayStart)}");
await Task.Delay(2000);
await PrintAsync("scratch_test rows before delete (expect 1)", "SELECT count(*) FROM scratch_test");

using var http = new HttpClient();
var response = await http.DeleteAsync(
    "http://localhost:8181/api/v3/configure/table?db=telemetry&table=scratch_test");
Console.WriteLine($"DELETE table -> HTTP {(int)response.StatusCode}");

await Task.Delay(1000);
await PrintAsync("scratch_test after delete (expect an error: table not found)",
    "SELECT count(*) FROM scratch_test");
Console.WriteLine($"engine table untouched: {await CountAsync("engine", oldDay, todayStart)} rows (expect 17280)");
return 0;