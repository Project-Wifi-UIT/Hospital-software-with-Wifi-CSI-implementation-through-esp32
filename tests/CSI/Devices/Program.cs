using System.Reflection;
using System.Runtime.InteropServices;
using System.Collections.Immutable;
using Csi.Research;
using Csi.Research.Studio;

namespace Csi.Research.DeviceChecks;

// Offscreen STA test executable for DevicesPage. No packages, no visible UI.
// Exercises synthetic snapshots only: reversed/missing links, selection stability,
// disconnect, session change, theme, language, keyboard access, responsive layout,
// accessible names, and bounded memory.
internal static class Program
{
    private static int passed;
    private static int failed;
    private static readonly List<string> failures = [];

    [STAThread]
    private static int Main()
    {
        // No ApplicationConfiguration.Initialize(): the generator type conflicts with the
        // one imported from ResearchStudio. Offscreen tests do not need it.
        try
        {
            RunAll();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FATAL: {ex}");
            failed++;
        }
        Console.WriteLine();
        Console.WriteLine($"PASS: {passed}  FAIL: {failed}");
        foreach (var f in failures) Console.WriteLine($"  FAILED: {f}");
        return failed == 0 ? 0 : 1;
    }

    private static void RunAll()
    {
        TestShortHost();
        TestBidirectionalLinks();
        TestReversedLinks();
        TestMissingValues();
        TestMissingLinks();
        TestSelectionStableOnRefresh();
        TestSelectionClearedOnRemoval();
        TestDisconnectClears();
        TestSessionChangeClears();
        TestThemeDark();
        TestThemeLight();
        TestLanguageEnglish();
        TestLanguageVietnamese();
        TestKeyboardAccess();
        TestAccessibleNames();
        TestNarrowLayout();
        TestLargeLayout();
        TestCollapsedRailViewport();
        TestExpandedRailViewport();
        TestBoundedMemory();
        TestStaleDetection();
        TestNoInventedData();
        TestHostLifecycle();
        TestHostNavigation();
        TestViewports();
        TestRefreshScroll();
    }

    // ---- Helpers ----

    private static void Check(bool condition, string name)
    {
        if (condition) { passed++; Console.WriteLine($"  ok: {name}"); }
        else { failed++; failures.Add(name); Console.WriteLine($"  FAIL: {name}"); }
    }

    private static (StudioWindow window, DevicesPage page, Panel host) CreatePage(
        StudioTheme theme = StudioTheme.Dark,
        StudioLanguage lang = StudioLanguage.English)
    {
        var settings = new StudioSettings(theme, lang);
        var factory = new StudioFactory(_ => new SyntheticBackend());
        var window = new StudioWindow(factory, settings);
        var page = new DevicesPage(window, settings);
        var host = new Panel { Size = new Size(900, 600) };
        host.Controls.Add(page);
        page.Dock = DockStyle.Fill;
        host.CreateControl();
        page.ActivateAsync(CancellationToken.None).Wait();
        return (window, page, host);
    }

    private static StudioSnapshot MakeSnapshot(
        StudioState state,
        Guid session,
        params LinkSample[] links)
    {
        var signal = new StudioSignal(session, 0, 1_000_000,
            [.. links], null, "synthetic", null);
        return new StudioSnapshot(state, [signal], 0);
    }

    private static StudioSnapshot EmptySnapshot(StudioState state, Guid session) =>
        new(state, [], 0);

    // ---- Tests ----

    private static void TestBidirectionalLinks()
    {
        Console.WriteLine("TestBidirectionalLinks");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            var snap = MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.5, null, -55, 0.02, 10),
                new LinkSample("esp-b", "esp-a", 0.7, null, -57, 0.03, 12));
            page.ApplySnapshot(snap);
            Check(page.EndpointCount == 2, "two endpoints observed");
            Check(page.HasEndpoint("esp-a"), "esp-a present");
            Check(page.HasEndpoint("esp-b"), "esp-b present");
            Check(page.ListItemCount == 2, "list has two items");
            Check(page.TopologyText.Contains("esp-a -> esp-b"), "topology shows a->b");
            Check(page.TopologyText.Contains("esp-b -> esp-a"), "topology shows b->a");
            foreach (var id in new[] { "esp-a", "esp-b" })
            {
                SelectEndpoint(page, id);
                var before = InspectorText(page);
                Check(before.Contains("esp-a -> esp-b|Amplitude|0.5|Phase (rad)|n/a|RSSI (dBm)|-55 dBm|Spread|0.02|Packets|10") &&
                      before.Contains("esp-b -> esp-a|Amplitude|0.7|Phase (rad)|n/a|RSSI (dBm)|-57 dBm|Spread|0.03|Packets|12"),
                    $"both directions have their own values for {id}");
                Publish(window, MakeSnapshot(StudioState.Running, session, snap.Signals[0].Links.Reverse().ToArray()));
                Check(page.LinksText == "2" && InspectorText(page) == before, $"distinct links stable after reorder for {id}");
                Publish(window, snap);
            }
            var link = snap.Signals[0].Links[0];
            Publish(window, MakeSnapshot(StudioState.Running, session, link, link));
            Check(page.LinksText == "1" && !InspectorText(page).Contains("esp-b -> esp-a"), "duplicate and absent directions");
        }
    }

    private static void TestReversedLinks()
    {
        Console.WriteLine("TestReversedLinks");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            // Only B->A present; A->B is absent (reversed direction only).
            var snap = MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-b", "esp-a", 0.3, null, -60, 0.01, 5));
            page.ApplySnapshot(snap);
            Check(page.EndpointCount == 2, "both endpoints still observed from one-directional link");
            Check(page.TopologyText.Contains("esp-b -> esp-a"), "topology shows b->a");
            Check(!page.TopologyText.Contains("esp-a -> esp-b"), "topology does not invent a->b");
        }
    }

    private static void TestMissingValues()
    {
        Console.WriteLine("TestMissingValues");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            var snap = MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", null, null, null, null, 0));
            page.ApplySnapshot(snap);
            // Select esp-a to inspect its values.
            SelectEndpoint(page, "esp-a");
            Check(page.AmplitudeText == "n/a", "null amplitude shows n/a");
            Check(page.PhaseText == "n/a", "null phase shows n/a");
            Check(page.RssiText == "n/a", "null rssi shows n/a");
            Check(page.SpreadText == "n/a", "null spread shows n/a");
            Check(page.TopologyText.Contains("n/a"), "topology shows n/a for missing values");
        }
    }

    private static void TestMissingLinks()
    {
        Console.WriteLine("TestMissingLinks");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            // First snapshot has links.
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.5, null, -55, 0.02, 10)));
            Check(page.EndpointCount == 2, "endpoints present initially");
            // Next snapshot has zero links (empty signals array with a signal that has no links).
            var emptySignal = new StudioSignal(session, 1, 2_000_000, [], null, "synthetic", null);
            page.ApplySnapshot(new StudioSnapshot(StudioState.Running, [emptySignal], 0));
            Check(page.TopologyText.Contains("No links") || page.TopologyText.Contains("n/a"),
                "topology reports missing links");
        }
    }

    private static void TestSelectionStableOnRefresh()
    {
        Console.WriteLine("TestSelectionStableOnRefresh");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.5, null, -55, 0.02, 10),
                new LinkSample("esp-b", "esp-a", 0.7, null, -57, 0.03, 12)));
            SelectEndpoint(page, "esp-b");
            Check(page.SelectedEndpoint == "esp-b", "esp-b selected");
            // Refresh with same endpoints, new values.
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.9, null, -50, 0.05, 20),
                new LinkSample("esp-b", "esp-a", 0.1, null, -65, 0.01, 8)));
            Check(page.SelectedEndpoint == "esp-b", "selection survives refresh");
            Check(page.EndpointText == "esp-b", "inspector still shows esp-b");
        }
    }

    private static void TestSelectionClearedOnRemoval()
    {
        Console.WriteLine("TestSelectionClearedOnRemoval");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.5, null, -55, 0.02, 10)));
            SelectEndpoint(page, "esp-b");
            Check(page.SelectedEndpoint == "esp-b", "esp-b selected");
            // New session with only esp-a -> esp-c; esp-b is gone.
            var session2 = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session2,
                new LinkSample("esp-a", "esp-c", 0.5, null, -55, 0.02, 10)));
            Check(page.SelectedEndpoint != "esp-b", "selection cleared when endpoint removed");
        }
    }

    private static void TestDisconnectClears()
    {
        Console.WriteLine("TestDisconnectClears");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.5, null, -55, 0.02, 10)));
            Check(page.EndpointCount == 2, "endpoints present before disconnect");
            page.ApplySnapshot(EmptySnapshot(StudioState.Disconnected, session));
            Check(page.EndpointCount == 0, "endpoints cleared on disconnect");
            Check(page.ListItemCount == 1, "list shows empty placeholder");
            Check(page.TopologyText.Length > 0, "topology shows disconnect notice");
        }
    }

    private static void TestSessionChangeClears()
    {
        Console.WriteLine("TestSessionChangeClears");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var s1 = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, s1,
                new LinkSample("old-a", "old-b", 0.5, null, -55, 0.02, 10)));
            Check(page.HasEndpoint("old-a"), "old session endpoint present");
            var s2 = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, s2,
                new LinkSample("new-a", "new-b", 0.5, null, -55, 0.02, 10)));
            Check(!page.HasEndpoint("old-a"), "old session endpoint cleared on session change");
            Check(page.HasEndpoint("new-a"), "new session endpoint present");
        }
    }

    private static void TestThemeDark()
    {
        Console.WriteLine("TestThemeDark");
        var (window, page, host) = CreatePage(StudioTheme.Dark);
        using (window) using (page) using (host)
        {
            page.ApplySettings(new StudioSettings(StudioTheme.Dark, StudioLanguage.English));
            // Dark palette: background #101827, surface #182439.
            Check(page.ListBackColor == ColorTranslator.FromHtml("#182439"),
                $"dark list back color (got {page.ListBackColor})");
            Check(page.TopologyBackColor == ColorTranslator.FromHtml("#182439"),
                $"dark topology back color (got {page.TopologyBackColor})");
        }
    }

    private static void TestThemeLight()
    {
        Console.WriteLine("TestThemeLight");
        var (window, page, host) = CreatePage(StudioTheme.Dark);
        using (window) using (page) using (host)
        {
            page.ApplySettings(new StudioSettings(StudioTheme.Light, StudioLanguage.English));
            // Light palette: surface #FFFFFF.
            Check(page.ListBackColor == ColorTranslator.FromHtml("#FFFFFF"),
                $"light list back color (got {page.ListBackColor})");
            Check(page.TopologyBackColor == ColorTranslator.FromHtml("#FFFFFF"),
                $"light topology back color (got {page.TopologyBackColor})");
        }
    }

    private static void TestLanguageEnglish()
    {
        Console.WriteLine("TestLanguageEnglish");
        var (window, page, host) = CreatePage(StudioTheme.Dark, StudioLanguage.English);
        using (window) using (page) using (host)
        {
            page.ApplySettings(new StudioSettings(StudioTheme.Dark, StudioLanguage.English));
            Check(page.ListHeaderText == "Observed endpoints", $"EN list header (got '{page.ListHeaderText}')");
            Check(page.InspectorHeaderText == "Device inspector", $"EN inspector header (got '{page.InspectorHeaderText}')");
            Check(page.TopologyHeaderText == "Network topology", $"EN topology header (got '{page.TopologyHeaderText}')");
        }
    }

    private static void TestLanguageVietnamese()
    {
        Console.WriteLine("TestLanguageVietnamese");
        var (window, page, host) = CreatePage(StudioTheme.Dark, StudioLanguage.English);
        using (window) using (page) using (host)
        {
            page.ApplySettings(new StudioSettings(StudioTheme.Dark, StudioLanguage.Vietnamese));
            Check(page.ListHeaderText == "Điểm cuối quan sát được", $"VI list header (got '{page.ListHeaderText}')");
            Check(page.InspectorHeaderText == "Chi tiết thiết bị", $"VI inspector header (got '{page.InspectorHeaderText}')");
            Check(page.TopologyHeaderText == "Liên kết mạng", $"VI topology header (got '{page.TopologyHeaderText}')");
        }
    }

    private static void TestKeyboardAccess()
    {
        Console.WriteLine("TestKeyboardAccess");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.5, null, -55, 0.02, 10),
                new LinkSample("esp-b", "esp-a", 0.7, null, -57, 0.03, 12)));
            // ListBox supports arrow-key navigation natively; verify it can receive focus.
            var list = FindListBox(page);
            Check(list != null, "device ListBox found");
            if (list != null)
            {
                Check(list.TabStop, "ListBox is in tab order");
                Check(list.Items.Count == 2, "ListBox has two items for arrow navigation");
                SendMessage(list.Handle, WM_KEYDOWN, (int)Keys.Down, 1);
                Check(page.EndpointText == "esp-b" && !page.ListAccessibleName.Contains("Enter"), "Down inspects without Enter");
                Check(page.SelectedEndpoint == "esp-b", "keyboard-driven selection updates inspector");
            }
        }
    }

    private static void TestAccessibleNames()
    {
        Console.WriteLine("TestAccessibleNames");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            Check(page.ListAccessibleName.Length > 0, "list has accessible name");
            Check(page.TopologyAccessibleName.Length > 0, "topology has accessible name");
            var list = FindListBox(page);
            Check(list?.AccessibleName?.Length > 0, "ListBox AccessibleName set");
        }
    }

    private static void TestNarrowLayout()
    {
        Console.WriteLine("TestNarrowLayout");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            host.Width = 400; // below NarrowWidth=560
            Application.DoEvents();
            Check(page.SplitOrientation == Orientation.Horizontal,
                $"narrow 400px layout stacks vertically (got {page.SplitOrientation})");
        }
    }

    private static void TestLargeLayout()
    {
        Console.WriteLine("TestLargeLayout");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            host.Width = 1000; // above NarrowWidth=560
            Application.DoEvents();
            Check(page.SplitOrientation == Orientation.Vertical,
                $"large 1000px layout side-by-side (got {page.SplitOrientation})");
        }
    }

    private static void TestCollapsedRailViewport()
    {
        Console.WriteLine("TestCollapsedRailViewport");
        // 348px allocated page width (collapsed rail): still narrow -> stacked layout.
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            host.Width = 348;
            host.Height = 500;
            Application.DoEvents();
            Check(page.SplitOrientation == Orientation.Horizontal,
                $"348px collapsed-rail width stacks (got {page.SplitOrientation})");
            Check(page.Width <= 348, $"page fits within 348px (got {page.Width})");
            var list = FindListBox(page);
            Check(list != null && list.Height > 0, $"list visible at 348px (height {list?.Height})");
        }
    }

    private static void TestExpandedRailViewport()
    {
        Console.WriteLine("TestExpandedRailViewport");
        // 196px allocated page width (expanded rail on a very small window): stacked, controls reachable.
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            host.Width = 196;
            host.Height = 400;
            Application.DoEvents();
            Check(page.SplitOrientation == Orientation.Horizontal,
                $"196px expanded-rail width stacks (got {page.SplitOrientation})");
            Check(page.Width <= 196, $"page fits within 196px (got {page.Width})");
            var list = FindListBox(page);
            Check(list != null && list.Width > 0, $"list has width at 196px (width {list?.Width})");
            Check(list != null && list.TabStop, "ListBox still tabbable at 196px");
        }
    }

    private static void TestBoundedMemory()
    {
        Console.WriteLine("TestBoundedMemory");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            // Flood with many distinct endpoint IDs across snapshots.
            for (var i = 0; i < 200; i++)
            {
                var a = $"dev-{i}-a";
                var b = $"dev-{i}-b";
                page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                    new LinkSample(a, b, 0.5, null, -55, 0.02, 1)));
                if (i == 32)
                {
                    SelectEndpoint(page, b);
                    Check(page.EndpointCount == 64 && page.HasEndpoint(a) && page.EndpointText == b, "pair 33 selectable");
                }
            }
            SelectEndpoint(page, "dev-199-b");
            Check(page.HasEndpoint("dev-199-a") && page.EndpointText == "dev-199-b" &&
                  page.TopologyText.Contains("dev-199-a -> dev-199-b"), "latest pair selectable at capacity");
            Check(page.EndpointCount <= 64, $"endpoint count bounded (got {page.EndpointCount})");
        }
    }

    private static void TestStaleDetection()
    {
        Console.WriteLine("TestStaleDetection");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.5, null, -55, 0.02, 10)));
            SelectEndpoint(page, "esp-a");
            Check(page.FreshnessText == "Live", $"fresh endpoint is Live (got '{page.FreshnessText}')");
            Check(page.FreshnessTone == StudioTone.Live, "fresh tone is Live");
            // Simulate staleness by waiting beyond the 2s threshold.
            Thread.Sleep(2200);
            Application.DoEvents();
            Check(page.FreshnessText == "Stale" && page.FreshnessTone == StudioTone.Warning &&
                FindListBox(page)!.Items.Cast<object>().All(i => i.ToString()!.Contains("Stale")) &&
                page.TopologyText.Contains("Stale"), "silence ages list, inspector and topology together");
            // Re-render freshness via a no-op snapshot that doesn't touch esp-a.
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-x", "esp-y", 0.1, null, -70, 0.01, 1)));
            // esp-a is now stale (not updated in the latest snapshot, past threshold).
            Check(page.IsEndpointStale("esp-a"), "esp-a detected as stale");
        }
    }

    private static void TestNoInventedData()
    {
        Console.WriteLine("TestNoInventedData");
        var (window, page, host) = CreatePage();
        using (window) using (page) using (host)
        {
            var session = Guid.NewGuid();
            page.ApplySnapshot(MakeSnapshot(StudioState.Running, session,
                new LinkSample("esp-a", "esp-b", 0.5, null, -55, 0.02, 10)));
            var topo = page.TopologyText;
            // Topology must clearly separate observed links from conceptual router transport.
            Check(topo.Contains("Observed sensing links"), "topology labels observed links");
            Check(topo.Contains("Conceptual router transport"), "topology labels conceptual router");
            Check(topo.Contains("not observed") || topo.Contains("conceptual"),
                "router section marked as not observed");
            // The observed-links section (before the router section) must contain only
            // endpoint IDs and actual LinkSample metrics — no invented fields.
            var observedSection = topo.Split("Conceptual router transport")[0];
            Check(!observedSection.Contains("distance", StringComparison.OrdinalIgnoreCase),
                "no distance invented in observed links");
            Check(!observedSection.Contains("position", StringComparison.OrdinalIgnoreCase),
                "no spatial position invented in observed links");
            Check(!observedSection.Contains("online", StringComparison.OrdinalIgnoreCase),
                "no online state invented in observed links");
            Check(!observedSection.Contains("health", StringComparison.OrdinalIgnoreCase),
                "no health invented in observed links");
            Check(!observedSection.Contains("quality", StringComparison.OrdinalIgnoreCase),
                "no packet quality invented in observed links");
            // Router section must explicitly state these are not displayed.
            var routerSection = topo.Contains("Conceptual router transport")
                ? topo.Split("Conceptual router transport")[1]
                : string.Empty;
            Check(routerSection.Contains("AP") && routerSection.Contains("collector"), "conceptual AP transport role");
            Check(routerSection.Contains("conceptual") || routerSection.Contains("not observed"),
                "router section explicitly conceptual/not observed");
        }
    }

    private const int WM_KEYDOWN = 0x100, EM_LINESCROLL = 0xb6, EM_GETFIRSTVISIBLELINE = 0xce;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessage(nint handle, int message, nint wParam, nint lParam);

    // Drive the real StudioWindow event publishers without showing a form or starting a session.
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Publish(StudioWindow window, StudioSnapshot snapshot) =>
        typeof(StudioWindow).GetMethod("OnSessionUpdated", Private)!.Invoke(window, [snapshot]);

    private static void Change(StudioWindow window, StudioSettings settings) =>
        typeof(StudioWindow).GetMethod("UpdateSettings", Private)!.Invoke(window, [settings]);

    private static bool TimerRunning(DevicesPage page) =>
        ((System.Windows.Forms.Timer)typeof(DevicesPage).GetField("freshnessTimer", Private)!.GetValue(page)!).Enabled;

    private static void TestHostNavigation()
    {
        using var window = new StudioWindow(new StudioFactory(_ => new SyntheticBackend()), new StudioSettings());
        var page = new DevicesPage(window, window.Settings);
        // Test-only composition. Never show the form or start a backend.
        window.RegisterPage(page, "Devices", "Thiết bị");
        window.NavigateAsync(page.Id, default).GetAwaiter().GetResult();
        var session = Guid.NewGuid();
        Publish(window, MakeSnapshot(StudioState.Running, session, new LinkSample("a", "b", 1, null, null, null, 1)));
        Check(window.CurrentPageId == page.Id && TimerRunning(page) && page.EndpointText == "a", "navigate into Devices");
        window.NavigateAsync("overview", default).GetAwaiter().GetResult();
        Publish(window, EmptySnapshot(StudioState.Disconnected, session));
        Change(window, new StudioSettings(StudioTheme.Light, StudioLanguage.Vietnamese));
        Check(page.Parent == null && !TimerRunning(page) && page.EndpointCount == 0 && page.EndpointText == "a",
            "detached state clears without rendering");
        window.NavigateAsync(page.Id, default).GetAwaiter().GetResult();
        Check(!TimerRunning(page) && page.TopologyText.Contains("Phiên đã kết thúc") &&
              page.ListBackColor == ColorTranslator.FromHtml("#FFFFFF"), "reattach renders localized terminal state");
    }

    private static void TestHostLifecycle()
    {
        var (window, page, host) = CreatePage();
        using (window) using (host)
        {
            var session = Guid.NewGuid();
            var data = MakeSnapshot(StudioState.Running, session, new LinkSample("left", "right", 1, null, null, null, 1));
            Publish(window, data);
            Check(page.EndpointText == "left" && TimerRunning(page), "host starts timer");
            Publish(window, EmptySnapshot(StudioState.Starting, session));
            Check(page.EndpointCount == 0 && !TimerRunning(page) && !page.TopologyText.Contains("left"), "starting clears old signal");
            Publish(window, EmptySnapshot(StudioState.Running, session));
            Check(page.SelectedEndpoint == null && page.FreshnessText == "n/a", "empty running stays clear");
            Publish(window, data);
            Publish(window, EmptySnapshot(StudioState.Disconnected, session));
            Check(!TimerRunning(page) && page.EndpointCount == 0, "disconnect stops timer");
            Change(window, new StudioSettings(StudioTheme.Light, StudioLanguage.Vietnamese));
            Check(page.TopologyText.Contains("Phiên đã kết thúc") && page.TopologyBackColor == ColorTranslator.FromHtml("#FFFFFF"),
                "host updates terminal language and theme");
            foreach (var state in new[] { StudioState.Unavailable, StudioState.Failed, StudioState.Stopped, StudioState.CleanupIncomplete })
            {
                Publish(window, data);
                Publish(window, data with { State = state });
                Check(!TimerRunning(page) && page.SelectedEndpoint == null && page.EndpointCount == 0 &&
                    !page.TopologyText.Contains("left"), $"{state} discards even a populated batch");
            }
            page.DeactivateAsync().Wait();
            var previous = page.TopologyText;
            Publish(window, data);
            Check(!TimerRunning(page) && page.TopologyText == previous, "inactive page does not paint");
            page.ActivateAsync(default).Wait();
            Check(TimerRunning(page) && page.EndpointText == "left", "reactivate displays latest");
            page.Dispose();
            Publish(window, EmptySnapshot(StudioState.Disconnected, session));
            Check(page.EndpointCount == 2 && !TimerRunning(page), "disposed page detached and timer stopped");
        }
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in Descendants(c)) yield return child;
        }
    }

    private static string InspectorText(DevicesPage page) =>
        string.Join("|", Descendants(page).OfType<Label>().Where(c => c.Visible)
            .OrderBy(c => c.Top).ThenBy(c => c.Left).Select(c => c.Text));

    // Scroll the real viewport to the target and intersect every ancestor client area.
    private static bool Reachable(Control c, Panel scroll)
    {
        if (scroll.Contains(c))
        {
            var y = scroll.PointToClient(c.PointToScreen(Point.Empty)).Y - scroll.AutoScrollPosition.Y;
            var max = scroll.VerticalScroll.Visible
                ? Math.Max(0, scroll.VerticalScroll.Maximum - scroll.VerticalScroll.LargeChange + 1) : 0;
            scroll.AutoScrollPosition = new Point(0, Math.Clamp(y, 0, max));
            if (-scroll.AutoScrollPosition.Y > max) return false;
        }
        return FullyVisible(c);
    }

    private static bool FullyVisible(Control c)
    {
        var rect = c.Parent!.RectangleToScreen(c.Bounds);
        var clip = rect;
        for (Control? p = c.Parent; p != null; p = p.Parent)
            clip.Intersect(p.RectangleToScreen(p.ClientRectangle));
        if (!c.Visible || rect.Width <= 0 || rect.Height <= 0 || rect != clip) return false;
        if (c is not Label label) return true;
        var needed = label.GetPreferredSize(new Size(label.Width, 0));
        return needed.Width <= label.Width && needed.Height <= label.Height;
    }

    private static void Press(Control target, Keys key)
    {
        var message = Message.Create(target.Handle, WM_KEYDOWN, (int)key, 1);
        if (!target.PreProcessMessage(ref message))
            SendMessage(target.Handle, WM_KEYDOWN, (int)key, 1);
    }

    private static Control ActiveLeaf(Control control)
    {
        while (control is ContainerControl { ActiveControl: { } active }) control = active;
        return control;
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint handle);

    private static void TestShortHost()
    {
        foreach (var lang in Enum.GetValues<StudioLanguage>())
        foreach (var theme in Enum.GetValues<StudioTheme>())
        {
            // A child form inside an unparented panel has native handles and tab
            // routing but no visible top-level window. The factory has no backend.
            using var surface = new Panel { Size = new Size(1100, 700) };
            using var window = new StudioWindow(new StudioFactory(), new StudioSettings(theme, lang)) { TopLevel = false };
            surface.Controls.Add(window);
            surface.CreateControl();
            window.Visible = true;
            Application.DoEvents();
            Check(!IsWindowVisible(window.Handle), "embedded host stays offscreen");
            var page = new DevicesPage(window, window.Settings);
            window.RegisterPage(page, "Devices", "Thiết bị");
            window.NavigateAsync(page.Id, default).GetAwaiter().GetResult();
            Publish(window, MakeSnapshot(StudioState.Running, Guid.NewGuid(),
                new LinkSample("esp-a", "esp-b", 0.5, 1.25, -55, 0.02, 10),
                new LinkSample("esp-b", "esp-a", 0.7, null, -57, 0.03, 12)));
            var list = FindListBox(page)!;
            var text = Descendants(page).OfType<TextBox>().Single();
            var scroll = Descendants(page).OfType<Panel>().Single(c => c.AutoScroll);
            window.Size = new Size(420, 560);
            foreach (var expanded in new[] { false, true })
            {
                if (expanded)
                    ((Button)typeof(StudioWindow).GetProperty("NavToggleButton", Private)!.GetValue(window)!).PerformClick();
                foreach (var height in new[] { 560, 280, 560 })
                {
                    window.Size = new Size(420, height);
                    Application.DoEvents();
                    string tag = $"{lang} {theme} rail expanded={expanded} host={window.Size} page={page.Size}";
                    Check(window.Height == height && page.Width == (expanded ? 196 : 348) && page.Height == height - 160,
                        $"actual host geometry {tag}");
                    list.Select();
                    Press(list, Keys.Home);
                    bool first = FullyVisible(list) && list.ClientRectangle.Contains(list.GetItemRectangle(0));
                    Press(list, Keys.Down);
                    Check(first && list.ClientRectangle.Contains(list.GetItemRectangle(1)) && page.EndpointText == "esp-b",
                        $"full selectable cards {tag} client={list.ClientSize.Height} item={list.ItemHeight}");
                    Press(list, Keys.Tab);
                    var target = ActiveLeaf(window);
                    var rows = Descendants(scroll).OfType<Label>().Where(l => l.Visible).ToArray();
                    var missing = rows.ToHashSet();
                    bool tabbed = target == scroll && scroll.CanSelect && scroll.TabStop;
                    Press(target, Keys.Home);
                    int start = scroll.AutoScrollPosition.Y;
                    for (int step = 0; step < 64; step++)
                    {
                        missing.RemoveWhere(FullyVisible);
                        int previous = scroll.AutoScrollPosition.Y;
                        Press(target, Keys.PageDown);
                        if (previous == scroll.AutoScrollPosition.Y) break;
                    }
                    int end = scroll.AutoScrollPosition.Y;
                    bool bottom = FullyVisible(text);
                    Press(target, Keys.PageUp);
                    bool back = scroll.AutoScrollPosition.Y > end;
                    Press(target, Keys.Home);
                    Check(tabbed && !string.IsNullOrEmpty(scroll.AccessibleName) && start == 0 &&
                        rows.Length >= 30 && missing.Count == 0 && back && end < 0 && bottom &&
                        scroll.AutoScrollPosition.Y == 0 && page.EndpointText == "esp-b",
                        $"keyboard reaches metrics {tag} tab={target.GetType().Name} missed={missing.Count}/{rows.Length} Y={start}/{end}");
                    Press(target, Keys.End);
                    bool reachedEnd = scroll.AutoScrollPosition.Y == end;
                    Press(target, Keys.Up);
                    bool up = scroll.AutoScrollPosition.Y > end;
                    Press(target, Keys.Down);
                    Check(reachedEnd && up && scroll.AutoScrollPosition.Y == end, $"inspector End and arrows {tag}");
                    Press(target, Keys.Home);
                    Press(target, Keys.Tab);
                    Check(ActiveLeaf(window) == text && FullyVisible(text), $"tab reaches full topology from top {tag}");
                    for (int i = 0; i < 48; i++) Press(text, Keys.PageDown);
                    int last = text.GetPositionFromCharIndex(text.Text.TrimEnd().Length - 1).Y;
                    Check(last >= 0 && last + text.Font.Height <= text.ClientSize.Height && FullyVisible(text),
                        $"topology last line via PageDown {tag} last={last} height={text.ClientSize.Height}");
                }
            }
        }
    }

    private static void TestViewports()
    {
        foreach (var lang in Enum.GetValues<StudioLanguage>())
        foreach (var theme in Enum.GetValues<StudioTheme>())
        {
            var (window, page, host) = CreatePage(theme, lang);
            using (window) using (host)
            {
                var session = Guid.NewGuid();
                void Refresh(int packets) => Publish(window, MakeSnapshot(StudioState.Running, session,
                    new LinkSample("esp-a", "esp-b", 0.5, 1.25, -55, 0.02, packets),
                    new LinkSample("esp-b", "esp-a", 0.7, null, -57, 0.03, 12)));
                Refresh(10);
                var list = FindListBox(page)!;
                var controls = Descendants(page).ToArray();
                var scroll = controls.OfType<Panel>().Single(c => c.AutoScroll);
                foreach (var size in new Size[] { new(196, 400), new(348, 500), new(900, 600), new(1400, 900) })
                {
                    host.Size = size;
                    Application.DoEvents();
                    var tag = $"{size.Width}x{size.Height} {lang} {theme} {page.DeviceDpi}dpi";
                    var missed = controls.Where(c => c.Visible && c is Label or TextBox or ListBox)
                        .Where(c => !Reachable(c, scroll)).Select(c => c is Label ? c.Text : c.GetType().Name).ToArray();
                    Check(page.Size == size && !scroll.HorizontalScroll.Visible && missed.Length == 0,
                        $"reachable {tag} [{string.Join(",", missed)}]");
                    SendMessage(list.Handle, WM_KEYDOWN, (int)Keys.End, 1);
                    Check(page.EndpointText == "esp-b" && list.ClientRectangle.Contains(list.GetItemRectangle(1)) &&
                        !page.ListAccessibleName.Contains("Enter") && list.DrawMode == DrawMode.OwnerDrawFixed &&
                        list.Items[1]!.ToString()!.Contains(page.LinksText), $"keyboard endpoint card {tag}");
                    SendMessage(list.Handle, WM_KEYDOWN, (int)Keys.Home, 1);
                    var text = controls.OfType<TextBox>().Single();
                    SendMessage(text.Handle, EM_LINESCROLL, 0, 1000);
                    var first = SendMessage(text.Handle, EM_GETFIRSTVISIBLELINE, 0, 0);
                    var y = scroll.AutoScrollPosition.Y;
                    Refresh(page.PacketsText == "10" ? 11 : 10);
                    var last = text.GetPositionFromCharIndex(text.TextLength - 1);
                    Check(page.EndpointText == "esp-a" && scroll.AutoScrollPosition.Y == y &&
                        SendMessage(text.Handle, EM_GETFIRSTVISIBLELINE, 0, 0) == first &&
                        last.Y >= 0 && last.Y + text.Font.Height <= text.ClientSize.Height &&
                        (size.Width != 196 || first > 0), $"actual scroll limits on changed sample {tag}");
                }
            }
        }
    }

    private static void TestRefreshScroll()
    {
        var (window, page, host) = CreatePage(lang: StudioLanguage.Vietnamese);
        using (window) using (host)
        {
            host.Size = new Size(196, 400);
            var session = Guid.NewGuid();
            for (int i = 0; i < 32; i++)
                Publish(window, MakeSnapshot(StudioState.Running, session, new LinkSample($"a{i}", $"b{i}", 1, null, null, null, 1)));
            var list = FindListBox(page)!;
            var text = Descendants(page).OfType<TextBox>().Single();
            var scroll = Descendants(page).OfType<Panel>().Single(c => c.AutoScroll);
            list.TopIndex = 30;
            scroll.AutoScrollPosition = new Point(0, int.MaxValue / 2);
            var y = scroll.AutoScrollPosition.Y;
            SendMessage(text.Handle, EM_LINESCROLL, 0, 1000);
            var first = SendMessage(text.Handle, EM_GETFIRSTVISIBLELINE, 0, 0);
            Publish(window, MakeSnapshot(StudioState.Running, session, new LinkSample("a31", "b31", 2, null, null, null, 2)));
            Check(list.TopIndex == 30 && page.SelectedEndpoint == "a0", "off-selection list scroll retained");
            Check(first > 0 && SendMessage(text.Handle, EM_GETFIRSTVISIBLELINE, 0, 0) == first &&
                text.GetPositionFromCharIndex(text.TextLength - 1).Y < text.ClientSize.Height, "wrapped topology scroll retained");
            Check(y < 0 && scroll.AutoScrollPosition.Y == y, "outer scroll retained");
            Publish(window, MakeSnapshot(StudioState.Running, session,
                new LinkSample("a31", "b31", 0.555, 1.555, -55.5, 0.012, 1000),
                new LinkSample("b31", "a31", 0.333, 1.333, -57.5, 0.023, 2000)));
            Check(list.TopIndex == 30 && text.GetPositionFromCharIndex(text.TextLength - 1).Y + text.Font.Height
                <= text.ClientSize.Height, "bottom remains reachable after more wrapped lines and card updates");
        }
    }

    // ---- Utilities ----

    private static void SelectEndpoint(DevicesPage page, string id)
    {
        var list = FindListBox(page);
        if (list == null) return;
        for (var i = 0; i < list.Items.Count; i++)
        {
            var text = list.Items[i]?.ToString() ?? string.Empty;
            if (text.StartsWith(id, StringComparison.Ordinal))
            {
                list.SelectedIndex = i;
                return;
            }
        }
    }

    private static ListBox? FindListBox(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is ListBox lb) return lb;
            var found = FindListBox(c);
            if (found != null) return found;
        }
        return null;
    }
}
