using Fleet.Domain;

namespace Fleet.Infrastructure.Redis;

internal static class RedisKeys
{
    public static string Truck(Guid company, Guid truck) => $"fleet:{company}:truck:{truck}";
    public static string Geo(Guid company) => $"fleet:{company}:geo";
    public static string LastSeen(Guid company) => $"fleet:{company}:lastseen";
    public static string StatusPrefix(Guid company) => $"fleet:{company}:status:";
    public static string Status(Guid company, TruckStatus status) => StatusPrefix(company) + status;
}