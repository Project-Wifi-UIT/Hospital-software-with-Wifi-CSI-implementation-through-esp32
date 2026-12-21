using System.Runtime.Versioning;
using System.Text.Json;

namespace Csi.Research;

public sealed record DatasetSelection(string Id, string Version);
public sealed record DatasetSplit(string Split, string Permission, int Windows, int Measured,
    int Standing, int Sitting, int Walking)
{
    public int Labelled => Standing + Sitting + Walking;
    public int Unlabelled => Windows - Labelled;
}

public sealed record DatasetInfo(DatasetSelection Selection, string State, int? DaysLeft,
    bool Export, int Total, IReadOnlyList<DatasetSplit> Sessions);

public sealed record DatasetPage(int Total, IReadOnlyList<DatasetInfo> Items);

/// <summary>Explicit Offline operations. Re-list after cancellation or mutation.
/// Confirmation must come from the user for this exact selection.</summary>
[SupportedOSPlatform("windows")]
public sealed class DatasetSession
{
    private readonly PipeBackend owner;
    internal DatasetSession(PipeBackend owner) => this.owner = owner;

    public async Task<DatasetPage> ListAsync(int offset, int limit, CancellationToken ct)
    {
        var request = JsonSerializer.SerializeToElement(new { offset, limit });
        var data = await ReadAsync("datasetList", request, ct).ConfigureAwait(false);
        return DatasetWire.Parse("datasetList", data, request);
    }

    public async Task<DatasetInfo> DetailsAsync(DatasetSelection selected, int offset, int limit, CancellationToken ct)
    {
        var request = JsonSerializer.SerializeToElement(new { id = selected.Id, version = selected.Version, offset, limit });
        var data = await ReadAsync("datasetDetails", request, ct).ConfigureAwait(false);
        return DatasetWire.Parse("datasetDetails", data, request).Items.Single();
    }

    // Validate displayed results against current independent reviews under the
    // same study lock as datasetDetails. No scoring or replay permission implied.
    public async Task<DatasetInfo> RevalidateAsync(DatasetSelection selected, string split,
        ModelEvaluation? activity, ModelEvaluation? motion, CancellationToken ct)
    {
        if (activity == null && motion == null) return await DetailsAsync(selected, 0, 4, ct).ConfigureAwait(false);
        var models = new Dictionary<string, string>();
        foreach (var (key, value) in new[] { ("v1", activity), ("v2", motion) })
        {
            if (value == null) continue;
            if (value.Model != key || value.Split != split || value.Selection != selected)
                throw new BackendException("denied");
            models.Add(key, value.ModelHash);
        }
        var request = JsonSerializer.SerializeToElement(new
        {
            id = selected.Id, version = selected.Version, offset = 0, limit = 4, split, models
        });
        var data = await ReadAsync("datasetDetails", request, ct).ConfigureAwait(false);
        var info = DatasetWire.Parse("datasetDetails", data, request).Items.Single();
        if (info.State != "verified") throw new BackendException("denied");
        return info;
    }

    private async Task<JsonElement> ReadAsync(string command, JsonElement request, CancellationToken ct)
    {
        var reply = await owner.SendCoreAsync(command, request, ct).ConfigureAwait(false);
        if (!reply.Ok) throw new BackendException(reply.Code);
        return reply.Data!.Value;
    }

    public Task<BackendReply> ExportAsync(DatasetSelection selected, bool confirmSummary, CancellationToken ct) =>
        Change("datasetExport", selected, confirmSummary ? "EXPORT_SUMMARY" : null, ct);

    public Task<BackendReply> WithdrawAsync(DatasetSelection selected, bool confirmEntireStudy, CancellationToken ct) =>
        owner.WithdrawAsync(JsonSerializer.SerializeToElement(new
        {
            id = selected.Id, version = selected.Version, confirm = confirmEntireStudy ? "DELETE_STUDY" : null
        }), ct);

    private Task<BackendReply> Change(string name, DatasetSelection selected, string? confirm, CancellationToken ct) =>
        owner.SendCoreAsync(name, JsonSerializer.SerializeToElement(new
            { id = selected.Id, version = selected.Version, confirm }), ct);
}
