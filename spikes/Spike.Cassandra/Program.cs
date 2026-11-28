using System.Diagnostics;
using Cassandra;

// Connect
var cluster = Cluster.Builder()
    .AddContactPoint("127.0.0.1")
    .WithPort(9042)
    .WithAddressTranslator(new LocalHostTranslator())
    .Build();

var session = await cluster.ConnectAsync("fleet");
Console.WriteLine($"Connected to cluster '{cluster.Metadata.ClusterName}'");
var probe = await session.ExecuteAsync(new SimpleStatement("SELECT release_version FROM system.local"));
Console.WriteLine($"Cassandra version: {probe.First().GetValue<string>("release_version")}");

// checking if data definition was correct
var companyId = Guid.Parse("11111111-1111-1111-1111-111111111111");
var truckIds = Enumerable.Range(1,12)
    .Select(i => Guid.Parse($"00000000-0000-0000-0000-{i:D12}"))
    .ToArray();

var day = DateTime.UtcNow.Date.AddDays(-1);
var localDay = new LocalDate(day.Year, day.Month, day.Day);
const int samplesPerDay = 8640;

var delete = await session
    .PrepareAsync("DELETE FROM gps_by_truck_day WHERE company_id = ? AND truck_id = ? and day = ?");
foreach(var truck in truckIds)
    await session.ExecuteAsync(delete.Bind(companyId, truck, localDay));

var insert = await session.PrepareAsync(
    "INSERT INTO gps_by_truck_day (company_id, truck_id, day, ts, lat, lon, heading, trip_id) " + 
    "VALUES (?, ?, ?, ?, ?, ?, ?, ?)");
var inFlight = new SemaphoreSlim(128); 


var done = 0;

async Task run(IStatement statement)
{
    try
    {
        await session.ExecuteAsync(statement);
        var n = Interlocked.Increment(ref done);
        if(n % 10_000 == 0) Console.WriteLine($"    {n:N0} rows inserted");;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"INSERT FAILED: {ex.GetType().Name}: {ex.Message}");
        Environment.Exit(1);
    }
    finally
    {
        inFlight.Release();
    }
}

var tasks = new List<Task>();
var sw = Stopwatch.StartNew();

foreach(var truck in truckIds)
{
    var tripId = Guid.NewGuid();
    for(var i = 0; i < samplesPerDay; i++)
    {
        await inFlight.WaitAsync(); // if all are running
        var ts = new DateTimeOffset(day, TimeSpan.Zero).AddSeconds(i * 10);
        var bound = insert.
            Bind(companyId, truck, localDay, ts, 50.0 + i * 0.0001, 10 + i * 0.0001, (short)90, tripId);
        tasks.Add(run(bound));
    }
}

await Task.WhenAll(tasks);
sw.Stop();
var total = truckIds.Length * samplesPerDay;
Console.WriteLine($"Inserted {total:N0} rows in {sw.ElapsedMilliseconds:N0} ms " + 
                  $"({total / sw.ElapsedMilliseconds:N0}) rows/s"); 

// verify
var count = await session.PrepareAsync(
    "SELECT count(*) FROM gps_by_truck_day WHERE company_id = ? AND truck_id = ? AND day = ?");
var rs = await session.ExecuteAsync(count.Bind(companyId, truckIds[0], localDay));
// 8640 output expected
Console.WriteLine($"Rows in partition of truck 1: {rs.First().GetValue<long>("count")}");

// Time-range query: 10:00-11:00 UTC
var rangeQuery = await session.PrepareAsync(
    "SELECT ts, lat, lon FROM gps_by_truck_day " + 
    "WHERE company_id = ? AND truck_id = ? AND day = ? AND ts >= ? AND ts < ?");

var rangeFrom = new DateTimeOffset(day, TimeSpan.Zero).AddHours(10);
var rangeTo = rangeFrom.AddHours(1);

var rangeRows = (await session.ExecuteAsync(
    rangeQuery.Bind(companyId, truckIds[0], localDay, rangeFrom, rangeTo))).ToList();

var firstTs = rangeRows.First().GetValue<DateTimeOffset>("ts");
var lastTs = rangeRows.Last().GetValue<DateTimeOffset>("ts");
Console.WriteLine($"Range 10:00-11:00 {rangeRows.Count} rows (expect 360), " + 
                  $"first{firstTs:HH:mm:ss}, last{lastTs:HH:mm:ss}");

// Newest point of the day: reverse the clustering order
var latestQuery = await session.PrepareAsync(
    "SELECT ts, lat FROM gps_by_truck_day " + 
    "WHERE company_id = ? AND truck_id = ? AND day = ? " +
    "ORDER BY ts DESC LIMIT 1");
var latest = (await session.ExecuteAsync(latestQuery.Bind(companyId, truckIds[0], localDay))).First();
Console.WriteLine($"Latest point: {latest.GetValue<DateTimeOffset>("ts"):HH:mm:ss} (expect 23:59:50)");

// Manual paging, 500 rows per page
var wholeDay = await session.PrepareAsync(
    "SELECT ts FROM gps_by_truck_day " + 
    "WHERE company_id = ? AND truck_id = ? AND day = ?"
);
var pageSegment = wholeDay.Bind(companyId, truckIds[0], localDay);
pageSegment.SetPageSize(500);

byte[]? pagingState = null;
var pages = 0;
var rowsSeen = 0;
var ordered = true;
DateTimeOffset? previous = null;

do
{
    pageSegment.SetPagingState(pagingState);
    var page = await session.ExecuteAsync(pageSegment);

    foreach(var row in page.Take(page.GetAvailableWithoutFetching()))
    {
        var rowTs = row.GetValue<DateTimeOffset>("ts");
        if(previous is not null && rowTs <= previous) ordered = false;
        previous = rowTs;
        rowsSeen++;
    }

    pages++;
    pagingState = page.PagingState; // Null on the last page
} while (pagingState is not null);
Console.WriteLine($"Paging: {pages} pages (expect 18), {rowsSeen} rows (expect 8640), ascending order: {ordered}");

// Idempotency: same primary key = overwrite, not duplicate
var firstSampleTs = new DateTimeOffset(day, TimeSpan.Zero);
for (var k = 0; k < 3; k++)
{
    await session.ExecuteAsync(insert.Bind(
        companyId, truckIds[0], localDay, firstSampleTs, 99.0, 99.0, (short)0, Guid.NewGuid()
    ));
}

rs = await session. ExecuteAsync(count.Bind(companyId, truckIds[0], localDay));
Console.WriteLine($"After 3 re-inserts: {rs.First().GetValue<long>("count")} rows (expect 8640)");

var pointQuery = await session.PrepareAsync(
    "SELECT lat FROM gps_by_truck_day WHERE company_id = ? AND truck_id = ? AND day = ? AND ts = ?"
);
var overwritten = (await session.ExecuteAsync(
    pointQuery.Bind(companyId, truckIds[0], localDay, firstSampleTs))).First().GetValue<double>("lat");
Console.WriteLine($"lat of the first row is now {overwritten} (expcted 99, last write wins)");

// Latency: the hour query, 50 times
var latencies = new List<double>();
for (var n = 0; n < 50; n++)
{
    var timer = Stopwatch.StartNew();
    var result = await session.ExecuteAsync(
        rangeQuery.Bind(companyId, truckIds[0], localDay, rangeFrom, rangeTo));
    _ = result.Count();
    timer.Stop();
    latencies.Add(timer.Elapsed.TotalMicroseconds);
}
latencies.Sort();
Console.WriteLine($"360-row range query: median {latencies[25]:F1} ms, " +
                  $"p95 {latencies[47]:F1} ms, max {latencies[^1]:F1} ms");

return 0;
// Had an issue with running the probe tests for insertion
class LocalHostTranslator : IAddressTranslator
{
    public System.Net.IPEndPoint Translate(System.Net.IPEndPoint address) =>
        new (System.Net.IPAddress.Loopback, 9042);
}