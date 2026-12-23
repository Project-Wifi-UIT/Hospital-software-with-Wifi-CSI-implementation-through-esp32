namespace Csi.Research.Studio;

public sealed partial class MapPage : UserControl, IStudioPage, IStudioThemed
{
    public const string PageId = "map";
    public string Id => PageId;
    public Control View => this;

    private readonly StudioWindow host;
    private StudioSettings settings;
    private bool active, binding;
    private string latest = "";
    private readonly PlanCanvas canvas = new() { Name = "canvas" };
    private readonly List<PlanLevel> levels = [];
    private PlanLevel Level => canvas.Level;
    private int levelNumber = 1, itemNumber;

    public MapPage(StudioWindow host, StudioSettings settings)
    {
        this.host = host;
        this.settings = settings;
        levels.Add(Level);
        AutoScaleMode = AutoScaleMode.None;
        BuildEditor();
        canvas.Edited += Bind;
        Resize += (_, _) => Arrange();
        FontChanged += (_, _) => Arrange();
        host.SettingsChanged += SettingsChanged;
        host.SnapshotReceived += Snapshot;
    }

    public Task ActivateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        active = true;
        RefreshSettings();
        return Task.CompletedTask;
    }

    public Task DeactivateAsync()
    {
        active = false;
        canvas.EndGesture();
        return Task.CompletedTask;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            active = false;
            host.SnapshotReceived -= Snapshot;
            host.SettingsChanged -= SettingsChanged;
        }
        base.Dispose(disposing);
    }

    private void SettingsChanged(StudioSettings next)
    {
        settings = next;
        if (active) RefreshSettings();
    }

    private void RefreshSettings()
    {
        ApplyPalette(StudioPalette.For(settings.Theme));
        foreach (var translate in translations) translate();
        Bind();
        ShowLatest();
        Arrange();
    }

    // SnapshotReceived runs on the host UI context. Replace, never merge, even for a
    // new session, missing links or shutdown. Local plans are independent of the feed.
    private void Snapshot(StudioSnapshot snapshot)
    {
        string value = "";
        if (snapshot.State == StudioState.Running && !snapshot.Signals.IsDefaultOrEmpty)
        {
            var signal = snapshot.Signals[^1];
            if (signal.Session != Guid.Empty && !signal.Links.IsDefaultOrEmpty && signal.Links.Length <= 2)
                value = string.Join(Environment.NewLine, signal.Links
                    .Where(link => link != null && Valid(link.From) && Valid(link.To))
                    .Select(link => $"{link.From} → {link.To}"));
        }
        if (latest == value) return;
        latest = value;
        if (active && Visible) ShowLatest();

        static bool Valid(string endpoint) => !string.IsNullOrWhiteSpace(endpoint) &&
            endpoint.Length <= 64 && !endpoint.Any(char.IsControl);
    }

    private void ShowLatest()
    {
        observed.Text = latest.Length == 0 ? L("No links", "Không có liên kết") : latest;
        observed.AccessibleName = observed.Text;
    }

    private string L(string en, string vi) => settings.Language == StudioLanguage.English ? en : vi;

    private string Describe(PlanItem item)
    {
        string type = item.Kind switch
        {
            PlanKind.Device => L("Device", "Thiết bị"),
            PlanKind.Camera => "Camera",
            _ => L("Obstacle", "Vật cản")
        };
        return $"#{item.Id} {type} {item.Label}".TrimEnd();
    }

    private string DescribeLevel(PlanLevel level) =>
        (level.Mezzanine ? L("Mezzanine", "Tầng lửng") : L("Level", "Tầng")) + $" {level.Id}";

    private void SwitchLevel(PlanLevel level)
    {
        canvas.Level = level;
        Bind();
    }

    private void NewLevel(bool mezzanine)
    {
        var next = new PlanLevel(++levelNumber, mezzanine);
        levels.Add(next);
        SwitchLevel(next);
    }

    private void Place(PlanKind kind)
    {
        Level.Add(++itemNumber, kind, canvas.Snap);
        Bind();
        canvas.Reveal();
    }

    private IEnumerable<PlanItem> Targets => Level.Items.Where(i =>
        i.Kind == PlanKind.Device && i != Level.Selected);

    private void ToggleDirection()
    {
        if (Level.Selected is not { Kind: PlanKind.Device } from || destination.SelectedIndex < 0) return;
        var pair = (from, Targets.ElementAt(destination.SelectedIndex));
        if (!Level.Links.Add(pair)) Level.Links.Remove(pair);
        Bind();
    }

    private void Bind()
    {
        if (binding) return;
        binding = true;
        try
        {
            var item = Level.Selected;
            var target = destination.SelectedIndex;
            Fill(floors, levels.Select(DescribeLevel), levels.IndexOf(Level));
            removeLevel.Enabled = levels.Count > 1 && Level.Items.Count == 0;
            Number(width, Level.Width, Math.Max(100, Level.Items.Select(i => i.X + i.Width).DefaultIfEmpty().Max()), 10000);
            Number(depth, Level.Depth, Math.Max(100, Level.Items.Select(i => i.Y + i.Depth).DefaultIfEmpty().Max()), 10000);
            Number(elevation, Level.Elevation, -10000, 10000);
            Fill(items, Level.Items.Select(Describe), item == null ? -1 : Level.Items.IndexOf(item));
            items.Enabled = name.Enabled = remove.Enabled = x.Enabled = y.Enabled = item != null;
            name.Text = item?.Label ?? "";
            Number(x, item?.X ?? 0, 0, Level.Width - (item?.Width ?? 0));
            Number(y, item?.Y ?? 0, 0, Level.Depth - (item?.Depth ?? 0));
            bool obstacle = item?.Kind == PlanKind.Obstacle;
            obstacleWidth.Enabled = obstacleDepth.Enabled = obstacle;
            Number(obstacleWidth, obstacle ? item!.Width : 1, 1, obstacle ? Level.Width - item!.X : 1);
            Number(obstacleDepth, obstacle ? item!.Depth : 1, 1, obstacle ? Level.Depth - item!.Y : 1);
            string[] choices = item?.Kind == PlanKind.Device
                ? Targets.Select(to => $"#{item.Id} → #{to.Id}  {to.Label}").ToArray() : [];
            destination.Enabled = direction.Enabled = choices.Length > 0;
            Fill(destination, choices, choices.Length == 0 ? -1 : Math.Clamp(target, 0, choices.Length - 1));
            UpdateDirection();
            title.AccessibleName = title.Text = $"{L("Local plan", "Sơ đồ cục bộ")} · {DescribeLevel(Level)} · {Level.Width} × {Level.Depth} cm";
            canvas.AccessibleName = title.Text +
                (item == null ? "" : $" · {Describe(item)} · X {item.X}, Y {item.Y} cm");
            canvas.Invalidate();
        }
        finally { binding = false; }
    }

    private void UpdateDirection()
    {
        bool exists = destination.SelectedIndex >= 0 && Level.Selected is { } from &&
            Level.Links.Contains((from, Targets.ElementAt(destination.SelectedIndex)));
        direction.AccessibleName = direction.Text = exists ? L("Unlink", "Bỏ liên kết") : L("Link", "Liên kết");
    }

    private static void Fill(ComboBox box, IEnumerable<string> values, int index)
    {
        string[] entries = values.ToArray();
        if (!box.Items.Cast<string>().SequenceEqual(entries))
        {
            box.BeginUpdate();
            box.Items.Clear();
            box.Items.AddRange(entries);
            box.EndUpdate();
        }
        box.SelectedIndex = index;
    }

    private static void Number(NumericUpDown field, int value, int min, int max)
    {
        field.Minimum = min;
        field.Maximum = max;
        field.Value = value;
    }
}
