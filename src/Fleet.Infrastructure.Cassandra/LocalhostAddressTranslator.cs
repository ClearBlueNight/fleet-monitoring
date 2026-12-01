using System.Net;
using Cassandra;

namespace Fleet.Infrastructure.Cassandra;
internal sealed class LocalhostAddressTranslator(int port) : IAddressTranslator
{
    public IPEndPoint Translate(IPEndPoint address) => new(IPAddress.Loopback, port);
}