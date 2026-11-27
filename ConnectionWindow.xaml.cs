using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CvTailor.Ai;

namespace CvTailor;

public partial class ConnectionWindow : Window
{
    private readonly ChatGptConnection connection = new();
    private CancellationTokenSource? operation;
    private bool filling;
    private readonly bool liveTest;
    public bool Verified { get; private set; }
    private ChatGptAccount? Account => Accounts.SelectedItem as ChatGptAccount;
    public ConnectionWindow(bool liveTest = false)
    {
        this.liveTest = liveTest;
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            try { LoadAccounts(); if (liveTest) await SignIn(); }
            catch (Exception ex) { Report("failed", ex.Message); }
        };
        Closing += (_, _) => operation?.Cancel();
        Closed += (_, _) => { if (operation == null) connection.Dispose(); };
        UpdateButtons();
    }
    private void LoadAccounts(string? selected = null)
    {
        var state = connection.ReadAccounts(); filling = true;
        Accounts.ItemsSource = state.Accounts;
        Accounts.SelectedItem = state.Accounts.FirstOrDefault(a => a.ClientId == (selected ?? state.ActiveClientId));
        filling = false; Models.ItemsSource = null; Verified = false; UpdateButtons();
    }
    private void UpdateButtons()
    {
        if (Connect == null) return;
        var idle = operation == null;
        Connect.IsEnabled = AddAccount.IsEnabled = Accounts.IsEnabled = idle;
        Models.IsEnabled = idle;
        Refresh.IsEnabled = idle && Account?.CanUsePlan == true && !string.IsNullOrEmpty(Account.AccessToken);
        Test.IsEnabled = Refresh.IsEnabled && Models.SelectedItem is AiModel;
        SignOut.IsEnabled = idle && Account != null && !string.IsNullOrEmpty(Account.AccessToken);
        Cancel.IsEnabled = !idle;
        PlanLabel.Text = Verified ? "Connected · Using ChatGPT plan" : Account?.CanUsePlan == true && !string.IsNullOrEmpty(Account.AccessToken) ? "Using ChatGPT plan · AI test not yet verified" : "Not connected";
    }
    private void OnAccountChanged(object sender, SelectionChangedEventArgs e)
    {
        if (filling || Models == null) return;
        Models.ItemsSource = null; Verified = false; UpdateButtons();
    }
    private void OnModelChanged(object sender, SelectionChangedEventArgs e) { Verified = false; UpdateButtons(); }
    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (operation != null) return;
        operation = new CancellationTokenSource(TimeSpan.FromMinutes(7)); Verified = false; UpdateButtons();
        try { await action(operation.Token); }
        catch (OperationCanceledException) { Report("cancelled", "Connection operation cancelled or timed out. You can try again."); }
        catch (Exception ex) { Report("failed", ex is System.Net.Http.HttpRequestException ? "Could not reach OpenAI. Check your internet connection and retry." : ex.Message); }
        finally { operation.Dispose(); operation = null; UpdateButtons(); if (!IsVisible) connection.Dispose(); }
    }
    private void Report(string stage, string message)
    {
        ConnectionStatus.Text = message;
        if (!liveTest) return;
        // Deliberately excludes account identity, OAuth URLs and all credentials.
        try
        {
            var dir = Path.Combine(Environment.CurrentDirectory, "TestResults"); Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "live-connection.json"), JsonSerializer.Serialize(new { stage, message, utc = DateTimeOffset.UtcNow }));
        }
        catch (IOException) { }
    }
    private async Task SignIn() => await Run(async ct =>
    {
        var account = await connection.SignInAsync(Account?.ClientId, text => Report("awaiting_sign_in", text), ct);
        LoadAccounts(account.ClientId);
        if (!account.CanUsePlan) { Report("permission_missing", "Signed in, but ChatGPT plan usage was not authorized. Continue with ChatGPT and grant AI usage permission."); return; }
        if (!account.Welcomed)
        {
            MessageBox.Show(this, "You're using your ChatGPT plan. Eligible requests in CV Tailor use your plan or available credits. You can manage usage and app access in ChatGPT settings.\n\nNext: a tiny connection test; no CV content will be sent.", "You're using your ChatGPT plan", MessageBoxButton.OK, MessageBoxImage.Information);
            connection.MarkWelcomed(account.ClientId);
        }
        await LoadModels(ct);
        await TestModel(ct);
    });
    private async void OnSignIn(object sender, RoutedEventArgs e) => await SignIn();
    private async void OnAddAccount(object sender, RoutedEventArgs e) { Accounts.SelectedItem = null; await SignIn(); }
    private async Task LoadModels(CancellationToken ct)
    {
        if (Account == null) throw new InvalidOperationException("Sign in first.");
        Report("loading_models", "Sign-in verified. Loading models available to your account…");
        var models = await connection.ModelsAsync(Account.ClientId, ct);
        Models.ItemsSource = models; Models.SelectedIndex = models.Count > 0 ? 0 : -1;
        if (models.Count == 0) throw new InvalidOperationException("No available models were returned for this account. Check ChatGPT app access and eligibility.");
        Report("signed_in", "Models loaded. Choose a model and Test connection.");
    }
    private async Task TestModel(CancellationToken ct)
    {
        if (Account == null || Models.SelectedItem is not AiModel model) throw new InvalidOperationException("Load models and select one first.");
        Report("testing", $"Testing {model.Name} with “Reply with exactly OK.” No CV is sent…");
        var reply = await connection.TestAsync(Account.ClientId, model.Id, ct);
        Verified = true;
        Report("connected", $"Connected — {model.Name} completed the AI test. Reply: {reply[..Math.Min(reply.Length, 200)]}");
    }
    private async void OnRefresh(object sender, RoutedEventArgs e) => await Run(LoadModels);
    private async void OnTest(object sender, RoutedEventArgs e) => await Run(TestModel);
    private void OnCancel(object sender, RoutedEventArgs e) => operation?.Cancel();
    private async void OnSignOut(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (Account == null) return;
        var id = Account.ClientId; var revoked = await connection.SignOutAsync(id, ct); LoadAccounts(id);
        Report("signed_out", revoked ? "Signed out. Session revoked; registration retained for future sign-in." : "Signed out locally. Remote revocation was not confirmed; disconnect CV Tailor in ChatGPT settings if needed.");
    });
    private void OnUsage(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://chatgpt.com/settings/usage") { UseShellExecute = true }); }
        catch { Report("failed", "Could not open your browser. Open ChatGPT settings to manage usage."); }
    }
}
