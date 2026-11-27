using System.Security.Cryptography;
using System.Text.Json;

namespace CvTailor.Ai;

public sealed class ChatGptAccount
{
    public string ClientId { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Label { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string IdToken { get; set; } = "";
    public string[] Scopes { get; set; } = [];
    public DateTimeOffset ExpiresAt { get; set; }
    public bool Welcomed { get; set; }
    public bool CanUsePlan => Scopes.Contains("chatgpt.tokens.use.direct") && Scopes.Contains("resource.invoke");
    public override string ToString() => $"{Label} · {ClientId[^Math.Min(8, ClientId.Length)..]}";
}

public sealed class ConnectionState
{
    public string HostId { get; set; } = "urn:uuid:" + Guid.NewGuid();
    public string? ActiveClientId { get; set; }
    public List<ChatGptAccount> Accounts { get; set; } = [];
}

public sealed class ConnectionStore(string? folder = null)
{
    private readonly string folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CvTailor", "Auth");
    public IDisposable Lock()
    {
        Directory.CreateDirectory(folder);
        try { return new FileStream(Path.Combine(folder, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new InvalidOperationException("Another CV Tailor window is using the connection. Finish or cancel that operation first."); }
    }
    public ConnectionState Load()
    {
        var path = Path.Combine(folder, "accounts.dat");
        if (!File.Exists(path)) return new ConnectionState();
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<ConnectionState>(bytes) ?? throw new InvalidDataException("Invalid connection settings."); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public void Save(ConnectionState state)
    {
        Directory.CreateDirectory(folder);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state);
        try
        {
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            var path = Path.Combine(folder, "accounts.dat"); var temp = path + ".tmp";
            File.WriteAllBytes(temp, encrypted); File.Move(temp, path, true);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
