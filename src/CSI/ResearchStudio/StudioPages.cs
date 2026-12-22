using Csi.Research.Studio.Datasets;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;
namespace Csi.Research.Studio;

internal sealed class StudioPages
{
    private readonly StudioWindow window;
    private readonly string? researchRoot;
    private readonly DiagnosticsPage diagnostics;
    private readonly CameraPage camera;
    private readonly CalibrationPage wizard;
    private readonly DatasetsPage datasets;
    private readonly EvaluationPage evaluation;
    private readonly ReplayPage replay;
    private IResearchBackend? bound;
    private long? packets;

    internal StudioPages(StudioWindow window, StudioFactory factory, string? researchRoot)
    {
        this.window = window;
        this.researchRoot = researchRoot;
        var settings = window.Settings;
        diagnostics = new(settings: settings, requestSettings: window.UpdateSettings,
            requestMode: Switch, export: researchRoot == null ? null : ExportAsync, available: factory.IsAvailable);
        camera = new(settings: settings);
        wizard = new(settings: settings);
        datasets = new(initial: settings);
        evaluation = new(settings: settings);
        replay = new(settings: settings);
        window.RegisterPage(camera, "Camera", "Máy ảnh");
        window.RegisterPage(wizard, "Calibration", "Hiệu chuẩn");
        window.RegisterPage(datasets, "Datasets", "Bộ dữ liệu");
        evaluationVisit = new(evaluation, () => evaluation.Bind(null), () => evaluation.Scoring);
        replayVisit = new(replay, () => replay.Bind(null), () => replay.OwnsLease);
        datasets.OpenAnalysis += OpenAnalysis;
        window.RegisterPage(evaluationVisit, "Evaluation", "Đánh giá");
        window.RegisterPage(replayVisit, "Replay", "Phát lại");
        window.RegisterPage(diagnostics, "Diagnostics", "Chẩn đoán");
        window.SettingsChanged += Update;
        window.SnapshotReceived += Observe;
    }

    private void Update(StudioSettings settings)
    {
        camera.ApplySettings(settings);
        wizard.ApplySettings(settings);
        datasets.ApplySettings(settings);
        evaluation.ApplySettings(settings);
        replay.ApplySettings(settings);
        diagnostics.ApplySettings(settings);
    }

    private void Observe(StudioSnapshot snapshot)
    {
        var session = window.Session;
        var backend = snapshot.State == StudioState.Running && session is { Cancellation.IsCancellationRequested: false }
            ? session.RunningBackend : null;
        bool changed = !ReferenceEquals(bound, backend);
        if (changed) packets = null;
        if (backend != null && !snapshot.Signals.IsDefaultOrEmpty)
            packets = snapshot.Signals[^1].Links.Sum(link => (long)link.Packets);
        if (!changed) return;
        evaluationVisit.Revoke();
        replayVisit.Revoke();
        bound = backend;
        var live = backend is PipeBackend { Mode: ResearchMode.Live } connected ? connected : null;
        var offline = backend is PipeBackend { Mode: ResearchMode.Offline } reader ? reader : null;
        // The LAN companion exposes preview only. Calibration and data operations
        // remain bound exclusively to the full standalone research backend.
        var preview = live?.Preview ?? (backend as LanViewBackend)?.Preview;
        camera.Bind(preview == null ? null : new PreviewSessionCameraAdapter(preview));
        wizard.Bind(live == null ? null : new CalibrationAdapter(live));
        datasets.Bind(offline == null ? null : new DatasetSessionAdapter(offline.Datasets));
        diagnostics.Bind(backend == null ? null :
            DiagnosticsSource.FromBackend(backend, session!.Cancellation) with
            {
                Preview = () => preview?.Status,
                Packets = () => packets
            });
    }

    private readonly AnalysisVisit evaluationVisit, replayVisit;

    private async void OpenAnalysis(DatasetInfo listed, string split, bool playback)
    {
        if (bound is not PipeBackend { Mode: ResearchMode.Offline } pipe ||
            window.Session is not { } session || session.RunningBackend != pipe ||
            datasets.VerifiedSelection != listed || window.CurrentPageId != datasets.Id) return;
        var target = playback ? replayVisit : evaluationVisit;
        try
        {
            await window.NavigateAsync(target.Id, session.Cancellation);
            if (window.Session != session || session.RunningBackend != pipe ||
                window.CurrentPageId != target.Id) return;
            bool evaluating = false;
            await target.VerifyAsync(listed, split, session.Cancellation,
                ct => !evaluating ? pipe.Datasets.DetailsAsync(listed.Selection, 0, 4, ct)
                    : evaluation.RevalidateAsync(pipe.Datasets, listed, split, ct),
                (verified, token) =>
                {
                    if (!playback)
                    {
                        evaluating = true;
                        evaluation.Bind(new OfflineEvaluationSource(pipe, verified, split, token)
                        {
                            PendingCheck = () => target.PendingCheck
                        });
                        return null;
                    }
                    var source = pipe.BindReplay(verified.Selection, split, token);
                    try { replay.Bind(source); return source; }
                    catch { source.Dispose(); throw; }
                });
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) { }
        catch (TimeoutException) { }
    }

    private async void Switch(ResearchMode mode)
    {
        try { await window.SwitchModeAsync(mode); }
        catch (ObjectDisposedException) when (window.IsDisposed || window.Disposing) { }
    }

    private async Task<bool> ExportAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var dialog = new SaveFileDialog
        {
            Filter = "JSON (*.json)|*.json", DefaultExt = "json", FileName = "diagnostics.json",
            // Do not let the dialog probe writability inside a study.
            AddExtension = true, RestoreDirectory = true, OverwritePrompt = false, CheckWriteAccess = false
        };
        if (dialog.ShowDialog(window) != DialogResult.OK) return false;
        ct.ThrowIfCancellationRequested();
        if (!await SaveDiagnosticsAsync(dialog.FileName, researchRoot, data, ct))
            throw new IOException();
        return true;
    }

    internal static async Task<bool> SaveDiagnosticsAsync(string target, string? researchRoot,
        ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (researchRoot == null || !LocalPath(researchRoot) || !LocalPath(target) ||
            !Path.GetExtension(target).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
            Path.GetDirectoryName(target) is not { } parent) return false;
        var pins = new List<SafeFileHandle>();
        var temp = Path.Combine(parent, Path.GetRandomFileName());
        bool owned = false;
        try
        {
            // Hold the directory chain through publication. Compare normalized volume
            // paths so a second drive letter cannot bypass the protected boundary.
            var root = PinDirectory(new(researchRoot), pins);
            var destination = PinDirectory(new(parent), pins);
            if (root == null || destination == null ||
                destination.StartsWith(root, StringComparison.OrdinalIgnoreCase) || Path.Exists(target))
                return false;
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous))
            {
                owned = true;
                await file.WriteAsync(data, ct);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, target, overwrite: false);
            owned = false;
            return true;
        }
        finally
        {
            try { if (owned) File.Delete(temp); }
            finally { foreach (var pin in pins) pin.Dispose(); }
        }
    }

    private static bool LocalPath(string path) =>
        path is [var drive, ':', '\\', ..] && char.IsAsciiLetter(drive) &&
        !path.AsSpan(2).Contains(':') && path == Path.GetFullPath(path) &&
        new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram;

    private static string? PinDirectory(DirectoryInfo directory, List<SafeFileHandle> pins)
    {
        const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000, VolumeGuid = 1;
        var chain = new Stack<DirectoryInfo>();
        for (var part = directory; part != null; part = part.Parent) chain.Push(part);
        SafeFileHandle? handle = null;
        foreach (var part in chain)
        {
            // Deny rename/delete and refuse to follow any junction or symlink.
            handle = CreateFileW(part.FullName, 0, FileShare.ReadWrite, 0, FileMode.Open,
                BackupSemantics | OpenReparsePoint, 0);
            pins.Add(handle);
            if (handle.IsInvalid || (part.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint))
                != FileAttributes.Directory) return null;
        }
        var buffer = new StringBuilder(32768);
        uint length = GetFinalPathNameByHandleW(handle!, buffer, (uint)buffer.Capacity, VolumeGuid);
        if (length == 0 || length >= buffer.Capacity) return null;
        string canonical = buffer.ToString().TrimEnd('\\') + "\\";
        // Reject short names, substituted paths and ambiguous spellings.
        string suffix = directory.FullName[2..].TrimEnd('\\') + "\\";
        return canonical[(canonical.IndexOf('}') + 1)..].Equals(suffix, StringComparison.OrdinalIgnoreCase)
            ? canonical : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, nint security,
        FileMode mode, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path,
        uint capacity, uint flags);
}
