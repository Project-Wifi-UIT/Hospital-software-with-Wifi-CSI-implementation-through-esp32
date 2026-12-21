using System.Runtime.Versioning;
using System.Text.Json;

namespace Csi.Research;

public sealed record ModelPrediction(long ElapsedUs, string Task, string Model, string State, string? Actual);

public sealed record TaskEvaluation(string Task, string Model, string Split, string DatasetVersion,
    IReadOnlyList<string> Labels, IReadOnlyList<IReadOnlyList<int>> Matrix,
    IReadOnlyList<int> Abstained, int Excluded, IReadOnlyList<ModelPrediction> History)
{
    public int Eligible => History.Count - Excluded;
}

public sealed record ModelEvaluation(DatasetSelection Selection, string Model, string ModelVersion,
    string ModelHash, string Split, int Windows, bool? PostureEnabled, IReadOnlyList<TaskEvaluation> Evaluations);

/// <summary>Explicit Offline evaluation of one reviewed selection. Obtain fresh consent for each call.</summary>
[SupportedOSPlatform("windows")]
public sealed class ModelSession
{
    private readonly PipeBackend owner;
    internal ModelSession(PipeBackend owner) => this.owner = owner;

    public async Task<ModelEvaluation> EvaluateAsync(DatasetSelection selected, string model, string split,
        bool consent, CancellationToken ct)
    {
        var request = JsonSerializer.SerializeToElement(new
        {
            id = selected.Id, version = selected.Version, model, split, consent
        });
        var reply = await owner.SendCoreAsync("modelEvaluate", request, ct).ConfigureAwait(false);
        if (!reply.Ok) throw new BackendException(reply.Code);
        return ModelWire.Parse(reply.Data!.Value, request);
    }
}
