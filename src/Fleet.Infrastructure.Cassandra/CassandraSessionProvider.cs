using Cassandra;
using Microsoft.Extensions.Options;

namespace Fleet.Infrastructure.Cassandra;

public sealed class CassandraSessionProvider(IOptions<CassandraOptions> options) : IDisposable
{
    private readonly SemaphoreSlim _gate = new (1,1);
    private ICluster? _cluster;
    private ISession? _session;

    public async Task<ISession> GetSessionAsync(CancellationToken ct = default)
    {
        if(_session is not null) return _session;

        await _gate.WaitAsync(ct); // one attempt at a time
        try
        {
            if(_session is not null) return _session;

            var o = options.Value;
            var builder = Cluster.Builder().AddContactPoint(o.ContactPort).WithPort(o.Port);
            if(o.UseLocalhostTranslator)
                builder = builder.WithAddressTranslator(new LocalhostAddressTranslator(o.Port));

            var cluster = builder.Build();
            try
            {
                _session = await cluster.ConnectAsync(o.Keyspace);
                _cluster = cluster;
                return _session;
            }
            catch
            {
                cluster.Shutdown();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _cluster?.Dispose();
        _gate?.Dispose();
    }
}