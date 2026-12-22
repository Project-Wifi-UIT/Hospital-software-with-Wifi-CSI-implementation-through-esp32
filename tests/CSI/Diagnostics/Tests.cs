using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Csi.Research;
using Csi.Research.Studio;

internal static class Tests
{
    private const string Private = "secret-token_C:\\private\\device-label_123";
    private static int passed, failed;

    [STAThread]
    private static int Main()
    {
        ApplicationConfiguration.Initialize();
        Control.CheckForIllegalCrossThreadCalls = true;
        var timer = Stopwatch.StartNew();
        Console.WriteLine($"Runtime {Environment.Version}");
        Check("borrowed backend and explicit redacted file", Health);
        Check("wire rejection and code allowlist", Invalid);
        Check("lifetime and late completions", Lifetime);
        Check("stop isolates throwing exporter", () => ThrowingExporter(true));
        Check("activation cancellation isolates throwing exporter", () => ThrowingExporter(false));
        Check("settings, mode requests and unavailable capabilities", Settings);
        foreach (var theme in Enum.GetValues<StudioTheme>())
            foreach (var language in Enum.GetValues<StudioLanguage>())
            {
                Check($"{theme} {language} docked resize", () =>
                {
                    DockedResize(new(theme, language), createBeforeResize: false);
                    DockedResize(new(theme, language), createBeforeResize: true);
                });
                Check($"{theme} {language} shell and input", () => Layout(new(theme, language)));
            }
        Console.WriteLine($"{passed} passed, {failed} failed, 0 skipped, {timer.ElapsedMilliseconds} ms");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(string name, Action test)
    {
        try
        {
            test();
            Console.WriteLine($"PASS {name}");
            passed++;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL {name} {ex.Message}");
            failed++;
        }
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static void Pump(Func<bool> done)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            Require(timer.Elapsed < TimeSpan.FromSeconds(4), "UI timeout");
        } while (!done());
    }

    private static void Finish(Task task)
    {
        Pump(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static Control Item(Control page, string key) => page.Controls.Find(key, true).Single();
    private static Button ButtonFor(Control page, string key) => (Button)Item(page, key);
    private static void Click(Control page, string key) => ButtonFor(page, key).PerformClick();

    private static BackendReply Success(long dropped = 32) => new(true, "ok",
        JsonSerializer.SerializeToElement(new { mode = "live", collector = "active", camera = "running", dropped }));

    private sealed class Borrowed : IResearchBackend
    {
        public int Calls, Forbidden;
        public Guid Session => Guid.Empty;
        public ResearchMode Mode => ResearchMode.Live;
        public Task<BackendReply> SendAsync(string command, JsonElement? payload, CancellationToken ct)
        {
            if (command != "health" || payload != null) Forbidden++;
            Calls++;
            return Task.FromResult(Success());
        }
        public Task StartAsync(CancellationToken ct) { Forbidden++; throw new NotSupportedException(); }
        public IAsyncEnumerable<SignalFrame> ReadAsync(CancellationToken ct) { Forbidden++; throw new NotSupportedException(); }
        public ValueTask DisposeAsync() { Forbidden++; return default; }
    }

    private static void Health()
    {
        var dir = Directory.CreateTempSubdirectory("csi-diagnostics-");
        string file = Path.Combine(dir.FullName, "report.json");
        try
        {
            var backend = new Borrowed();
            var source = DiagnosticsSource.FromBackend(backend, default) with
            {
                Preview = () => new PreviewStatus("running", "cuda", 999),
                Packets = () => 250
            };
            using (var page = new DiagnosticsPage(source, export: async (bytes, ct) =>
            {
                await using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
                await stream.WriteAsync(bytes, ct);
                return true;
            }))
            {
                Finish(page.ActivateAsync(default));
                Click(page, "export");
                Require(backend.Calls == 0 && !File.Exists(file), "activation side effects");
                Click(page, "refresh");
                Require(backend.Calls == 1 && !File.Exists(file), "health only");
                Require(Item(page, "backend").Text.EndsWith("Responding") &&
                    Item(page, "collector").Text.EndsWith("Active") &&
                    Item(page, "compute").Text.EndsWith("GPU (CUDA)") &&
                    Item(page, "storage").Text.EndsWith("Unknown") &&
                    Item(page, "errors").Text.EndsWith("Unknown"), "health fields");
                Click(page, "export");
                Pump(() => Item(page, "notice").Text == "Export complete");
                Require(File.ReadAllText(file) ==
                    """{"v":1,"mode":"live","code":"ok","collector":"active","camera":"running","dropped":32,"compute":"cuda","packets":250}""",
                    "exact projection");
                Click(page, "export");
                Pump(() => Item(page, "notice").Text == "Export failed");
                Require(!Item(page, "notice").Text.Contains(dir.Name), "export failure");
                Finish(page.DeactivateAsync());
                Click(page, "refresh");
                Require(backend.Calls == 1 && !Item(page, "export").Enabled, "no hidden work");
            }
            Require(backend.Forbidden == 0, "reader, owner or command violation");
        }
        finally
        {
            File.Delete(file);
            dir.Delete();
        }
    }

    private static void Invalid()
    {
        BackendReply reply = Success();
        Exception? failure = null;
        string? json = null;
        using var page = new DiagnosticsPage(new(ResearchMode.Live, default,
            _ => failure == null ? Task.FromResult(reply) : Task.FromException<BackendReply>(failure),
            () => new("running", Private), () => -1),
            export: (bytes, _) => { json = Encoding.UTF8.GetString(bytes.Span); return Task.FromResult(true); });
        Finish(page.ActivateAsync(default));
        void Verify(string code)
        {
            json = null;
            Click(page, "refresh");
            Click(page, "export");
            Require(json != null && !json.Contains("secret") && json.Contains($"\"code\":\"{code}\"") &&
                json.EndsWith("\"compute\":null,\"packets\":null}"), $"export {code}");
            if (code != "ok") Require(Item(page, "collector").Text.EndsWith("Unknown") &&
                Item(page, "dropped").Text.EndsWith("Unknown"), "clear previous sample");
        }
        Verify("ok");
        foreach (var bad in new BackendReply[]
        {
            new(false, Private, null), new(true, Private, Success().Data), new(false, "busy", Success().Data),
            new(true, "ok", null), Success(-1),
            new(true, "ok", JsonSerializer.SerializeToElement(new { mode = "live", collector = Private, camera = "off", dropped = 1 })),
            new(true, "ok", JsonSerializer.SerializeToElement(new { mode = "live", collector = "idle", camera = "off", dropped = 1, label = Private })),
            new(true, "ok", JsonSerializer.SerializeToElement(new { mode = "offline", collector = "idle", camera = "off", dropped = 1 })),
            new(true, "ok", JsonSerializer.SerializeToElement(new { mode = "live", collector = "idle", camera = 123, dropped = 1 })),
            new(true, "ok", JsonSerializer.Deserialize<JsonElement>("""{"mode":"live","collector":"idle","camera":"off","camera":"running"}"""))
        })
        {
            reply = bad;
            Verify("protocol_error");
        }
        foreach (string code in "invalid_request unsupported busy denied study_busy expired withdrawn unavailable cancelled already_done timeout protocol_error internal_error".Split())
        {
            reply = new(false, code, null);
            Verify(code);
        }
        failure = new IOException(Private);
        Verify("unavailable");
        failure = new BackendException(Private);
        Verify("protocol_error");
    }

    private static void Lifetime()
    {
        using var stop = new CancellationTokenSource();
        using var activation = new CancellationTokenSource();
        var delayed = new TaskCompletionSource<BackendReply>();
        var saving = new TaskCompletionSource<bool>();
        CancellationToken request = default, writing = default;
        int calls = 0;
        var slow = new DiagnosticsSource(ResearchMode.Live, default,
            ct => { calls++; request = ct; return delayed.Task; });
        var fast = new DiagnosticsSource(ResearchMode.Live, stop.Token, _ => Task.FromResult(Success(88)));
        using var page = new DiagnosticsPage(slow, export: (_, ct) => { writing = ct; return saving.Task; });
        Finish(page.ActivateAsync(activation.Token));
        Click(page, "refresh");
        Click(page, "refresh");
        Require(calls == 1 && !Item(page, "export").Enabled, "one outstanding request");
        page.Bind(fast);
        Require(request.IsCancellationRequested, "replacement cancels");
        Click(page, "refresh");
        delayed.SetResult(Success(777));
        Pump(() => Item(page, "refresh").Enabled);
        Require(Item(page, "dropped").Text.EndsWith("88"), "old response discarded");
        Click(page, "export");
        Finish(Task.Run(() => stop.Cancel()));
        Pump(() => Item(page, "dropped").Text.EndsWith("Unknown"));
        Require(writing.IsCancellationRequested && !Item(page, "export").Enabled, "stop during export");
        saving.SetResult(true);
        Application.DoEvents();
        Require(Item(page, "notice").Text == "Disconnected", "late export");
        page.Bind(fast with { Stopped = default });
        Click(page, "refresh");
        activation.Cancel();
        Require(Item(page, "dropped").Text.EndsWith("Unknown") && !Item(page, "refresh").Enabled, "cancel");
        delayed = new();
        page.Bind(slow);
        Finish(page.ActivateAsync(default));
        Click(page, "refresh");
        Finish(page.DeactivateAsync());
        delayed.SetResult(Success(222));
        Application.DoEvents();
        Require(request.IsCancellationRequested && Item(page, "dropped").Text.EndsWith("Unknown"), "late after hide");
        using var disconnect = new CancellationTokenSource();
        delayed = new();
        page.Bind(slow with { Stopped = disconnect.Token });
        Finish(page.ActivateAsync(default));
        Click(page, "refresh");
        Finish(Task.Run(() => disconnect.Cancel()));
        delayed.SetResult(Success(333));
        Pump(() => Item(page, "notice").Text == "Disconnected");
        Require(request.IsCancellationRequested && !Item(page, "export").Enabled &&
            Item(page, "dropped").Text.EndsWith("Unknown"), "stop during refresh");
        delayed = new();
        page.Bind(slow);
        Finish(page.ActivateAsync(default));
        Click(page, "refresh");
        page.Dispose();
        Require(request.IsCancellationRequested, "dispose");
        delayed.SetResult(Success());
        Application.DoEvents();
    }

    private static void ThrowingExporter(bool stopSession)
    {
        using var stop = new CancellationTokenSource();
        using var activation = new CancellationTokenSource();
        var saving = new TaskCompletionSource<bool>();
        var cancelled = new TaskCompletionSource();
        using var page = new DiagnosticsPage(new(ResearchMode.Live, stop.Token, _ => Task.FromResult(Success())),
            export: (_, ct) =>
            {
                ct.Register(() =>
                {
                    cancelled.SetResult();
                    throw new InvalidOperationException(Private);
                });
                return saving.Task;
            });
        Finish(page.ActivateAsync(activation.Token));
        Click(page, "refresh");
        Click(page, "export");
        Require(Item(page, "notice").Text == "Exporting…", "export pending");
        try { (stopSession ? stop : activation).Cancel(); }
        catch (AggregateException) { throw new InvalidOperationException("exporter exception escaped host cancellation"); }
        Finish(cancelled.Task);
        Require(!Item(page, "export").Enabled && Item(page, "dropped").Text.EndsWith("Unknown"), "clear on cancel");
        saving.SetResult(true);
        Application.DoEvents();
        Require(Item(page, "notice").Text == "Disconnected", "late success after callback failure");
    }

    private static void Settings()
    {
        StudioSettings? next = null;
        List<ResearchMode> requests = [];
        using var page = new DiagnosticsPage(requestSettings: value => next = value,
            requestMode: requests.Add, available: mode => mode != ResearchMode.Live);
        Finish(page.ActivateAsync(default));
        Require(!Item(page, "refresh").Enabled && !Item(page, "export").Enabled &&
            requests.Count == 0 && next == null, "unbound");
        Click(page, "theme");
        Require(next == new StudioSettings(StudioTheme.Light) && Item(page, "theme").Text == "Use light theme", "host owns settings");
        page.ApplySettings(next!);
        Click(page, "language");
        Require(next == new StudioSettings(StudioTheme.Light, StudioLanguage.Vietnamese), "language request");
        page.ApplySettings(next!);
        Require(Item(page, "theme").Text == "Giao diện tối" && requests.Count == 0, "host applied");
        foreach (var mode in Enum.GetValues<ResearchMode>()) Click(page, mode.ToString());
        Require(requests.SequenceEqual([ResearchMode.Synthetic, ResearchMode.Offline]), "explicit available modes");
    }

    private static void DockedResize(StudioSettings settings, bool createBeforeResize)
    {
        using var host = new Panel { Size = new(348, 120) };
        using var page = new DiagnosticsPage(new(ResearchMode.Live, default, _ => Task.FromResult(Success())),
            settings, _ => { }, _ => { }, (_, _) => Task.FromResult(true)) { Dock = DockStyle.Fill };
        host.Controls.Add(page);
        if (createBeforeResize) host.CreateControl();
        Finish(page.ActivateAsync(default));
        Click(page, "refresh");
        Require(page.Size == new Size(348, 120) && page.IsHandleCreated == createBeforeResize, "wide rail");
        host.Width = 196;
        if (!createBeforeResize) host.CreateControl();
        Application.DoEvents();
        Require(page.Size == new Size(196, 120), "narrow rail");
        var live = ButtonFor(page, "Live");
        var wndProc = typeof(Button).GetMethod("WndProc", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var button in page.Controls[0].Controls.OfType<Button>().OrderBy(b => b.TabIndex))
        {
            var target = page.ActiveControl ?? page;
            var tab = Message.Create(target.Handle, 0x100, (IntPtr)Keys.Tab, IntPtr.Zero);
            Require(target.PreProcessMessage(ref tab) && page.ActiveControl == button, $"Tab to {button.Name}");
            // A hidden window cannot receive native focus. Deliver WM_SETFOCUS after Tab selection.
            wndProc.Invoke(button, [Message.Create(button.Handle, 7, IntPtr.Zero, IntPtr.Zero)]);
            Application.DoEvents();
        }
        Rectangle LiveBounds() => page.RectangleToClient(live.RectangleToScreen(live.ClientRectangle));
        var afterTab = LiveBounds();
        var end = Message.Create(live.Handle, 0x100, (IntPtr)Keys.End, IntPtr.Zero);
        Require(live.PreProcessMessage(ref end), "End handled");
        var afterEnd = LiveBounds();
        Console.WriteLine($"Docked 348→196, handle before resize {createBeforeResize}, " +
            $"Live bottom Tab {afterTab.Bottom}, End {afterEnd.Bottom}, client {page.ClientSize}");
        Require(page.ClientRectangle.Contains(afterTab) && page.ClientRectangle.Contains(afterEnd) &&
            !page.HorizontalScroll.Visible, $"Live Tab {afterTab}, End {afterEnd}, client {page.ClientSize}");
    }

    // Never show a Form. Measure the hidden shell, then exercise those same sizes
    // on a detached control so WinForms enables selection and hit testing.
    private static void Layout(StudioSettings settings)
    {
        using var shell = new StudioWindow(new(), settings);
        var attached = new DiagnosticsPage(settings: settings);
        shell.RegisterPage(attached, "Diagnostics", "Chẩn đoán");
        _ = shell.Handle;
        shell.Size = new Size(420, 280);
        Finish(shell.NavigateAsync(attached.Id, default));
        var toggle = (Button)typeof(StudioWindow).GetProperty("NavToggleButton",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shell)!;
        var sizes = new List<Size>();
        for (int i = 0; i < 2; i++)
        {
            shell.PerformLayout();
            Application.DoEvents();
            sizes.Add(attached.ClientSize);
            Console.WriteLine($"Hidden shell {shell.Size} {shell.DeviceDpi} dpi, {toggle.Text}, page {attached.ClientSize}");
            Invoke(toggle, "OnClick", EventArgs.Empty);
        }
        Require(sizes[0].Width != sizes[1].Width && sizes.All(s => s.Height > 0), "rail widths");
        sizes.AddRange([new(196, 120), new(348, 120), new(780, 480), new(1280, 720)]);

        List<ResearchMode> requests = [];
        int changes = 0, exports = 0;
        using var page = new DiagnosticsPage(new(ResearchMode.Live, default,
            _ => Task.FromResult(Success(long.MaxValue)), () => new("running", "cuda"), () => long.MaxValue),
            settings, _ => changes++, requests.Add, (_, _) => Task.FromResult(++exports > 0));
        page.CreateControl();
        Finish(page.ActivateAsync(default));
        var body = page.Controls[0];
        var buttons = body.Controls.OfType<Button>().OrderBy(b => b.TabIndex).ToArray();
        Require(buttons.Select(b => b.Name).SequenceEqual(
            ["refresh", "export", "theme", "language", "Synthetic", "Offline", "Live"]), "tab order");
        Require(page.BackColor == ColorTranslator.FromHtml(settings.Theme == StudioTheme.Dark ? "#101827" : "#F4F7FA"),
            "theme");
        foreach (var size in sizes)
        {
            page.Size = size;
            page.PerformLayout();
            Click(page, "refresh");
            Application.DoEvents();
            Require(page.Size == size && !page.HorizontalScroll.Visible, $"achieved {page.Size} target {size}");
            Require(Item(page, "refresh").Text == (settings.Language == StudioLanguage.English ? "Refresh" : "Làm mới"), "locale");
            foreach (var key in new[] { "dropped", "packets" })
            {
                var digits = new string(Item(page, key).Text.Where(char.IsDigit).ToArray());
                Require(digits == long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    $"complete counter {key} at {size}");
            }
            foreach (Control item in body.Controls)
            {
                Require(!string.IsNullOrWhiteSpace(item.AccessibleName) && body.ClientRectangle.Contains(item.Bounds),
                    $"bounds {item.Name} {item.Bounds} body {body.Size}");
                Require(!body.Controls.Cast<Control>().Any(other => other != item && item.Bounds.IntersectsWith(other.Bounds)), "overlap");
                var extent = TextRenderer.MeasureText(item.Text, item.Font,
                    new Size(item.Width - item.Padding.Horizontal - 6, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                Require(extent.Height <= item.Height - 4 && extent.Width <= item.Width - item.Padding.Horizontal,
                    $"clipping {item.Name} {extent} {item.Size}");
            }
            void ScrollKey(Keys key)
            {
                var message = Message.Create(page.Handle, 0x100, (IntPtr)key, IntPtr.Zero);
                Require(page.PreProcessMessage(ref message), $"handled {key}");
            }
            if (body.Height > page.ClientSize.Height)
            {
                ScrollKey(Keys.Home);
                Require(page.AutoScrollPosition.Y == 0, "keyboard home");
                ScrollKey(Keys.PageDown);
                Require(page.AutoScrollPosition.Y < 0, "keyboard page down");
                ScrollKey(Keys.PageUp);
                Require(page.AutoScrollPosition.Y == 0, "keyboard page up");
                ScrollKey(Keys.End);
                Require(body.Bottom <= page.ClientSize.Height, "keyboard end");
            }
            foreach (var button in buttons)
            {
                page.ScrollControlIntoView(button);
                var bounds = page.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                Require(page.ClientRectangle.Contains(bounds), $"scroll {button.Name} {bounds} vs {page.ClientSize}");
                var center = new Point(button.Left + button.Width / 2, button.Top + button.Height / 2);
                Require(body.GetChildAtPoint(center) == button, "pointer target");
                ((Button)body.GetChildAtPoint(center)!).PerformClick();
            }
            Click(page, "refresh");
            foreach (var button in buttons)
            {
                page.ScrollControlIntoView(button);
                Invoke(button, "OnKeyDown", new KeyEventArgs(Keys.Space));
                Invoke(button, "OnKeyUp", new KeyEventArgs(Keys.Space));
            }
            Require(changes == 4 && exports == 2 && requests.SequenceEqual(
                Enum.GetValues<ResearchMode>().Concat(Enum.GetValues<ResearchMode>())),
                $"hit and Space actions {changes} {exports} {requests.Count}");
            requests.Clear();
            changes = exports = 0;
        }
    }

    private static void Invoke(Button button, string method, EventArgs args) =>
        typeof(Button).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, [args]);
}
