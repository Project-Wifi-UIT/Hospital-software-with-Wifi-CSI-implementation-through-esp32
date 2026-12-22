using System.Text.Json;

namespace Csi.Research.Studio;

public enum StudioTheme { Dark, Light }
public enum StudioLanguage { English, Vietnamese }

public sealed record StudioSettings(StudioTheme Theme = StudioTheme.Dark,
    StudioLanguage Language = StudioLanguage.English);

public sealed class StudioSettingsStore
{
    private readonly string path;

    public StudioSettingsStore(string directory)
    {
        path = Path.Combine(directory, "settings.json");
    }

    public static StudioSettingsStore ForCurrentUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Csi", "ResearchStudio"));

    public StudioSettings Load()
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 4096) return new();
            var value = JsonSerializer.Deserialize<StudioSettings>(file);
            return value is not null && Valid(value) ? value : new();
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(StudioTheme.Light);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public bool TrySave(StudioSettings value)
    {
        if (!Valid(value)) return false;
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool Valid(StudioSettings value) =>
        Enum.IsDefined(value.Theme) && Enum.IsDefined(value.Language);
}
