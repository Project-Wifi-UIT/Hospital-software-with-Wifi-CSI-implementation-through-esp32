using Csi.Research.Checks;

namespace Csi.Research.Checks;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string fixturePath;
        string mode;
        if (args.Length > 0)
        {
            fixturePath = args[0];
            mode = "explicit";
        }
        else
        {
            var candidate = FindDefaultFixture();
            if (candidate == null)
            {
                Console.Error.WriteLine("error=fixture_missing");
                Console.Error.WriteLine("usage=ResearchChecks [fixture-path]");
                return 2;
            }
            fixturePath = candidate;
            mode = "default";
        }

        if (!File.Exists(fixturePath))
        {
            Console.Error.WriteLine("error=fixture_missing");
            return 2;
        }

        string fixtureJson;
        try
        {
            fixtureJson = File.ReadAllText(fixturePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("error=fixture_unreadable");
            return 2;
        }

        Console.WriteLine($"event=fixture_loaded mode={mode}");
        FixtureChecks checks;
        try
        {
            checks = new FixtureChecks(fixtureJson);
        }
        catch (Exception)
        {
            Console.WriteLine("event=fixture_invalid");
            Console.WriteLine("0 passed, 1 failed");
            return 1;
        }

        checks.RunAll();
        Console.WriteLine($"event=checks_complete passed={checks.Passed} failed={checks.Failures.Count} total={checks.Total}");
        Console.WriteLine($"{checks.Passed} passed, {checks.Failures.Count} failed, {checks.Total} total");
        if (checks.Failures.Count > 0)
        {
            Console.WriteLine("event=checks_failed checks=" + string.Join(",", checks.Failures));
            return 1;
        }
        return 0;
    }

    private static string? FindDefaultFixture()
    {
        var baseDirectory = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDirectory, "synthetic-fixtures.v1.json"),
            Path.Combine(baseDirectory, "Fixtures", "synthetic-fixtures.v1.json"),
            Path.Combine(baseDirectory, "fixtures", "synthetic-fixtures.v1.json"),
            Path.Combine(baseDirectory, "..", "Fixtures", "synthetic-fixtures.v1.json")
        ];
        return candidates.FirstOrDefault(File.Exists);
    }
}
