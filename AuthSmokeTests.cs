using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CvTailor.Ai;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CvTailor;

internal static class AuthSmokeTests
{
    public static async Task Run()
    {
        var dir = Path.Combine(Environment.CurrentDirectory, "TestResults"); Directory.CreateDirectory(dir);
        try
        {
            static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
            static async Task Reject(Func<Task> action, string message)
            {
                var rejected = false; try { await action(); } catch { rejected = true; }
                Check(rejected, message);
            }
            Check(LoopbackSignIn.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", "PKCE challenge mismatch");
            using (var callback = new LoopbackSignIn())
            {
                var url = new Uri(callback.AuthorizationUrl("urn:uuid:test", null));
                var q = LoopbackSignIn.ParseQuery(url.Query);
                Check(q["client_id"] == "dynamic_agent_client" && q["redirect_uri"] == callback.RedirectUri && !q.ContainsKey("client_secret"), "Initial authorization contract failed");
                using var http = new HttpClient(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var waiting = callback.WaitAsync(null, timeout.Token);
                using var bad = await http.GetAsync(callback.RedirectUri + "?state=wrong&code=fake&client_id=oaiapp_test");
                Check(bad.StatusCode == HttpStatusCode.BadRequest && !waiting.IsCompleted, "Wrong state consumed authorization");
                using var good = await http.GetAsync(callback.RedirectUri + "?state=" + callback.State + "&code=test-code&client_id=oaiapp_test");
                var result = await waiting;
                Check(result.ClientId == "oaiapp_test" && result.Code == "test-code", "Loopback callback failed");
                var returning = LoopbackSignIn.ParseQuery(new Uri(callback.AuthorizationUrl("urn:uuid:test", new ChatGptAccount { ClientId = "oaiapp_test" })).Query);
                Check(returning["client_id"] == "oaiapp_test" && !returning.ContainsKey("agent_name_hint"), "Returning registration contract failed");
            }
            await Reject(() => Task.FromResult(LoopbackSignIn.ValidateCallback(new() { ["state"] = "s", ["code"] = "x", ["client_id"] = "other" }, "s", "expected")), "Client substitution accepted");
            await Reject(() => Task.FromResult(LoopbackSignIn.ValidateCallback(new() { ["state"] = "s", ["error"] = "access_denied" }, "s", null)), "Denied consent accepted");
            using var rsa = RSA.Create(2048); var key = new RsaSecurityKey(rsa) { KeyId = "test-key" };
            var descriptor = new SecurityTokenDescriptor
            {
                Issuer = "https://auth.openai.com", Audience = "oaiapp_test",
                IssuedAt = DateTime.UtcNow, NotBefore = DateTime.UtcNow.AddMinutes(-1), Expires = DateTime.UtcNow.AddMinutes(5),
                Claims = new Dictionary<string, object> { ["sub"] = "test-subject", ["nonce"] = "test-nonce", ["email"] = "fictional@example.test" },
                SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256)
            };
            var jwt = new JsonWebTokenHandler().CreateToken(descriptor);
            var identity = await ChatGptConnection.ValidateIdentity(jwt, "oaiapp_test", "test-nonce", [key]);
            Check(identity.Subject == "test-subject", "Valid ID token rejected");
            await Reject(() => ChatGptConnection.ValidateIdentity(jwt, "wrong-audience", "test-nonce", [key]), "Wrong audience accepted");
            await Reject(() => ChatGptConnection.ValidateIdentity(jwt, "oaiapp_test", "wrong-nonce", [key]), "Wrong nonce accepted");
            using var otherRsa = RSA.Create(2048);
            await Reject(() => ChatGptConnection.ValidateIdentity(jwt, "oaiapp_test", "test-nonce", [new RsaSecurityKey(otherRsa) { KeyId = "test-key" }]), "Wrong signature accepted");
            descriptor.NotBefore = DateTime.UtcNow.AddMinutes(-10); descriptor.Expires = DateTime.UtcNow.AddMinutes(-5); descriptor.IssuedAt = DateTime.UtcNow.AddMinutes(-10);
            await Reject(() => ChatGptConnection.ValidateIdentity(new JsonWebTokenHandler().CreateToken(descriptor), "oaiapp_test", "test-nonce", [key]), "Expired ID token accepted");
            var vaultPath = Path.Combine(dir, "AuthFixture"); var vault = new ConnectionStore(vaultPath);
            var state = new ConnectionState(); state.Accounts.Add(new ChatGptAccount
            {
                ClientId = "oaiapp_test", Subject = "test-subject", Label = "Fictional account", AccessToken = "fake-access-token-for-tests",
                Scopes = ["resource.invoke", "chatgpt.tokens.use.direct"], ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
            });
            using (vault.Lock()) { vault.Save(state); Check(vault.Load().HostId == state.HostId, "Host ID changed"); }
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(vaultPath, "accounts.dat"))).Contains("fake-access-token"), "Credentials saved in plaintext");
            using (vault.Lock()) await Reject(() => Task.FromResult(vault.Lock()), "Concurrent session lock not enforced");
            var fake = new FakeOpenAi(); using var connection = new ChatGptConnection(vault, fake);
            var models = await connection.ModelsAsync("oaiapp_test", CancellationToken.None);
            Check(models.Count == 1 && models[0].Id == "test-model", "Model catalog filtering failed");
            Check(await connection.TestAsync("oaiapp_test", "test-model", CancellationToken.None) == "OK", "Test response not received");
            Check(fake.TestPayloadChecked, "Test payload was not checked");
            using var failedStream = new MemoryStream(Encoding.UTF8.GetBytes("data: {\"type\":\"response.output_text.delta\",\"delta\":\"OK\"}\n\ndata: {\"type\":\"response.failed\"}\n\n"));
            await Reject(() => ChatGptConnection.ReadResponse(failedStream, CancellationToken.None), "Failed stream marked successful");
            using var partialStream = new MemoryStream(Encoding.UTF8.GetBytes("data: {\"type\":\"response.output_text.delta\",\"delta\":\"OK\"}\n\n"));
            await Reject(() => ChatGptConnection.ReadResponse(partialStream, CancellationToken.None), "Interrupted stream marked successful");
            File.WriteAllText(Path.Combine(dir, "auth-results.txt"), "PASS: PKCE reference vector; loopback callback; state/consent/client validation; returning registration; JWT signature, audience, nonce and expiry; Windows-encrypted persistence; stable host ID; exclusive session lock; model filtering; exact CV-free test payload; completed/failed/interrupted streams. All credentials in these tests are synthetic. Live sign-in is separate.");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "auth-results.txt"), "FAIL: " + ex); Environment.ExitCode = 1; }
    }
    private sealed class FakeOpenAi : HttpMessageHandler
    {
        public bool TestPayloadChecked { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Headers.Authorization?.Parameter != "fake-access-token-for-tests") throw new Exception("Wrong bearer credential");
            if (request.RequestUri!.AbsolutePath.EndsWith("/models")) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"models\":[{\"slug\":\"test-model\",\"display_name\":\"Test model\",\"visibility\":\"list\"},{\"slug\":\"hidden\",\"display_name\":\"Hidden\",\"visibility\":\"hidden\"}]}") };
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)); var p = payload.RootElement;
            TestPayloadChecked = p.GetProperty("model").GetString() == "test-model" && p.GetProperty("store").GetBoolean() == false && p.GetProperty("stream").GetBoolean() && p.GetProperty("input").GetArrayLength() == 1 && p.GetProperty("input")[0].GetProperty("content").GetString() == "Reply with exactly OK." && p.EnumerateObject().Count() == 4;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("data: {\"type\":\"response.output_text.delta\",\"delta\":\"OK\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n", Encoding.UTF8, "text/event-stream") };
        }
    }
}
