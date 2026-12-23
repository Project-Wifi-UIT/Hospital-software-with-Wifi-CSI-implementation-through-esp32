using System.Runtime.InteropServices;
using Csi.Research;
using Csi.Research.Studio;

internal static class Program
{
    private static int passed;
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        passed++;
    }

    [STAThread]
    private static int Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            foreach (var language in Enum.GetValues<StudioLanguage>())
            foreach (var theme in Enum.GetValues<StudioTheme>())
            foreach (int width in new[] { 348, 196 })
                Geometry(new(theme, language), width);
            Results();
            Lifecycle();
            Console.WriteLine($"PASS {passed} checks");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"FAIL after {passed} checks. {error}");
            return 1;
        }
    }

    private static T Find<T>(Control page, string name) where T : Control =>
        (T)page.Controls.Find(name, true).Single();

    // Dispatch exclusively to this test's unshown local handles. No global input or Form.Show.
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint handle, int message, nint key, nint flags);

    private static void Space(Control target)
    {
        SendMessage(target.Handle, 0x100, (int)Keys.Space, 1);
        SendMessage(target.Handle, 0x101, (int)Keys.Space, unchecked((int)0xc0000001));
    }

    private static void Geometry(StudioSettings settings, int width)
    {
        using var source = new Fake();
        using var host = new UserControl { Size = new(420, 280), AutoScaleMode = AutoScaleMode.None };
        using var page = new EvaluationPage(source, settings) { Bounds = new(420 - width, 96, width, 120) };
        host.Controls.Add(page);
        host.CreateControl();
        page.ActivateAsync(default).GetAwaiter().GetResult();
        Check(page.Size == new Size(width, 120) && host.ClientSize == new Size(420, 280), "host size");
        Check(page.View == page && page.Id == "evaluation" && source.Calls == 0, "startup");
        var consent = Find<CheckBox>(page, "consent");
        var first = Find<Button>(page, "v1");
        var second = Find<Button>(page, "v2");
        var clear = Find<Button>(page, "clear");
        var section = Find<ComboBox>(page, "section");
        var report = Find<TextBox>(page, "report");
        Check(!first.Enabled && !second.Enabled, "consent required");
        page.ActiveControl = consent;
        Space(consent);
        Check(consent.Checked && source.Calls == 0, "space checks consent");
        Tab(consent, first);
        Space(first);
        Check(source.Calls == 1 && !consent.Checked && section.Enabled, "space runs once");
        Space(consent);
        page.ActiveControl = consent;
        page.AutoScrollPosition = Point.Empty;
        Control[] targets = [consent, first, second, clear, section, report];
        for (int i = 1; i < targets.Length; i++) Tab(targets[i - 1], targets[i]);
        foreach (var target in targets)
        {
            page.AutoScrollPosition = Point.Empty;
            page.ScrollControlIntoView(target);
            Reachable(target);
            Check(!string.IsNullOrWhiteSpace(target.AccessibleName), "accessible name " + target.Name);
            if (target is Button or CheckBox)
                Check(target.GetPreferredSize(new(target.Width, 0)).Height <= target.Height,
                    "text clipped " + target.Name);
        }
        Check(!page.HorizontalScroll.Visible, "horizontal scroll");
        foreach (string item in section.Items)
            Check(TextRenderer.MeasureText(item, section.Font).Width <=
                section.ClientSize.Width - SystemInformation.VerticalScrollBarWidth, "section clipped " + item);
        int initial = section.SelectedIndex;
        SendMessage(section.Handle, 0x100, (int)Keys.Down, 1);
        Check(section.SelectedIndex == initial + 1, "keyboard history selection");
        var delayed = new TaskCompletionSource<ModelEvaluation>();
        source.Reply = _ => delayed.Task;
        page.ActiveControl = second;
        Space(second);
        Check(clear.Enabled && !consent.Enabled, "cancel available");
        page.ActiveControl = clear;
        Reachable(clear);
        Space(clear);
        Check(source.Sent.IsCancellationRequested && section.Items.Count == 1, "keyboard cancel");
        delayed.SetCanceled();
        Application.DoEvents();
        Console.WriteLine($"{settings.Language} {settings.Theme} {page.DeviceDpi}dpi {width}x120 → " +
            $"{page.ClientSize.Width}x{page.ClientSize.Height}, report {report.ClientSize.Width}x{report.ClientSize.Height}");
        page.DeactivateAsync().GetAwaiter().GetResult();
        Check(!report.Text.Contains("v1") && !consent.Enabled, "deactivated");

        void Tab(Control from, Control to)
        {
            var key = Message.Create(from.Handle, 0x100, (int)Keys.Tab, 1);
            Check(from.PreProcessMessage(ref key) && page.ActiveControl == to,
                $"Tab {from.Name} expected {to.Name} got {page.ActiveControl?.Name}");
            Reachable(to);
        }

        void Reachable(Control target)
        {
            var rect = target.RectangleToScreen(new Rectangle(Point.Empty, target.Size));
            for (Control? parent = target.Parent; parent != null; parent = parent.Parent)
            {
                var viewport = parent.RectangleToScreen(parent.ClientRectangle);
                Check(viewport.Contains(rect),
                    $"{target.Name} {rect} clipped by {parent.GetType().Name} {viewport} scroll {page.AutoScrollPosition}");
                var center = parent.PointToClient(new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2));
                var hit = parent.GetChildAtPoint(center);
                Check(hit == target || hit?.Contains(target) == true, "pointer " + target.Name);
            }
        }
    }

    private static void Run(EvaluationPage page, string name)
    {
        var consent = Find<CheckBox>(page, "consent");
        Check(consent.Enabled && !consent.Checked, "fresh consent");
        consent.Checked = true;
        Find<Button>(page, name).PerformClick();
        Check(!consent.Checked, "consumed");
    }

    private static void Results()
    {
        using var source = new Fake();
        using var page = new EvaluationPage(source);
        page.CreateControl();
        page.ActivateAsync(default).GetAwaiter().GetResult();
        var section = Find<ComboBox>(page, "section");
        var report = Find<TextBox>(page, "report");
        void Contains(params string[] values)
        {
            foreach (string value in values) Check(report.Text.Contains(value), $"missing {value}");
        }
        Run(page, "v1");
        Contains("Accuracy · 33.3%", "Unavailable (0/0)", "Recall · 0.0% (0/6)", "F1 · 0.0% (0/6)");
        Check(!report.Text.Contains("False motion"), "task isolation");
        Find<Button>(page, "v1").PerformClick();
        Check(source.Calls == 1, "no repeat");
        Run(page, "v2");
        Contains("Eligible 18 / 20", "Excluded 2", "Accuracy · 77.8% (14/18)", "Balanced accuracy · 75.0%",
            "Abstention rate · 11.1% (2/18)", "False motion rate · 8.3% (1/12)", "Precision · 90.9% (10/11)",
            "Recall · 83.3% (10/12)", "F1 · 87.0% (20/23)", "1 → 1=10   2=1   A=1");
        section.SelectedIndex = 4;
        Contains("Gap 4 s", "22 s · Excluded → Unavailable", "23 s · Excluded → Uncertain");
        section.SelectedIndex = 5;
        Contains("Posture", "Eligible 12 / 20", "Excluded 8", "(10/12)");
        section.SelectedIndex = 0;
        Contains("cannot be ranked", "knn-34-v1", "s3-spread-2.0", new string('d', 64), new string('b', 64));
        page.ApplySettings(new(StudioTheme.Light, StudioLanguage.Vietnamese));
        Contains("Không xếp hạng");
        section.SelectedIndex = 3;
        Contains("77,8", "Độ bao phủ");
        Check(source.Calls == 2, "no refresh calls");
        page.ApplySettings(new());
        using var check = new Fake("check-v2", 4096) { Enabled = false };
        page.Bind(check);
        Check(section.Items.Count == 1 && !report.Text.Contains("knn"), "split isolation");
        Find<CheckBox>(page, "consent").Checked = true;
        Check(!Find<Button>(page, "v1").Enabled, "v1 blocked");
        Find<Button>(page, "v2").PerformClick();
        Check(section.Items.Count == 3, "disabled posture omitted");
        section.SelectedIndex = 2;
        Contains("4099 s · Excluded");
        section.SelectedIndex = 0;
        Contains("Posture unavailable", "Fresh check");

        // Synthetic arithmetic boundary beyond the wire's minimum reviewed class counts.
        source.Reply = result =>
        {
            var row = result.Evaluations.Single();
            return Task.FromResult(result with
            {
                Evaluations = [row with
                {
                    Matrix = [[0, 0, 0], [0, 0, 0], [0, 0, 0]], Abstained = [0, 0, 0],
                    Excluded = result.Windows,
                    History = row.History.Select(p => p with { Actual = null, State = "uncertain" }).ToArray()
                }]
            });
        };
        page.Bind(source);
        Run(page, "v1");
        Contains("Accuracy · Unavailable (0/0)", "Balanced accuracy · Unavailable",
            "Recall · Unavailable (0/0)", "F1 · Unavailable (0/0)", "Abstention rate · Unavailable (0/0)");
    }

    private static void Lifecycle()
    {
        using var source = new Fake();
        using var page = new EvaluationPage();
        page.CreateControl();
        page.ActivateAsync(default).GetAwaiter().GetResult();
        var consent = Find<CheckBox>(page, "consent");
        var section = Find<ComboBox>(page, "section");
        var report = Find<TextBox>(page, "report");
        Check(!consent.Enabled, "unbound");
        var scope = source.Access;
        foreach (var invalid in new[] { scope with { Mode = ResearchMode.Live }, scope with { Revoked = default },
            scope with { Split = "train" }, scope with { Details = scope.Details with { State = "expired" } },
            scope with { Split = "check-v2" }, scope with { Session = Guid.Empty } })
        {
            source.Access = invalid;
            page.Bind(source);
            Check(!consent.Enabled && source.Calls == 0, "invalid scope");
        }
        source.Access = scope;
        page.Bind(source);
        foreach (string action in new[] { "clear", "bind", "deactivate", "revoke", "dispose" })
        {
            using var old = new Fake("validation");
            var pending = new TaskCompletionSource<ModelEvaluation>();
            ModelEvaluation? late = null;
            old.Reply = result => { late = result; return pending.Task; };
            page.Bind(old);
            Run(page, "v2");
            Check(old.Calls == 1 && !consent.Enabled, "pending");
            switch (action)
            {
                case "clear": Find<Button>(page, "clear").PerformClick(); break;
                case "bind": page.Bind(source); break;
                case "deactivate": page.DeactivateAsync().GetAwaiter().GetResult(); break;
                case "revoke": old.Lifetime.Cancel(); break;
                case "dispose": page.Dispose(); break;
            }
            Check(old.Sent.IsCancellationRequested, action + " cancellation");
            if (!page.IsDisposed)
            {
                Check(section.Items.Count == 1, "clear " + action);
                page.Bind(source);
                if (action == "deactivate") page.ActivateAsync(default).GetAwaiter().GetResult();
                Run(page, "v1");
            }
            pending.SetResult(late!);
            Application.DoEvents();
            if (page.IsDisposed) break;
            Check(report.Text.Contains("Activity") && !report.Text.Contains("Motion"), action + " stale");
        }

        using var other = new EvaluationPage(source);
        other.CreateControl();
        other.ActivateAsync(default).GetAwaiter().GetResult();
        source.Reply = result => Task.FromResult(result with { Split = "validation" });
        Run(other, "v1");
        Check(!Find<CheckBox>(other, "consent").Enabled, "mismatched response");
        other.Bind(source);
        source.Reply = _ => throw new BackendException("withdrawn");
        Run(other, "v1");
        Check(!Find<CheckBox>(other, "consent").Enabled, "withdrawn");
        source.Reply = Task.FromResult;
        other.Bind(source);
        Run(other, "v2");
        using var activation = new CancellationTokenSource();
        other.ActivateAsync(activation.Token).GetAwaiter().GetResult();
        Run(other, "v1");
        activation.Cancel();
        Check(!Find<CheckBox>(other, "consent").Enabled && Find<ComboBox>(other, "section").Items.Count == 1,
            "activation revoked");
        other.ActivateAsync(default).GetAwaiter().GetResult();
        var lateReply = new TaskCompletionSource<ModelEvaluation>();
        ModelEvaluation? reply = null;
        source.Reply = result => { reply = result; return lateReply.Task; };
        Run(other, "v1");
        other.DeactivateAsync().GetAwaiter().GetResult();
        var inactiveReport = Find<TextBox>(other, "report");
        int changes = 0;
        inactiveReport.TextChanged += (_, _) => changes++;
        lateReply.SetResult(reply!);
        Application.DoEvents();
        Check(changes == 0 && !inactiveReport.Text.Contains("Accuracy"), "no inactive update");
        source.Reply = Task.FromResult;
        other.ActivateAsync(default).GetAwaiter().GetResult();
        Run(other, "v2");
        Task.Run(source.Lifetime.Cancel).GetAwaiter().GetResult();
        Application.DoEvents();
        Check(Find<ComboBox>(other, "section").Items.Count == 1 &&
            !Find<TextBox>(other, "report").Text.Contains("Accuracy"), "background revocation");
    }
}
