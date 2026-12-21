using Csi.Research;
using Csi.Research.Studio;
using Csi.Research.Studio.Datasets;

internal static class Program
{
    private static int passed;
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
        passed++;
    }

    [STAThread]
    private static int Main()
    {
        try
        {
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Operations();
            StaleReplies();
            foreach (var language in Enum.GetValues<StudioLanguage>())
            foreach (var theme in Enum.GetValues<StudioTheme>())
            foreach (int width in new[] { 196, 348, 1152 })
                Layout(width, new(theme, language));
            Console.WriteLine($"PASS {passed} checks");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL after {passed}: {ex}");
            return 1;
        }
    }

    private static void Pump()
    {
        var context = SynchronizationContext.Current;
        Application.DoEvents();
        SynchronizationContext.SetSynchronizationContext(context);
    }

    private static DatasetInfo Study(int number)
    {
        var key = new DatasetSelection(number.ToString("x4").PadRight(64, 'a'), number.ToString("x64"));
        if (number == 3) return new(key, "denied", null, false, 0, []);
        return new(key, "verified", 12, number != 4, 4, new[] { "train", "validation", "test", "check-v2" }
            .Select(split => new DatasetSplit(split, split == "check-v2" ? "evaluate" : "train",
                100 + number, 80, 15, 20, 25)).ToArray());
    }

    private sealed class Fake(int total = 9) : IDatasetsAdapter
    {
        public readonly List<int> Offsets = [];
        public readonly List<(DatasetSelection Target, bool Delete)> Writes = [];
        public Func<int, Task<DatasetPage>>? List;
        public Func<DatasetInfo, Task<DatasetInfo>> Details = Task.FromResult;
        public Func<Task<BackendReply>> Write = () => Task.FromResult(new BackendReply(true, "ok", null));
        public CancellationToken LastToken;
        public Task<DatasetPage> ListAsync(int offset, int limit, CancellationToken ct)
        {
            Check(offset is >= 0 and <= 255 && limit == 8, "list bounds");
            Offsets.Add(offset);
            LastToken = ct;
            return List?.Invoke(offset) ?? Task.FromResult(new DatasetPage(total,
                Enumerable.Range(1, total).Skip(offset).Take(limit).Select(Study).ToArray()));
        }

        public Task<DatasetInfo> DetailsAsync(DatasetSelection target, int offset, int limit, CancellationToken ct)
        {
            int n = Convert.ToInt32(target.Id[..4], 16);
            Check(target == Study(n).Selection && offset == 0 && limit == 4, "details version and bounds");
            LastToken = ct;
            return Details(Study(n));
        }

        public Task<BackendReply> ExportAsync(DatasetSelection target, bool confirmSummary, CancellationToken ct)
            => Change(target, false, confirmSummary, ct);
        public Task<BackendReply> WithdrawAsync(DatasetSelection target, bool confirmEntireStudy, CancellationToken ct)
            => Change(target, true, confirmEntireStudy, ct);
        private Task<BackendReply> Change(DatasetSelection target, bool delete, bool confirmed, CancellationToken ct)
        {
            Check(confirmed && !ct.IsCancellationRequested, "unconfirmed write");
            Writes.Add((target, delete));
            LastToken = ct;
            return Write();
        }
    }

    // A non-top-level host creates native child handles without showing a window.
    private sealed class Fixture : UserControl
    {
        public readonly DatasetsPage Page;
        public readonly Fake Fake;

        public Fixture(int width = 900, StudioSettings? settings = null, int total = 9)
        {
            int rail = width == 196 ? 224 : 72;
            ClientSize = new Size(width + rail, width < 400 ? 280 : 920);
            Fake = new(total);
            Page = new(Fake, settings) { Bounds = new Rectangle(rail, 160, width, ClientSize.Height - 160) };
            Controls.Add(Page);
            CreateControl();
            Page.ActivateAsync(default).GetAwaiter().GetResult();
            Check(Fake.Offsets.Count == 0 && Fake.Writes.Count == 0, "automatic access");
        }

        public Control Item(string name) => Page.Controls[name]!;
        public ListView Table => (ListView)Item("studies");
        public void Press(string name)
        {
            var button = (Button)Item(name);
            Check(button.CanSelect, $"unreachable {name} in {Page.StatusKey}");
            button.PerformClick();
        }
        public void Toggle(string name) => ((CheckBox)Item(name)).Checked ^= true;
        public void Pick(int index)
        {
            Table.Items[index].Selected = true;
            Pump();
        }
        public void LoadFirst()
        {
            Press("load");
            Pick(0);
            Check(Page.VerifiedSelection?.Selection == Study(1).Selection, "first study");
        }
    }

    private static void Operations()
    {
        using var f = new Fixture(total: 256);
        var p = f.Page;
        var fake = f.Fake;
        var scopes = new List<DatasetSelection?>();
        p.SelectionChanged += (_, _) => scopes.Add(p.VerifiedSelection?.Selection);
        f.LoadFirst();
        Check(fake.Offsets.SequenceEqual(Enumerable.Range(0, 32).Select(i => i * 8)) &&
            p.CatalogCount == 256 && f.Table.Items.Count == 8, "bounded list");
        Check(f.Item("metadata").Text.Contains("80/101") && f.Item("metadata").Text.Contains("Evaluate") &&
            f.Item("distribution").AccessibleDescription!.Contains("Unlabelled 41"), "quality and labels");
        f.Press("openExport");
        f.Toggle("exportConfirm");
        p.ApplySettings(new(StudioTheme.Light, StudioLanguage.Vietnamese));
        Check(p.VerifiedSelection != null && !f.Item("scope").Visible && !f.Item("exportNow").Enabled &&
            f.Item("distribution").AccessibleDescription!.Contains("Chưa gán nhãn") &&
            p.BackColor.GetBrightness() > 0.7, "theme and language transition");
        f.Press("clear");
        Check(p.VerifiedSelection == null && f.Table.SelectedItems.Count == 0, "clear selection");
        p.ApplySettings(new());
        f.Pick(0);
        f.Press("compare");
        f.Press("next");
        Check(scopes.Last() == null, "page change revokes access");
        f.Pick(0);
        Check(f.Item("comparison").Text.Contains("320/404") &&
            f.Item("comparison").Text.Contains("320/436"), "cross-page comparison");
        f.Press("previous");
        f.Pick(2);
        Check(!f.Item("openExport").Enabled && p.VerifiedSelection == null &&
            f.Item("distribution").AccessibleDescription == "", "denied study leaked counts");
        f.Pick(3);
        Check(!f.Item("openExport").Enabled, "grant required");
        ((ComboBox)f.Item("filter")).SelectedIndex = 3;
        Check(f.Table.Items.Count == 1 && f.Table.Items[0].Text == Study(3).Selection.Id, "state filter");
        f.Toggle("exportable");
        Check(f.Table.Items.Count == 0, "combined filters");
        ((ComboBox)f.Item("filter")).SelectedIndex = 0;
        f.Item("query").Text = Study(2).Selection.Version;
        f.Press("search");
        Check(f.Table.Items.Count == 1 && f.Table.Items[0].Text == Study(2).Selection.Id, "version search");
        f.Pick(0);
        f.Press("openExport");
        Check(!f.Item("exportNow").Enabled && f.Item("scope").Text.Contains("summary-v1.json"), "summary scope");
        f.Toggle("exportConfirm");
        f.Press("openWithdraw");
        Check(!f.Item("withdrawNow").Enabled && !((CheckBox)f.Item("exportConfirm")).Checked &&
            f.Item("scope").Text.Contains(Study(2).Selection.Id) &&
            f.Item("scope").Text.Contains(Study(2).Selection.Version), "separate scoped decision");
        f.Toggle("withdrawConfirm");
        f.Press("openExport");
        Check(!f.Item("exportNow").Enabled && fake.Writes.Count == 0, "confirmation carried over");
        f.Toggle("exportConfirm");
        f.Press("exportNow");
        Check(fake.Writes.Single() == (Study(2).Selection, false) && p.StatusKey == "exported" &&
            p.CatalogCount == 0 && scopes.Last() == null && f.Item("comparison").Text == "" &&
            fake.Offsets.Count == 32, "export must revoke and await refresh");
        f.Item("query").Text = "";
        f.Press("load");
        f.Press("search");
        f.Pick(0);
        f.Press("openWithdraw");
        f.Toggle("withdrawConfirm");
        f.Pick(1);
        Check(!f.Item("withdrawNow").Visible && f.Item("scope").Text == "", "selection change");
        f.Press("openWithdraw");
        Check(!f.Item("withdrawNow").Enabled, "fresh confirmation");
        f.Toggle("withdrawConfirm");
        fake.Write = () => throw new IOException("private");
        f.Press("withdrawNow");
        Check(fake.Writes.Count == 2 && fake.Writes.Last() == (Study(2).Selection, true) &&
            p.StatusKey == "uncertain" && !f.Item("status").Text.Contains("private") &&
            p.CatalogCount == 0 && fake.Offsets.Count == 64, "uncertain deletion");
        f.LoadFirst();
        p.InvalidateSelection();
        Check(scopes.Last() == null && f.Item("metadata").Text == "" && f.Table.Items.Count == 0,
            "host revocation");
        p.Bind(null);
        Check(!f.Item("load").Enabled, "offline adapter required");
    }

    private static void StaleReplies()
    {
        using var f = new Fixture();
        var p = f.Page;
        var fake = f.Fake;
        var list = new TaskCompletionSource<DatasetPage>();
        fake.List = _ => list.Task;
        f.Press("load");
        var ct = fake.LastToken;
        f.Press("cancel");
        fake.List = null;
        f.LoadFirst();
        list.SetResult(new(0, []));
        Pump();
        Check(ct.IsCancellationRequested && p.CatalogCount == 9, "late list");
        var details = new TaskCompletionSource<DatasetInfo>();
        fake.Details = _ => details.Task;
        f.Pick(1);
        ct = fake.LastToken;
        fake.Details = Task.FromResult;
        f.Pick(3);
        details.SetResult(Study(2));
        Pump();
        Check(ct.IsCancellationRequested && p.VerifiedSelection?.Selection == Study(4).Selection, "late details");
        fake.Details = _ => Task.FromResult(Study(2));
        f.Pick(0);
        Check(p.StatusKey == "invalid" && p.CatalogCount == 0, "wrong version");
        fake.Details = _ => throw new BackendException("denied");
        f.Press("load");
        f.Pick(0);
        Check(p.StatusKey == "revoked" && p.CatalogCount == 0, "denial");
        fake.List = offset => Task.FromResult(new DatasetPage(9, offset == 0
            ? Enumerable.Range(1, 8).Select(Study).ToArray() : [Study(8)]));
        f.Press("load");
        Check(p.StatusKey == "invalid" && p.CatalogCount == 0, "drifting pages");
        fake.List = null;
        fake.Details = Task.FromResult;
        f.LoadFirst();
        var pending = new TaskCompletionSource<BackendReply>();
        fake.Write = () => pending.Task;
        f.Press("openWithdraw");
        f.Toggle("withdrawConfirm");
        f.Press("withdrawNow");
        ct = fake.LastToken;
        Check(p.VerifiedSelection == null && f.Item("metadata").Text == "" && !f.Item("load").Enabled, "drain");
        p.DeactivateAsync().GetAwaiter().GetResult();
        using var activation = new CancellationTokenSource();
        p.ActivateAsync(activation.Token).GetAwaiter().GetResult();
        pending.SetResult(new(true, "ok", null));
        Pump();
        Check(ct.IsCancellationRequested && p.StatusKey == "uncertain" && fake.Writes.Count == 1, "late write");
        f.LoadFirst();
        fake.Write = () => Task.FromResult(new BackendReply(false, "timeout", null));
        f.Press("openExport");
        f.Toggle("exportConfirm");
        f.Press("exportNow");
        Check(p.StatusKey == "uncertain" && p.CatalogCount == 0 && fake.Writes.Count == 2,
            "negative reply requires a new decision");
        f.LoadFirst();
        f.Press("openExport");
        Check(!f.Item("exportNow").Enabled, "fresh consent after timeout");
        activation.Cancel();
        Pump();
        Check(p.CatalogCount == 0 && p.VerifiedSelection == null && !f.Item("load").Enabled, "activation revoked");
        p.ActivateAsync(default).GetAwaiter().GetResult();
        f.LoadFirst();
        var lateExport = new TaskCompletionSource<BackendReply>();
        fake.Write = () => lateExport.Task;
        f.Press("openExport");
        f.Toggle("exportConfirm");
        f.Press("exportNow");
        ct = fake.LastToken;
        f.Press("cancel");
        lateExport.SetResult(new(true, "ok", null));
        Pump();
        Check(ct.IsCancellationRequested && p.StatusKey == "uncertain" && fake.Writes.Count == 3 &&
            p.CatalogCount == 0, "interrupted export");
        f.LoadFirst();
        f.Press("openWithdraw");
        f.Toggle("withdrawConfirm");
        fake.Write = () => Task.FromResult(new BackendReply(true, "ok", null));
        f.Press("withdrawNow");
        Check(p.StatusKey == "withdrawn" && fake.Writes.Count == 4 && p.CatalogCount == 0,
            "withdrawal settles once");
        f.LoadFirst();
        var final = new TaskCompletionSource<DatasetInfo>();
        fake.Details = _ => final.Task;
        f.Pick(1);
        ct = fake.LastToken;
        p.Dispose();
        final.SetResult(Study(2));
        Pump();
        Check(ct.IsCancellationRequested && p.VerifiedSelection == null, "disposal");

    }

    private static void Layout(int width, StudioSettings settings)
    {
        using var f = new Fixture(width, settings, total: 24);
        var page = f.Page;
        var pending = new TaskCompletionSource<DatasetPage>();
        f.Fake.List = _ => pending.Task;
        f.Press("load");
        Check(page.SelectNextControl(null, true, true, false, false) && page.ActiveControl == f.Item("cancel"),
            "cancel via keyboard");
        CheckVisible(f.Item("cancel"), "pointer");
        f.Press("cancel");
        pending.SetResult(new(0, []));
        Pump();
        f.Fake.List = null;
        f.LoadFirst();
        f.Press("compare");
        f.Press("next");
        f.Pick(1);
        var chart = f.Item("distribution");
        using var image = new Bitmap(chart.Width, chart.Height);
        chart.DrawToBitmap(image, chart.ClientRectangle);
        Check(Enumerable.Range(0, chart.Height).Any(y => image.GetPixel(10, y) != image.GetPixel(chart.Width - 10, y)),
            "distribution renders distinct colors");
        foreach (var kind in new[] { "Export", "Withdraw" })
        {
            f.Press("open" + kind);
            f.Toggle(kind.ToLowerInvariant() + "Confirm");
            Pump();
            Check(page.ClientSize.Width == width - SystemInformation.VerticalScrollBarWidth &&
                page.ClientSize.Height == (width < 400 ? 120 : 760), "achieved client");
            Check(page.Width == width && !page.HorizontalScroll.Visible, $"unexpected horizontal scroll {page.ClientSize}");
            var targets = page.Controls.Cast<Control>().Where(c => c.Visible && c.Enabled && c.TabStop)
                .OrderBy(c => c.TabIndex).ToList();
            page.AutoScrollPosition = Point.Empty;
            Control? previous = null;
            foreach (var target in targets)
            {
                Check(page.SelectNextControl(previous, true, true, false, false) && page.ActiveControl == target,
                    $"tab {previous?.Name} -> {target.Name} got {page.ActiveControl?.Name}");
                if (target is Button)
                    Check(TextRenderer.MeasureText(target.Text, target.Font).Width + 8 <= target.Width,
                        $"button text {target.Text} overflows {target.Width}");
                previous = target;
                CheckVisible(target, "keyboard");
            }
            foreach (var target in targets.AsEnumerable().Reverse())
            {
                page.ScrollControlIntoView(target);
                CheckVisible(target, "pointer");
            }
            Check(f.Fake.Writes.Count == 0, "no automatic export or deletion");
        }
        if (width == 348)
        {
            page.Bounds = new Rectangle(224, 160, 196, 120);
            Pump();
            Check(!page.HorizontalScroll.Visible && page.DisplayRectangle.Height >= page.AutoScrollMinSize.Height,
                "scroll range after rail change");
            foreach (Control target in page.Controls)
            {
                if (!target.Visible || !target.Enabled || !target.TabStop) continue;
                page.ScrollControlIntoView(target);
                CheckVisible(target, "rail resize");
            }
            page.Bounds = new Rectangle(72, 160, 348, 120);
            Pump();
        }
        Console.WriteLine($"{settings.Language} {settings.Theme} host={f.ClientSize} page={page.Size} client={page.ClientSize}");
    }

    private static void CheckVisible(Control target, string mode)
    {
        var bounds = target.Bounds;
        Control child = target;
        for (Control? parent = target.Parent; parent != null; parent = parent.Parent)
        {
            var visible = Rectangle.Intersect(parent.ClientRectangle, bounds);
            Check(visible.Width == bounds.Width && visible.Height == Math.Min(parent.ClientSize.Height, bounds.Height)
                || target is LabelDistributionChart && visible.Width == bounds.Width && visible.Height >= 50,
                $"{mode} {target.Name} {bounds} clipped by {parent.Name} {parent.ClientRectangle} to {visible}");
            var center = new Point(visible.X + visible.Width / 2, visible.Y + visible.Height / 2);
            Check(parent.GetChildAtPoint(center, GetChildAtPointSkip.Invisible) == child,
                $"hit test {target.Name} in {parent.Name}");
            child = parent;
            bounds = visible;
            bounds.Offset(parent.Location);
        }
    }
}
