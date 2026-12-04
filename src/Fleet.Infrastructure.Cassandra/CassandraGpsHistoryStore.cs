using System.Globalization;
using Cassandra;
using Fleet.Application.Abstractions;
using Fleet.Domain;

namespace Fleet.Infrastructure.Cassandra;

public sealed class CassandraGpsHistoryStore(CassandraSessionProvider provider) : IGpsHistoryStore, IGpsHistoryReader
{
    private const string InsertCql = 
        "INSERT INTO gps_by_truck_day (company_id, truck_id, day, ts, lat, lon, heading) " +
        "VALUES (?, ?, ?, ?, ?, ?, ?)";

    private const string RangeCql = 
        "SELECT ts, lat, lon, heading FROM gps_by_truck_day " + 
        "WHERE company_id = ? AND truck_id = ? AND day = ? AND ts >= ? AND ts < ?";

    private readonly SemaphoreSlim _gate = new (1,1);
    private PreparedStatement? _insert;
    private PreparedStatement? _range;

    private async Task<(ISession Session, PreparedStatement Insert, PreparedStatement Range)> PrepareAsync(CancellationToken ct)
    {
        var session = await provider.GetSessionAsync(ct);
        if(_insert is null || _range is null)
        {
            await _gate.WaitAsync(ct);
            try
            {
                _insert ??= await session.PrepareAsync(InsertCql);
                _range ??= await session.PrepareAsync(RangeCql);
            }
            finally
            {
                _gate.Dispose();
            }
        }
        return (session, _insert!, _range!);
    }

    public async Task AppendAsync(Guid companyId, Guid truckId, IReadOnlyList<TruckSample> samples, CancellationToken ct)
    {
        var (session, insert, _) = await PrepareAsync(ct);
        foreach(var chunk in samples.Chunk(128))
        {
            await Task.WhenAll(chunk.Select(s => session.ExecuteAsync(insert.Bind(
                companyId, truckId, DayOf(s.EventTime), s.EventTime, s.Position.Lat, s.Position.Lon, (short)s.Position.Heading
            ))));
        }
    }

    public async Task<GpsPage> GetPositionsAsync(
        Guid companyId, Guid truckId, DateTimeOffset from, DateTimeOffset to, int pageSize, string? pageToken, CancellationToken ct)
    {
        var (session, _, range) = await PrepareAsync(ct);
        var lastDay = DateOnly.FromDateTime(to.UtcDateTime.AddTicks(-1));
        var (day, state) = pageToken is null
            ? (DateOnly.FromDateTime(from.UtcDateTime), (byte[]?) null)
            : DecodeToken(pageToken);

        var points = new List<GpsPoint>();

        // Query per day partition
        while(day <= lastDay && points.Count < pageSize)
        {
            var statement = range.Bind(companyId, truckId, ToLocalDate(day), from, to);
            statement.SetPageSize(pageSize - points.Count);
            if(state is not null) statement.SetPagingState(state);

            var rows = await session.ExecuteAsync(statement);
            foreach(var row in rows.Take(rows.GetAvailableWithoutFetching()))
                points.Add(new GpsPoint(
                    row.GetValue<DateTimeOffset>("ts"),
                    row.GetValue<double>("lat"),
                    row.GetValue<double>("lon"),
                    row.GetValue<short>("heading")                    
                ));
            
            state = rows.PagingState;
            if(state is null) day = day.AddDays(1);
        }

        var next = state is not null || day <= lastDay ? EncodeToken(day, state) : null;
        return new GpsPage(points, next);
    }

    private static LocalDate DayOf(DateTimeOffset t)
    {
        var utc = t.UtcDateTime;
        return new LocalDate(utc.Year,  utc.Month, utc.Day);
    }

    private static LocalDate ToLocalDate(DateOnly d) => new (d.Year, d.Month, d.Day);

    private static string EncodeToken(DateOnly day, byte[]? state) =>
        $"{day.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.{(state is null ? "" : Convert.ToHexString(state))}";

    private static (DateOnly Day, byte[]? State) DecodeToken(string token)
    {
        var parts = token.Split('.', 2);
        if(parts.Length != 2 ||
            !DateOnly.TryParseExact(parts[0], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            throw new ArgumentException("Invalid page token.", nameof(token));
        }

        return (day, parts[1].Length == 0 ? null : Convert.FromHexString(parts[1]));
    }
}