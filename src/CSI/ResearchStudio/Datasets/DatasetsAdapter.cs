using System.Runtime.Versioning;

namespace Csi.Research.Studio.Datasets;

/// <summary>
/// Injectable boundary the datasets page programs against. Mirrors the Offline
/// dataset command surface of <see cref="DatasetSession"/>: reads throw
/// <see cref="BackendException"/> on a negative reply, writes return the raw
/// <see cref="BackendReply"/> and never throw for a rejected command. Tests inject
/// fake in-memory implementations; no other data access exists behind this seam.
/// </summary>
[SupportedOSPlatform("windows")]
public interface IDatasetsAdapter
{
    Task<DatasetPage> ListAsync(int offset, int limit, CancellationToken ct);
    Task<DatasetInfo> DetailsAsync(DatasetSelection selected, int offset, int limit, CancellationToken ct);
    Task<BackendReply> ExportAsync(DatasetSelection selected, bool confirmSummary, CancellationToken ct);
    Task<BackendReply> WithdrawAsync(DatasetSelection selected, bool confirmEntireStudy, CancellationToken ct);
}

/// <summary>
/// Production adapter over the session owned by the host's Offline backend.
/// Stateless: every call forwards the exact selection and confirmation the page
/// obtained from the user; the adapter never retries or caches.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DatasetSessionAdapter(DatasetSession session) : IDatasetsAdapter
{
    private readonly DatasetSession session =
        session ?? throw new ArgumentNullException(nameof(session));

    public Task<DatasetPage> ListAsync(int offset, int limit, CancellationToken ct) =>
        session.ListAsync(offset, limit, ct);

    public Task<DatasetInfo> DetailsAsync(DatasetSelection selected, int offset, int limit, CancellationToken ct) =>
        session.DetailsAsync(selected, offset, limit, ct);

    public Task<BackendReply> ExportAsync(DatasetSelection selected, bool confirmSummary, CancellationToken ct) =>
        session.ExportAsync(selected, confirmSummary, ct);

    public Task<BackendReply> WithdrawAsync(DatasetSelection selected, bool confirmEntireStudy, CancellationToken ct) =>
        session.WithdrawAsync(selected, confirmEntireStudy, ct);
}
