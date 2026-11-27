using System.Windows;
using System.Windows.Controls;
using CvTailor.Ai;

namespace CvTailor;

public partial class TailorWindow : Window
{
    private readonly CvDocument document;
    private readonly ChatGptConnection ai = new();
    private CancellationTokenSource? operation;
    private TailoringRequest? request;
    private List<TailoringSuggestion> suggestions = [];
    private TailoringSuggestion? selected;
    private bool filling;
    public List<CvPage>? AppliedPages { get; private set; }
    public TailorWindow(CvDocument document)
    {
        this.document = document; CvBaseline.Ensure(document); InitializeComponent();
        Sections.ItemsSource = CvSections.Extract(document.Pages);
        Sections.SelectedIndex = Sections.Items.Count > 0 ? 0 : -1;
        LineLimit.ItemsSource = new[] { 3, 4, 5 }; LineLimit.SelectedItem = Math.Clamp(document.ProfileMaxLines, 3, 5);
        Job.Text = document.JobDescription; Preferences.Text = document.TailoringNotes;
        BaselineLabel.Text = $"Original preserved · {document.BaselineOrigin}. Review suggestions before applying.";
        Loaded += (_, _) => LoadAccounts();
        Closing += (_, _) => { operation?.Cancel(); SaveInputs(); };
        Closed += (_, _) => { if (operation == null) ai.Dispose(); };
    }
    private void SaveInputs()
    {
        document.JobDescription = Job.Text; document.TailoringNotes = Preferences.Text;
        document.ProfileMaxLines = LineLimit.SelectedItem is int n ? n : 4;
    }
    private void LoadAccounts()
    {
        try
        {
            var state = ai.ReadAccounts(); Accounts.ItemsSource = state.Accounts;
            Accounts.SelectedItem = state.Accounts.FirstOrDefault(a => a.ClientId == state.ActiveClientId);
            TailorStatus.Text = Accounts.SelectedItem == null ? "Connect your ChatGPT account using Connection settings." : "Account ready. Load models, paste a job description, and select sections.";
        }
        catch (Exception ex) { TailorStatus.Text = ex.Message; }
    }
    private void OnConnect(object sender, RoutedEventArgs e) { new ConnectionWindow { Owner = this }.ShowDialog(); LoadAccounts(); }
    private void OnAccountChanged(object sender, SelectionChangedEventArgs e) { if (Models != null) Models.ItemsSource = null; }
    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (operation != null) return;
        operation = new CancellationTokenSource(TimeSpan.FromMinutes(4)); SetBusy(true);
        try { await action(operation.Token); }
        catch (OperationCanceledException) { TailorStatus.Text = "Request cancelled or timed out. Your CV has not changed."; }
        catch (Exception ex) { TailorStatus.Text = "Nothing applied. " + ex.Message; }
        finally { operation.Dispose(); operation = null; SetBusy(false); if (!IsVisible) ai.Dispose(); }
    }
    private void SetBusy(bool busy)
    {
        Accounts.IsEnabled = Models.IsEnabled = ConnectButton.IsEnabled = LoadModelsButton.IsEnabled = PreviewButton.IsEnabled = GenerateButton.IsEnabled = !busy;
        Steps.IsEnabled = !busy; CancelButton.IsEnabled = busy; ApplyButton.IsEnabled = !busy && suggestions.Count > 0;
    }
    private async void OnLoadModels(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (Accounts.SelectedItem is not ChatGptAccount account) throw new InvalidOperationException("Choose a connected account first.");
        TailorStatus.Text = "Loading your available models…";
        var models = await ai.ModelsAsync(account.ClientId, ct); Models.ItemsSource = models; Models.SelectedIndex = models.Count > 0 ? 0 : -1;
        TailorStatus.Text = models.Count > 0 ? "Models loaded. Tailor my CV sends the job and relevant CV sections to ChatGPT." : "No models available for this account.";
    });
    internal TailoringRequest Prepare()
    {
        Sections.CommitEdit(); Sections.CommitEdit(DataGridEditingUnit.Row, true); SaveInputs();
        var prepared = TailoringRequest.Build(document, ((IEnumerable<CvSection>)Sections.ItemsSource).Where(s => s.Include), Job.Text, document.ProfileMaxLines, Preferences.Text);
        RequestText.Text = TailoringRequest.Instructions + "\n\n" + prepared.Payload;
        return prepared;
    }
    private void OnPreview(object sender, RoutedEventArgs e)
    {
        try { Prepare(); Steps.SelectedIndex = 1; TailorStatus.Text = "Request prepared locally. Nothing has been sent yet."; }
        catch (Exception ex) { TailorStatus.Text = ex.Message; }
    }
    private async void OnGenerate(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (Accounts.SelectedItem is not ChatGptAccount account || Models.SelectedItem is not AiModel model) throw new InvalidOperationException("Choose an account and load/select a model first.");
        request = Prepare(); suggestions = []; Suggestions.ItemsSource = null; selected = null; BeforeText.Clear(); AfterText.Clear();
        TailorStatus.Text = "Tailoring selected sections with ChatGPT. Your original CV remains unchanged…";
        var response = await ai.GenerateAsync(account.ClientId, model.Id, TailoringRequest.Instructions, request.Payload, ct);
        PresentSuggestions(request, request.Parse(response));
        TailorStatus.Text = suggestions.Count == 0 ? "The AI suggested no changes. Your CV is unchanged." : $"{suggestions.Count} suggestions ready. Review the claims, edit wording, then Apply selected & preview.";
    });
    internal void PresentSuggestions(TailoringRequest prepared, List<TailoringSuggestion> proposed)
    {
        request = prepared; suggestions = proposed; Suggestions.ItemsSource = suggestions; Suggestions.SelectedIndex = suggestions.Count > 0 ? 0 : -1;
        Steps.SelectedIndex = 2; ApplyButton.IsEnabled = operation == null && suggestions.Count > 0;
    }
    private void OnSectionSelected(object sender, SelectionChangedEventArgs e) { if (SectionText != null) SectionText.Text = (Sections.SelectedItem as CvSection)?.Text ?? ""; }
    private void OnSuggestionSelected(object sender, SelectionChangedEventArgs e)
    {
        if (AfterText == null) return;
        selected = Suggestions.SelectedItem as TailoringSuggestion; filling = true;
        BeforeText.Text = selected?.Before ?? ""; AfterText.Text = selected?.Replacement ?? ""; AfterText.IsReadOnly = selected?.CanEdit != true;
        filling = false; ShowFit();
    }
    private void OnSuggestionTextChanged(object sender, TextChangedEventArgs e)
    {
        if (filling || selected == null) return;
        selected.Replacement = AfterText.Text; ShowFit();
    }
    private void ShowFit()
    {
        if (selected == null || request == null) { FitStatus.Text = ""; return; }
        try
        {
            var section = request.Targets.Single(s => s.Id == selected.SectionId);
            var lines = SectionLayout.Wrap(selected.Replacement, section.Width, section.FontSize, section.Blocks.All(b => b.FontName.Contains("Bold", StringComparison.OrdinalIgnoreCase))).Count;
            FitStatus.Text = $"{lines} rendered line(s)" + (section.Kind == "Profile" ? $" · limit {request.MaxProfileLines}" : "") + " · " + selected.Reason;
        }
        catch (Exception ex) { FitStatus.Text = ex.Message; }
    }
    private void OnApply(object sender, RoutedEventArgs e)
    {
        try
        {
            if (request == null) return;
            Suggestions.CommitEdit(); Suggestions.CommitEdit(DataGridEditingUnit.Row, true);
            var changes = suggestions.Where(s => s.Accept).ToDictionary(s => s.SectionId, s => s.Replacement);
            if (changes.Count == 0) throw new InvalidOperationException("Select at least one suggestion to apply.");
            AppliedPages = SectionLayout.Apply(document.Pages, changes, request.MaxProfileLines);
            DialogResult = true;
        }
        catch (Exception ex) { TailorStatus.Text = ex.Message; }
    }
    private void OnCancel(object sender, RoutedEventArgs e) => operation?.Cancel();
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
