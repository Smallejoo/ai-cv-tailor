using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace CvTailor.Ai;

internal sealed class LoopbackSignIn : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    public string RedirectUri { get; }
    public string State { get; } = RandomValue();
    public string Nonce { get; } = RandomValue();
    public string Verifier { get; } = RandomValue();
    public LoopbackSignIn()
    {
        listener.Start();
        RedirectUri = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/auth/callback";
    }
    internal static string RandomValue() => Base64Url(RandomNumberGenerator.GetBytes(32));
    internal static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    internal static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    public string AuthorizationUrl(string hostId, ChatGptAccount? account)
    {
        var values = new Dictionary<string, string>
        {
            ["client_id"] = account?.ClientId ?? "dynamic_agent_client", ["ext_agent_host_id"] = hostId,
            ["response_type"] = "code", ["redirect_uri"] = RedirectUri,
            ["scope"] = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct",
            ["resource"] = "https://api.openai.com/v1", ["state"] = State, ["nonce"] = Nonce,
            ["code_challenge_method"] = "S256", ["code_challenge"] = Challenge(Verifier)
        };
        if (account == null) values["agent_name_hint"] = "AI CV Tailor";
        else if (!string.IsNullOrEmpty(account.IdToken)) values["id_token_hint"] = account.IdToken;
        return "https://auth.openai.com/api/accounts/authorize?" + string.Join("&", values.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
    }
    internal static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = item.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0].Replace('+', ' '));
            var value = pair.Length == 2 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "";
            if (!values.TryAdd(key, value)) throw new InvalidDataException("Duplicate callback parameter.");
        }
        return values;
    }
    internal static (string Code, string ClientId) ValidateCallback(Dictionary<string, string> data, string expectedState, string? existingClient)
    {
        if (!data.TryGetValue("state", out var state) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(expectedState)))
            throw new InvalidDataException("Sign-in state did not match. Start a new sign-in.");
        if (data.ContainsKey("error")) throw new InvalidOperationException("OpenAI did not authorize this sign-in. Check app/account eligibility or the permissions you chose, then try again.");
        if (!data.TryGetValue("code", out var code) || string.IsNullOrWhiteSpace(code)) throw new InvalidDataException("No authorization code returned.");
        var client = data.GetValueOrDefault("client_id", existingClient ?? "");
        if (string.IsNullOrWhiteSpace(client) || client == "dynamic_agent_client" || (existingClient != null && existingClient != client))
            throw new InvalidDataException("OpenAI did not return the expected registered client ID.");
        return (code, client);
    }
    public async Task<(string Code, string ClientId)> WaitAsync(string? existingClient, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            using var stream = client.GetStream();
            using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct); requestTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            var buffer = new byte[16384]; var length = 0;
            try
            {
                while (length < buffer.Length)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(length), requestTimeout.Token);
                    if (read == 0) break;
                    length += read;
                    if (Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n")) break;
                }
                var line = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n")[0].Split(' ');
                if (line.Length != 3 || line[0] != "GET" || !line[1].StartsWith("/auth/callback?"))
                { await Reply(stream, "Not found.", ct, "404 Not Found"); continue; }
                var data = ParseQuery(line[1][line[1].IndexOf('?')..]);
                // Ignore unrelated local requests; they must not consume the pending attempt.
                if (data.GetValueOrDefault("state") != State) { await Reply(stream, "Invalid sign-in state.", ct, "400 Bad Request"); continue; }
                try
                {
                    var result = ValidateCallback(data, State, existingClient);
                    await Reply(stream, "Sign-in response received. Return to CV Tailor to see verification and test results. You may close this tab.", ct);
                    return result;
                }
                catch { await Reply(stream, "Sign-in was not authorized. Return to CV Tailor for details.", ct, "400 Bad Request"); throw; }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* Ignore stalled local requests. */ }
        }
    }
    private static async Task Reply(NetworkStream stream, string message, CancellationToken ct, string status = "200 OK")
    {
        var body = Encoding.UTF8.GetBytes("<!doctype html><html><body><h2>CV Tailor</h2><p>" + message + "</p></body></html>");
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header, ct); await stream.WriteAsync(body, ct);
    }
    public void Dispose() => listener.Stop();
}
