using Fleet.Domain;

namespace Fleet.Application.Abstractions;

public sealed record ApplyResult(bool Applied, TruckStatus? PreviousStatus);
public interface ILiveStateStore
{
    Task<ApplyResult> ApplySampleAsync(Guid companyId, Guid truckId, TruckSample sample, TruckStatus status, CancellationToken ct);
}

public interface IGpsHistoryStore
{
    Task AppendAsync(Guid companyId, Guid truckId, IReadOnlyList<TruckSample> samples, CancellationToken ct);
}

public interface ITelemetryStore
{
    Task WriteAsync(Guid companyId, Guid truckId, IReadOnlyList<TruckSample> samples, CancellationToken ct);
}

public interface ILiveStateReader
{
    Task<TruckLiveState?> GetTruckAsync(Guid companyId, Guid truckId, CancellationToken ct);
    Task<IReadOnlyDictionary<TruckStatus, long>> GetStatusCountsAsync(Guid companyId, CancellationToken ct);
}
