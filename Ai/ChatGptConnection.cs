using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CvTailor.Ai;

public sealed record AiModel(string Id, string Name)
{
    public override string ToString() => Name;
}

public sealed class ChatGptConnection : IDisposable
{
    private const string Issuer = "https://auth.openai.com";
    private const string Resource = "https://api.openai.com/v1";
    private const string TokenUrl = Issuer + "/api/accounts/oauth/token";
    private readonly HttpClient http;
    private readonly ConnectionStore store;
    public ChatGptConnection(ConnectionStore? store = null, HttpMessageHandler? handler = null)
    {
        this.store = store ?? new ConnectionStore();
        http = handler == null ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) : new HttpClient(handler);
        http.Timeout = TimeSpan.FromSeconds(90);
    }
    public ConnectionState ReadAccounts() { using var gate = store.Lock(); return store.Load(); }
    public async Task<ChatGptAccount> SignInAsync(string? clientId, Action<string> progress, CancellationToken ct)
    {
        using var gate = store.Lock();
        var state = store.Load(); store.Save(state); // Persist host ID before any registration.
        var previous = clientId == null ? null : state.Accounts.Single(a => a.ClientId == clientId);
        using var callback = new LoopbackSignIn();
        progress("Finish signing in and granting permission in your browser. This attempt expires in 5 minutes.");
        Process.Start(new ProcessStartInfo(callback.AuthorizationUrl(state.HostId, previous)) { UseShellExecute = true });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var result = await callback.WaitAsync(previous?.ClientId, timeout.Token);
        progress("Verifying your sign-in with OpenAI…");
        using var tokens = await PostToken(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = result.ClientId, ["code"] = result.Code,
            ["code_verifier"] = callback.Verifier, ["redirect_uri"] = callback.RedirectUri, ["resource"] = Resource
        }, ct);
        var rawId = Required(tokens.RootElement, "id_token");
        var jwks = new JsonWebKeySet(await http.GetStringAsync(Issuer + "/.well-known/jwks.json", ct));
        var identity = await ValidateIdentity(rawId, result.ClientId, callback.Nonce, jwks.GetSigningKeys());
        if (previous != null && previous.Subject != identity.Subject) throw new InvalidOperationException("The signed-in account does not match the saved account. Choose Add another account instead.");
        var account = new ChatGptAccount { ClientId = result.ClientId, Subject = identity.Subject, Label = identity.Label, Welcomed = previous?.Welcomed ?? false };
        UpdateTokens(account, tokens.RootElement, requireScopes: true);
        account.IdToken = rawId;
        state.Accounts.RemoveAll(a => a.ClientId == account.ClientId && a.Subject == account.Subject);
        state.Accounts.Add(account); state.ActiveClientId = account.ClientId; store.Save(state);
        return account;
    }
    internal static async Task<(string Subject, string Label)> ValidateIdentity(string rawId, string clientId, string nonce, IEnumerable<SecurityKey> keys)
    {
        var validation = await new JsonWebTokenHandler().ValidateTokenAsync(rawId, new TokenValidationParameters
        {
            ValidIssuer = Issuer, ValidAudience = clientId, IssuerSigningKeys = keys,
            ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
            RequireExpirationTime = true, RequireSignedTokens = true, ClockSkew = TimeSpan.FromSeconds(5),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256], IncludeTokenOnFailedValidation = false
        });
        if (!validation.IsValid) throw new InvalidOperationException("OpenAI identity verification failed (signature, issuer, audience or expiration). Start a new sign-in.");
        var jwt = (JsonWebToken)validation.SecurityToken;
        if (!jwt.TryGetPayloadValue<string>("nonce", out var actualNonce) || actualNonce != nonce || string.IsNullOrWhiteSpace(jwt.Subject))
            throw new InvalidOperationException("OpenAI identity verification failed (nonce or subject).");
        var label = jwt.TryGetPayloadValue<string>("email", out var email) ? email : jwt.Subject;
        return (jwt.Subject, label);
    }
    private static string Required(JsonElement root, string name) => root.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()) ? item.GetString()! : throw new InvalidDataException("OpenAI response is missing " + name + ".");
    private static void UpdateTokens(ChatGptAccount account, JsonElement tokens, bool requireScopes)
    {
        if (!tokens.TryGetProperty("token_type", out var type) || !string.Equals(type.GetString(), "Bearer", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsupported OpenAI token type.");
        account.AccessToken = Required(tokens, "access_token");
        if (tokens.TryGetProperty("refresh_token", out var refresh)) account.RefreshToken = refresh.GetString() ?? "";
        if (tokens.TryGetProperty("scope", out var scopes)) account.Scopes = (scopes.GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        else if (requireScopes) account.Scopes = [];
        var seconds = tokens.TryGetProperty("expires_in", out var expires) && expires.TryGetDouble(out var n) && n > 0 && n < 31536000 ? n : 0;
        account.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(seconds);
    }
    private async Task<JsonDocument> PostToken(Dictionary<string, string> values, CancellationToken ct)
    {
        using var response = await http.PostAsync(TokenUrl, new FormUrlEncodedContent(values), ct);
        await EnsureSuccess(response, ct);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
    }
    private async Task<ChatGptAccount> ReadyAccount(ConnectionState state, string clientId, CancellationToken ct)
    {
        var account = state.Accounts.Single(a => a.ClientId == clientId);
        if (string.IsNullOrEmpty(account.AccessToken)) throw new InvalidOperationException("Sign in to this account first.");
        if (!account.CanUsePlan) throw new InvalidOperationException("Signed in, but ChatGPT plan usage was not granted. Continue with ChatGPT and authorize plan usage.");
        if (account.ExpiresAt <= DateTimeOffset.UtcNow.AddSeconds(60))
        {
            if (string.IsNullOrEmpty(account.RefreshToken)) throw new InvalidOperationException("Your session expired. Continue with ChatGPT again.");
            using var tokens = await PostToken(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["client_id"] = account.ClientId, ["refresh_token"] = account.RefreshToken, ["resource"] = Resource }, ct);
            UpdateTokens(account, tokens.RootElement, false); store.Save(state);
            if (!account.CanUsePlan) throw new InvalidOperationException("ChatGPT plan usage is no longer authorized.");
        }
        return account;
    }
    public async Task<List<AiModel>> ModelsAsync(string clientId, CancellationToken ct)
    {
        using var gate = store.Lock(); var state = store.Load(); var account = await ReadyAccount(state, clientId, ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, Resource + "/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccessToken);
        using var response = await http.SendAsync(request, ct); await EnsureSuccess(response, ct);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (!json.RootElement.TryGetProperty("models", out var models)) throw new InvalidDataException("OpenAI did not return a ChatGPT model catalog. Sign in again or check account eligibility.");
        return models.EnumerateArray().Where(m => m.TryGetProperty("visibility", out var v) && v.GetString() == "list")
            .Select(m => new AiModel(Required(m, "slug"), Required(m, "display_name"))).ToList();
    }
    public async Task<string> TestAsync(string clientId, string model, CancellationToken ct)
    {
        using var gate = store.Lock(); var state = store.Load(); var account = await ReadyAccount(state, clientId, ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, Resource + "/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccessToken);
        request.Content = JsonContent.Create(new { model, input = new[] { new { role = "user", content = "Reply with exactly OK." } }, store = false, stream = true });
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct); await EnsureSuccess(response, ct);
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await ReadResponse(stream, ct);
    }
    public async Task<string> GenerateAsync(string clientId, string model, string instructions, string input, CancellationToken ct)
    {
        using var gate = store.Lock(); var state = store.Load(); var account = await ReadyAccount(state, clientId, ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, Resource + "/responses");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account.AccessToken);
        request.Content = JsonContent.Create(new { model, instructions, input = new[] { new { role = "user", content = input } }, store = false, stream = true });
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct); await EnsureSuccess(response, ct);
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await ReadResponse(stream, ct);
    }
    internal static async Task<string> ReadResponse(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream);
        var text = new StringBuilder(); var data = new StringBuilder();
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("data:")) { data.AppendLine(line[5..].TrimStart()); if (data.Length > 1_000_000) throw new InvalidDataException("AI event too large."); continue; }
            if (line.Length != 0 || data.Length == 0) continue;
            var payload = data.ToString().Trim(); data.Clear(); if (payload == "[DONE]") break;
            using var json = JsonDocument.Parse(payload); var root = json.RootElement;
            var type = root.GetProperty("type").GetString();
            if (type == "response.output_text.delta") { text.Append(root.GetProperty("delta").GetString()); if (text.Length > 100000) throw new InvalidDataException("Unexpectedly large test response."); }
            if (type is "response.failed" or "response.incomplete" or "error") throw new InvalidOperationException("AI test did not complete. Check ChatGPT usage limits or try another available model. Event: " + type);
            if (type == "response.completed")
            {
                if (!root.TryGetProperty("response", out var result) || result.GetProperty("status").GetString() != "completed") throw new InvalidOperationException("AI request did not complete successfully.");
                if (text.Length == 0 && result.TryGetProperty("output", out var output))
                    foreach (var item in output.EnumerateArray())
                        if (item.TryGetProperty("content", out var content))
                            foreach (var part in content.EnumerateArray())
                                if (part.TryGetProperty("type", out var kind) && kind.GetString() == "output_text") text.Append(part.GetProperty("text").GetString());
                if (string.IsNullOrWhiteSpace(text.ToString())) throw new InvalidOperationException("The test completed without a text response.");
                return text.ToString().Trim();
            }
        }
        throw new InvalidOperationException("AI stream ended before completion. Connection is not verified.");
    }
    public void MarkWelcomed(string clientId)
    {
        using var gate = store.Lock(); var state = store.Load(); state.Accounts.Single(a => a.ClientId == clientId).Welcomed = true; store.Save(state);
    }
    public async Task<bool> SignOutAsync(string clientId, CancellationToken ct)
    {
        using var gate = store.Lock(); var state = store.Load(); var account = state.Accounts.Single(a => a.ClientId == clientId); var revoked = false;
        try
        {
            if (!string.IsNullOrEmpty(account.RefreshToken))
            {
                using var discovery = JsonDocument.Parse(await http.GetStringAsync(Issuer + "/.well-known/openid-configuration", ct));
                var endpoint = new Uri(Required(discovery.RootElement, "revocation_endpoint"));
                if (endpoint.Scheme != "https" || endpoint.Host != "auth.openai.com") throw new InvalidDataException("Unexpected revocation endpoint.");
                using var response = await http.PostAsync(endpoint, new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = account.RefreshToken, ["token_type_hint"] = "refresh_token", ["client_id"] = account.ClientId }), ct);
                revoked = response.IsSuccessStatusCode;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException) { }
        finally
        {
            account.AccessToken = account.RefreshToken = account.IdToken = ""; account.Scopes = []; account.ExpiresAt = default;
            store.Save(state);
        }
        return revoked;
    }
    private static async Task EnsureSuccess(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var code = "";
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.TryGetProperty("error", out var error))
                code = error.ValueKind == JsonValueKind.String ? error.GetString() ?? "" : error.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
        }
        catch (JsonException) { }
        if (!Regex.IsMatch(code, "^[a-zA-Z0-9_-]{1,100}$")) code = "request_failed";
        var id = response.Headers.TryGetValues("x-request-id", out var ids) ? ids.FirstOrDefault() : null;
        if (id != null && !Regex.IsMatch(id, "^[a-zA-Z0-9_-]{1,150}$")) id = null;
        throw new InvalidOperationException($"OpenAI returned HTTP {(int)response.StatusCode} ({code}). " +
            (response.StatusCode == System.Net.HttpStatusCode.Forbidden ? "This account, app or region may not be eligible. " : response.StatusCode == System.Net.HttpStatusCode.Unauthorized ? "Sign in again. " : (int)response.StatusCode == 429 ? "Check your ChatGPT usage limits. " : "Try again or check your connection. ") + (id == null ? "" : "Request ID: " + id));
    }
    public void Dispose() => http.Dispose();
}
