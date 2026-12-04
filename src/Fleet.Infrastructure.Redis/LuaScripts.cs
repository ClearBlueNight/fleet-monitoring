namespace Fleet.Infrastructure.Redis;

internal static class LuaScripts
{
    // Atomic: reject an older or duplicate sample; otherwise update state, GEO index,
    // last-seen index and the per-status sets in one step.
    public const string ApplySample = """
        local truckKey     = KEYS[1]
        local geoKey       = KEYS[2]
        local lastSeenKey  = KEYS[3]
        local statusPrefix = ARGV[1]
        local truckId      = ARGV[2]
        local eventMs      = tonumber(ARGV[3])
        local lat          = ARGV[4]
        local lon          = ARGV[5]
        local heading      = ARGV[6]
        local speed        = ARGV[7]
        local engineOn     = ARGV[8]
        local status       = ARGV[9]
        local receivedMs   = ARGV[10]

        local prev       = redis.call('HMGET', truckKey, 'last_event_time', 'status')
        local prevMs     = tonumber(prev[1]) or 0
        local prevStatus = prev[2] or ''

        if eventMs <= prevMs then
          return {0, prevStatus}
        end

        redis.call('HSET', truckKey,
          'lat', lat, 'lon', lon, 'heading', heading, 'speed_kmh', speed,
          'engine_on', engineOn, 'status', status,
          'last_event_time', ARGV[3], 'last_received_at', receivedMs)
        redis.call('GEOADD', geoKey, lon, lat, truckId)
        redis.call('ZADD', lastSeenKey, eventMs, truckId)

        if prevStatus ~= status then
          if prevStatus ~= '' then
            redis.call('SREM', statusPrefix .. prevStatus, truckId)
          end
          redis.call('SADD', statusPrefix .. status, truckId)
        end

        return {1, prevStatus}
        """;
}