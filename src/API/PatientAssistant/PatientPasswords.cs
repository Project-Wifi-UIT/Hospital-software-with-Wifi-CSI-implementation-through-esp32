using HospitalUsers.Security;
using HospitalUsers.Services;
using System.Text.Json;

namespace HospitalApi;

// Single API instance. An operator binds each verified mailbox to one canonical profile.
// Never deliver to an alias from the demo login table or to a client-supplied address.
internal sealed class PatientPasswords
{
    private sealed record Entry(string Salt, string Hash);
    private readonly Dictionary<string,string> addresses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Entry> saved;
    private readonly string path;
    private readonly object gate = new();

    public PatientPasswords(IConfiguration config)
    {
        var root = config["Recovery:PatientDataDirectory"] ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HospitalApi", "Recovery");
        if (!Path.IsPathFullyQualified(root)) throw new InvalidOperationException("Use an absolute recovery data directory.");
        path = Path.Combine(root, "patient-passwords.json");
        foreach (var pair in config.GetSection("Recovery:Patients").GetChildren())
        {
            if (pair.Value is not { } email || !Validation.IsEmail(email) ||
                addresses.Values.Contains(email, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid or duplicate patient recovery mailbox.");
            addresses.Add(pair.Key, email);
        }
        try
        {
            saved = JsonSerializer.Deserialize<Dictionary<string,Entry>>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Invalid credential store.");
            if (saved.Values.Any(e => e is null || string.IsNullOrEmpty(e.Hash) || string.IsNullOrEmpty(e.Salt)))
                throw new InvalidDataException("Invalid credential record.");
        }
        catch (FileNotFoundException) { saved = new(); }
        catch (DirectoryNotFoundException) { saved = new(); }
    }

    internal string? Find(string email) => addresses.FirstOrDefault(x =>
        x.Value.Equals(email, StringComparison.OrdinalIgnoreCase)).Key;
    internal string? Address(string id) => addresses.GetValueOrDefault(id);
    internal string Version(string id) { lock (gate) return saved.GetValueOrDefault(id)?.Salt ?? "initial"; }
    internal bool Matches(string id, string password, string seed)
    {
        lock (gate) return saved.TryGetValue(id, out var e)
            ? PasswordHasher.Verify(password, e.Salt, e.Hash) : seed == password;
    }

    internal bool Save(string id, string version, (string Salt,string Hash) hash)
    {
        lock (gate)
        {
            if (Version(id) != version) return false;
            var next = new Dictionary<string,Entry>(saved) { [id] = new(hash.Salt,hash.Hash) };
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var file = new FileStream(temp, options))
                {
                    JsonSerializer.Serialize(file, next);
                    file.Flush(true);
                }
                File.Move(temp, path, true);
                saved[id] = next[id];
                return true;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
