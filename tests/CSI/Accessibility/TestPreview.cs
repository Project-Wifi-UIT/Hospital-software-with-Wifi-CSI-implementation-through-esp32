using Csi.Research;
using Csi.Research.Studio;

namespace AccessibilityChecks;

internal static partial class Program
{
    // Only the supplemental host receives this adapter. The real startup host
    // is never asked to start a preview, change mode or open a study.
    private sealed class TestPreview : ICameraPreviewAdapter
    {
        public PreviewStatus Status { get; private set; } = new("off");
        public IReadOnlyList<CameraChoice> Cameras { get; } = [new("test", "Synthetic")];
        public CalibrationStatus Calibration { get; } = new(Guid.NewGuid(), "trial", "standing",
            1000, 1, true, true, 0.125, 0.875, 1, 0, 0, false);

        public Task<BackendReply> StartAsync(string camera, bool consent, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (!consent || camera != "test") throw new InvalidOperationException();
            Status = new("running", "cpu", 1, 1000000, 0, 10, 25);
            return Task.FromResult(new BackendReply(true, "ok", null));
        }

        public bool TryCopyLatest(Span<byte> destination, out PreviewStatus snapshot)
        {
            snapshot = Status;
            destination.Fill(0x70);
            return snapshot.State == "running";
        }

        public Task<BackendReply> StopAsync()
        {
            Status = new("off");
            return Task.FromResult(new BackendReply(true, "ok", null));
        }
    }

    private static void StartTestPreview(Control page)
    {
        var controls = Descendants(page).ToArray();
        controls.OfType<CheckBox>().Single(c => c.Name == "consent").Checked = true;
        controls.OfType<Button>().Single(b => b.Name == "start").PerformClick();
        string quality = page.FindForm() is StudioWindow { Settings.Language: StudioLanguage.Vietnamese }
            ? "Chất lượng cửa sổ: 0,875" : "Window quality: 0.875";
        Check(controls.OfType<Button>().Single(b => b.Name == "emergency").Enabled &&
            controls.Any(c => c.Visible && c.Text == quality), "synthetic calibration", quality);
    }

    private static void StopTestPreview(Control page)
    {
        var stop = Descendants(page).OfType<Button>().Single(b => b.Name == "emergency");
        Check(stop.Enabled, "emergency available", stop.Text);
        stop.PerformClick();
        Check(!stop.Enabled, "emergency stop", stop.Text);
    }
}
