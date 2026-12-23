using System.Reflection;
using Csi.Research.Studio;

namespace Csi.Research.ShellChecks;

// Isolated offscreen harness for the CSI 10 shell. STA console process, no visible
// window, no user preference stores, no network, no SQL Server.
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(args.Contains("--logical-96") ? HighDpiMode.DpiUnaware : HighDpiMode.PerMonitorV2);
        // Keep one STA context installed across creation and disposal of every test form.
        Control.CheckForIllegalCrossThreadCalls = true;
        using var loop = new ApplicationContext();
        using var ui = new WindowsFormsSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        int result = 1;
        ui.Post(_ =>
        {
            try { result = RunChecks(); }
            finally { loop.ExitThread(); }
        }, null);
        Application.Run(loop);
        return result;
    }

    private static int RunChecks()
    {
        var output = Path.Combine(Path.GetTempPath(), "csi10-shell-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        var tests = ShellTests.All();
        var failed = 0;
        try
        {
            foreach (var (name, run) in tests)
            {
                try
                {
                    run(output);
                    Console.WriteLine($"PASS {name}");
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
        finally
        {
            if (Environment.GetEnvironmentVariable("CSI10_KEEP_OUTPUT") == "1")
            {
                Console.WriteLine("OUTPUT " + output);
            }
            else
            {
                try { Directory.Delete(output, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        Console.WriteLine($"TOTAL {tests.Count} FAILED {failed}");
        return failed == 0 ? 0 : 1;
    }
}

internal static class Ui
{
    private static readonly MethodInfo ButtonOnClick = typeof(Button).GetMethod(
        "OnClick", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException("Button.OnClick not found.");

    // Raises the real Click event offscreen; no visible window is involved.
    public static void Click(Button button) => ButtonOnClick.Invoke(button, [EventArgs.Empty]);

    // CreateControl() is a no-op while the form is invisible, so force the handle
    // through the Handle getter to run the real OnHandleCreated path offscreen.
    // Child handles are lazy too, so walk the tree: WM_PRINT only renders children
    // that already own an HWND.
    public static void CreateHandle(Control root)
    {
        _ = root.Handle;
        foreach (Control child in root.Controls)
            CreateHandle(child);
    }

    public static void RunSync(Func<Task> action)
    {
        var task = action();
        PumpTask(task, 60_000, "async operation");
        task.GetAwaiter().GetResult();
    }

    public static T RunSync<T>(Func<Task<T>> action)
    {
        var task = action();
        PumpTask(task, 60_000, "async operation");
        return task.GetAwaiter().GetResult();
    }

    public static void PumpUntil(Func<bool> condition, int timeoutMs, string what)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            Application.DoEvents();
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException($"Timed out waiting for {what} after {timeoutMs} ms.");
            Thread.Sleep(5);
        }
        Application.DoEvents();
    }

    public static void PumpFor(int milliseconds)
    {
        var deadline = Environment.TickCount64 + milliseconds;
        while (Environment.TickCount64 < deadline)
        {
            Application.DoEvents();
            Thread.Sleep(5);
        }
        Application.DoEvents();
    }

    private static void PumpTask(Task task, int timeoutMs, string what)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!task.IsCompleted)
        {
            Application.DoEvents();
            if (Environment.TickCount64 > deadline)
                throw new TimeoutException($"Timed out waiting for {what} after {timeoutMs} ms.");
            Thread.Sleep(1);
        }
    }
}

internal static class Check
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Check failed: " + message);
    }

    public static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(
                $"Check failed: {message}. Expected <{expected}> but was <{actual}>.");
    }

    public static void Throws<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Check failed: {message}. Expected {typeof(T).Name} but got {ex.GetType().Name}: {ex.Message}");
        }
        throw new InvalidOperationException(
            $"Check failed: {message}. Expected {typeof(T).Name} but nothing was thrown.");
    }
}
