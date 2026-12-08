using Fleet.Application.Abstractions;
using Fleet.Contracts.Ingestion;
using Fleet.Domain;

namespace Fleet.Application.Ingestion;

public sealed class IngestionService(
    ILiveStateStore live,
    IGpsHistoryStore gpsHistory,
    ITelemetryStore telemetry,
    TimeProvider time)
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    public async Task<IngestSamplesResponse> IngestAsync(
        Guid companyId, Guid truckId, IngestSamplesRequest request, CancellationToken ct)
    {
        var earliestAllowed = time.GetUtcNow() - Retention;

        var valid = new List<TruckSample>(request.Samples.Count);
        var rejected = new List<RejectedSampleDto>();
        for (var i = 0; i < request.Samples.Count; i++)
        {
            var sample = SampleMapper.ToDomain(request.Samples[i]);
            var error = SampleValidator.Validate(sample, earliestAllowed);
            if (error is null) valid.Add(sample);
            else rejected.Add(new RejectedSampleDto(i, error));
        }

        valid.Sort((a, b) => a.EventTime.CompareTo(b.EventTime));

        var skipped = 0;
        if (!request.IsBackfill)
        {
            foreach (var sample in valid)
            {
                var status = StatusRules.Determine(sample.EngineOn, sample.SpeedKmh);
                var result = await live.ApplySampleAsync(companyId, truckId, sample, status, ct);
                if (!result.Applied) skipped++;
            }
        }

        if (valid.Count > 0)
        {
            await Task.WhenAll(
                gpsHistory.AppendAsync(companyId, truckId, valid, ct),
                telemetry.WriteAsync(companyId, truckId, valid, ct));
        }

        return new IngestSamplesResponse(valid.Count, skipped, rejected);
    }
}