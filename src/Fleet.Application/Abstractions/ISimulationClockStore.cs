using Fleet.Domain;

namespace Fleet.Application.Abstractions;

public interface ISimulationClockStore
{
    Task SetAsync(ClockSnapshot snapshot, CancellationToken ct);
    Task<ClockSnapshot?> GetAsync(CancellationToken ct);
}