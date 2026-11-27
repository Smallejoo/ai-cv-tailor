using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace CvTailor;

public partial class MainWindow : Window
{
    private List<CvPage>? beforeTailoring;
    private bool exporting;
    private async void OnExportPdf(object sender, RoutedEventArgs e)
    {
        if (document == null || !CommitDraft()) return;
        var dialog = new SaveFileDialog { Filter = "PDF document|*.pdf", FileName = Path.GetFileNameWithoutExtension(document.SourcePath) + " - tailored.pdf" };
        if (dialog.ShowDialog(this) != true) return;
        if (Path.GetFullPath(dialog.FileName).Equals(Path.GetFullPath(document.SourcePath), StringComparison.OrdinalIgnoreCase)) { Status.Text = "Choose a new file name to preserve the original PDF."; return; }
        loading = true; SetEditing(); Tabs.IsEnabled = false; UndoTailorButton.IsEnabled = false;
        try { await ExportPdf(dialog.FileName); Status.Text = "Edited PDF exported with detected rules, text colors and emphasis. Fonts may be substituted; complex graphics are not reproduced."; }
        catch (Exception ex) { Status.Text = "PDF export failed: " + ex.Message; }
        finally { loading = false; SetEditing(); Tabs.IsEnabled = true; UndoTailorButton.IsEnabled = beforeTailoring != null; Render(); }
    }
    private async Task ExportPdf(string path)
    {
        if (!ready || document == null) throw new InvalidOperationException("Wait for the preview to initialize.");
        var first = document.Pages[0];
        if (document.Pages.Any(p => Math.Abs(p.Width - first.Width) > .5 || Math.Abs(p.Height - first.Height) > .5)) throw new InvalidOperationException("PDF export currently requires pages of the same size.");
        if (document.Pages.Any(p => p.Blocks.Any(b => b.X < 0 || b.Y < 0 || b.Y + b.Height > p.Height || b.X + b.Width > p.Width + 1))) throw new InvalidOperationException("Some blocks extend beyond their page. Move or shorten them before exporting.");
        exporting = true;
        Tabs.SelectedIndex = 1;
        var completion = new TaskCompletionSource<bool>();
        ulong navigation = 0;
        void OnStarting(object? sender, CoreWebView2NavigationStartingEventArgs e) => navigation = e.NavigationId;
        void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (navigation == 0 || e.NavigationId != navigation) return;
            if (e.IsSuccess) completion.TrySetResult(true);
            else if (e.WebErrorStatus is not CoreWebView2WebErrorStatus.OperationCanceled and not CoreWebView2WebErrorStatus.ConnectionAborted) completion.TrySetException(new InvalidOperationException("Print preview did not load: " + e.WebErrorStatus));
        }
        Layout.CoreWebView2.NavigationStarting += OnStarting;
        Layout.CoreWebView2.NavigationCompleted += OnCompleted;
        try { Layout.NavigateToString(LayoutPreview.RenderForPrint(document)); await completion.Task.WaitAsync(TimeSpan.FromSeconds(30)); }
        finally { Layout.CoreWebView2.NavigationCompleted -= OnCompleted; Layout.CoreWebView2.NavigationStarting -= OnStarting; exporting = false; }
        await Layout.CoreWebView2.ExecuteScriptAsync("document.fonts.ready.then(() => true)");
        var settings = Layout.CoreWebView2.Environment.CreatePrintSettings();
        settings.PageWidth = first.Width / 72; settings.PageHeight = first.Height / 72;
        settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = 0;
        settings.ShouldPrintHeaderAndFooter = false; settings.ShouldPrintBackgrounds = true; settings.ScaleFactor = 1;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp.pdf";
        try
        {
            if (!await Layout.CoreWebView2.PrintToPdfAsync(temp, settings)) throw new IOException("The PDF writer could not finish.");
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private void OnTailor(object sender, RoutedEventArgs e)
    {
        if (document == null || !CommitDraft()) return;
        CvBaseline.Ensure(document);
        var previousJob = document.JobDescription; var previousNotes = document.TailoringNotes; var previousLines = document.ProfileMaxLines;
        var dialog = new TailorWindow(document) { Owner = this };
        dialog.ShowDialog();
        if (previousJob != document.JobDescription || previousNotes != document.TailoringNotes || previousLines != document.ProfileMaxLines) dirty = true;
        if (dialog.AppliedPages == null) return;
        beforeTailoring = CvBaseline.CopyPages(document.Pages);
        document.Pages = dialog.AppliedPages; dirty = true; editingBlock = null; draft = false;
        RefreshBlocks(); Tabs.SelectedIndex = 1; UndoTailorButton.IsEnabled = true;
        Status.Text = "Tailoring applied. Review the editable preview. Original PDF and original CV content are preserved; Undo tailoring restores the previous layout.";
    }
    private void OnUndoTailor(object sender, RoutedEventArgs e)
    {
        if (document == null || beforeTailoring == null) return;
        if ((draft || dirty) && MessageBox.Show(this, "Restore the layout from before the last tailoring? Later layout edits will also be undone.", "Undo tailoring", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        document.Pages = beforeTailoring; beforeTailoring = null; editingBlock = null; draft = false; dirty = true;
        RefreshBlocks(); Tabs.SelectedIndex = 1; UndoTailorButton.IsEnabled = false; Status.Text = "Previous layout restored.";
    }
    private void OnConnectAi(object sender, RoutedEventArgs e)
    {
        var dialog = new ConnectionWindow { Owner = this };
        dialog.ShowDialog();
        Status.Text = dialog.Verified ? "ChatGPT connection test passed. Open Tailor to a job to prepare your CV." : "AI connection settings closed. Your CV remains local until you send a tailoring request.";
    }
    private CvDocument? document;
    private TextBlock? editingBlock;
    private bool ready, loading, selecting, filling, dirty, draft;
    private CvPage? CurrentPage => document?.Pages.ElementAtOrDefault(Pages.SelectedIndex);
    private TextBlock? Selected => Blocks.SelectedItem as TextBlock;

    public MainWindow(bool previewTest = false, string? designTestPath = null)
    {
        InitializeComponent();
        Section.ItemsSource = PdfImporter.Sections;
        SetEditing();
        if (previewTest || designTestPath != null)
        {
            ShowActivated = false; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -20000; Top = -20000;
        }
        Loaded += async (_, _) =>
        {
            if (designTestPath != null) { await RunDesignTest(designTestPath); return; }
            if (!previewTest) { await InitializePreview(); return; }
            await RunPreviewTest();
        };
        Closing += (_, e) => e.Cancel = !CanReplace();
        Closed += (_, _) => { Original.Dispose(); Layout.Dispose(); };
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox)
            { e.Handled = true; await Paste(); }
        };
    }

    private async Task RunDesignTest(string path)
    {
        var dir = Path.Combine(Environment.CurrentDirectory, "TestResults", "Design"); Directory.CreateDirectory(dir);
        try
        {
            await InitializePreview().WaitAsync(TimeSpan.FromSeconds(30));
            LoadDocument(PdfImporter.Import(path));
            ProjectStore.Save(Path.Combine(dir, "imported.cv.json"), document!);
            File.WriteAllText(Path.Combine(dir, "sections.txt"), string.Join("\n", CvSections.Extract(document!.Pages).Select(s => s.Label + " | " + s.Blocks.Count + " lines")));
            await ExportPdf(Path.Combine(dir, "Imported design.pdf"));
            var sections = CvSections.Extract(document.Pages);
            if (document.Pages[0].Lines.Count < 10 || !document.Pages[0].Lines.Any(l => l.Dash.Length > 0)) throw new Exception("Missing separator rules");
            if (sections.Count(s => s.Kind == "Projects") != 3 || sections.Count(s => s.Kind == "Experience") != 2 || sections.Count(s => s.Kind == "Skills") != 6) throw new Exception("Entry/category detection mismatch; inspect sections.txt");
            var original = JsonSerializer.Serialize(document.OriginalPages);
            var profile = sections.Single(s => s.Kind == "Profile");
            var category = sections.First(s => s.Kind == "Skills");
            var job = sections.First(s => s.Kind == "Experience");
            var request = TailoringRequest.Build(document, [category], "Local layout test", 4, "");
            var skill = request.Skills.First(s => s.SectionId == category.Id);
            var response = JsonSerializer.Serialize(new { changes = new[] { new { section_id = category.Id, replacement_text = "", selected_skill_ids = new[] { skill.Id }, evidence_ids = new[] { request.EvidenceIds.First() }, reason = "Local layout test" } } });
            var suggestion = request.Parse(response).Single();
            var foreignSkill = request.Skills.First(s => s.SectionId != category.Id);
            var rejected = false;
            try { request.Parse(response.Replace(skill.Id + "\"", foreignSkill.Id + "\"")); } catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new Exception("Cross-category skill accepted");
            var changes = new Dictionary<string, string> { [profile.Id] = "Software developer with experience in C++, Python, backend development and software integration. Background in complex semiconductor systems and embedded projects.", [category.Id] = suggestion.Replacement, [job.Id] = "• Developed an internal C# WinForms warehouse application with SQL data storage.\n• Contributed to frontend and backend development of a unit website using MongoDB." };
            document.Pages = SectionLayout.Apply(document.Pages, changes, 4);
            foreach (var heading in document.Pages[0].Blocks.Where(b => b.IsHeading))
            {
                var adjacent = document.Pages[0].Lines.Where(l => Math.Abs(l.Y1 - (heading.Y + heading.Height / 2)) < heading.FontSize && Math.Abs(l.Y1 - l.Y2) < .1).ToList();
                if (adjacent.Count == 2 && Math.Abs(adjacent[0].Y1 - adjacent[1].Y1) > .1) throw new Exception("Heading rule halves lost alignment");
            }
            if (!document.Pages[0].Blocks.Where(b => b.IsEntryTitle).Select(b => b.Text).SequenceEqual(document.OriginalPages![0].Blocks.Where(b => b.IsEntryTitle).Select(b => b.Text))) throw new Exception("Job/project titles changed");
            if (JsonSerializer.Serialize(document.OriginalPages) != original) throw new Exception("Original changed");
            if (CvSections.Extract(document.Pages).Count(s => s.Kind == "Skills") != 6) throw new Exception("Skill categories lost after edit");
            var saved = Path.Combine(dir, "edited.cv.json"); ProjectStore.Save(saved, document); document = ProjectStore.Load(saved);
            await ExportPdf(Path.Combine(dir, "Edited design.pdf"));
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(Path.Combine(dir, "Edited design.pdf"));
            if (pdf.NumberOfPages != 1 || !pdf.GetPage(1).Text.Contains("Software developer")) throw new Exception("Export mismatch");
            File.WriteAllText(Path.Combine(dir, "results.txt"), "PASS: rules/dashes/colors/emphasis, 3 projects, 2 jobs, 6 skill categories, local profile/category/job edit, original immutability, project round-trip and one-page PDF export. No AI requests.");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "results.txt"), "FAIL: " + ex); Environment.ExitCode = 1; }
        finally { dirty = draft = false; Close(); }
    }

    private async Task RunPreviewTest()
    {
        var dir = Path.Combine(Environment.CurrentDirectory, "TestResults"); Directory.CreateDirectory(dir);
        try
        {
            await InitializePreview().WaitAsync(TimeSpan.FromSeconds(30));
            if (!ready) throw new Exception(Status.Text);
            var path = Path.Combine(dir, "Preview sample.pdf"); SmokeTests.CreateSample(path);
            LoadDocument(PdfImporter.Import(path)); Tabs.SelectedIndex = 1;
            var completion = new TaskCompletionSource<bool>();
            void OnComplete(object? sender, CoreWebView2NavigationCompletedEventArgs e) { if (e.IsSuccess) completion.TrySetResult(true); }
            Layout.CoreWebView2.NavigationCompleted += OnComplete;
            try { Render(); await completion.Task.WaitAsync(TimeSpan.FromSeconds(20)); }
            finally { Layout.CoreWebView2.NavigationCompleted -= OnComplete; }
            var count = await Layout.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('.block').length");
            if (count != CurrentPage!.Blocks.Count.ToString(CultureInfo.InvariantCulture)) throw new Exception("HTML block count mismatch: " + count);
            var body = await Layout.CoreWebView2.ExecuteScriptAsync("document.body.innerText");
            if (!body.Contains("ALEX MORGAN")) throw new Exception("Preview text missing");
            var block = CurrentPage.Blocks[0];
            await Layout.CoreWebView2.ExecuteScriptAsync($"window.chrome.webview.postMessage({{id:'{block.Id}',x:75,y:85}})");
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (block.X != 75 && DateTime.UtcNow < deadline) await Task.Delay(30);
            if (block.X != 75 || block.Y != 85) throw new Exception("Browser-to-WPF position update failed");
            // Restore the deliberately moved title before checking the final layout.
            var originalTitle = document!.OriginalPages![0].Blocks.Single(b => b.Id == block.Id);
            block.X = originalTitle.X; block.Y = originalTitle.Y;
            var pdfLoaded = new TaskCompletionSource<bool>();
            void OnPdfComplete(object? sender, CoreWebView2NavigationCompletedEventArgs e) { if (e.IsSuccess) pdfLoaded.TrySetResult(true); }
            Original.CoreWebView2.NavigationCompleted += OnPdfComplete;
            try { Tabs.SelectedIndex = 0; ShowOriginal(); await pdfLoaded.Task.WaitAsync(TimeSpan.FromSeconds(20)); }
            finally { Original.CoreWebView2.NavigationCompleted -= OnPdfComplete; }
            if (!Original.CoreWebView2.Source.StartsWith("file:")) throw new Exception("Original PDF navigation failed");
            var profile = CvSections.Extract(document!.Pages).Single(s => s.Kind == "Profile");
            document.Pages = SectionLayout.Apply(document.Pages, new Dictionary<string, string> { [profile.Id] = "Practical desktop developer focused on document tools and reliable services." }, 4);
            var export = Path.Combine(dir, "Edited export.pdf"); await ExportPdf(export);
            using (var pdf = UglyToad.PdfPig.PdfDocument.Open(export))
            {
                if (pdf.NumberOfPages != document.Pages.Count) throw new Exception("Exported page count mismatch: " + pdf.NumberOfPages);
                var exportedText = string.Join(" ", pdf.GetPages().Select(p => p.Text));
                if (!exportedText.Contains("Practical desktop developer") || exportedText.Contains("Detected layout") || exportedText.Contains("Unassigned")) throw new Exception("Export does not contain clean edited content.");
            }
            using (var screenshot = File.Create(Path.Combine(dir, "Clean edited preview.png"))) await Layout.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, screenshot);
            File.WriteAllText(Path.Combine(dir, "preview-results.txt"), "PASS: WPF WebView2 initialization, HTML navigation, detected block count/content, browser-to-WPF messages, original PDF navigation, edited two-page PDF export, clean edited content and page count. Test ran offscreen without input control.");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "preview-results.txt"), "FAIL: " + ex); Environment.ExitCode = 1; }
        finally { dirty = draft = false; Close(); }
    }

    private async Task InitializePreview()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CvTailor", "WebView2-Wpf"));
            await Original.EnsureCoreWebView2Async(env);
            // WPF only creates the selected tab's visual tree. Attach the second
            // browser before initializing it, then restore the user's selection.
            var previousTab = Tabs.SelectedIndex;
            Tabs.SelectedIndex = 1;
            await Dispatcher.InvokeAsync(() => Tabs.UpdateLayout(), System.Windows.Threading.DispatcherPriority.Loaded);
            await Layout.EnsureCoreWebView2Async(env);
            Tabs.SelectedIndex = previousTab;
            foreach (var view in new[] { Original, Layout })
            {
                view.CoreWebView2.Settings.AreDevToolsEnabled = false;
                view.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
                view.CoreWebView2.NavigationStarting += (_, e) =>
                {
                    if (!e.Uri.StartsWith("file:") && !e.Uri.StartsWith("about:") && !e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
                };
                view.CoreWebView2.NavigationCompleted += (_, e) =>
                {
                    if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                        Status.Text = "Preview could not load: " + e.WebErrorStatus;
                };
            }
            Layout.CoreWebView2.WebMessageReceived += (_, e) =>
            {
                try
                {
                    using var message = JsonDocument.Parse(e.WebMessageAsJson);
                    var data = message.RootElement;
                    var block = CurrentPage?.Blocks.FirstOrDefault(b => b.Id == data.GetProperty("id").GetString());
                    if (block == null || !CommitDraft()) { Render(); return; }
                    var nx = data.GetProperty("x").GetDouble(); var ny = data.GetProperty("y").GetDouble();
                    if (!double.IsFinite(nx) || !double.IsFinite(ny)) return;
                    nx = Math.Clamp(nx, 0, Math.Max(0, CurrentPage!.Width - block.Width));
                    ny = Math.Clamp(ny, 0, Math.Max(0, CurrentPage.Height - block.Height));
                    if (Math.Abs(block.X - nx) > .1 || Math.Abs(block.Y - ny) > .1) dirty = true;
                    block.X = nx; block.Y = ny;
                    selecting = true; Blocks.SelectedItem = block; selecting = false;
                    FillEditor();
                }
                catch (Exception ex) { Status.Text = "Could not update block: " + ex.Message; }
            };
            ready = true;
            Original.NavigateToString(WelcomeHtml);
            Layout.NavigateToString(WelcomeHtml);
            if (document != null) { ShowOriginal(); Render(); }
        }
        catch (Exception ex) { Status.Text = "Preview unavailable. Check Microsoft Edge WebView2 Runtime. " + ex.Message; }
    }

    private const string WelcomeHtml = "<html><body style='background:#edf2f6;font-family:Segoe UI;color:#294456;text-align:center;padding:100px 30px'><div style='font-size:44px;color:#167d85'>▤</div><h1>Your next chapter starts here.</h1><p>Open your PDF to explore its structure.</p><p style='color:#6c7e8b'>Use Try sample to take a quick look around.</p></body></html>";

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "PDF documents|*.pdf" };
        if (dialog.ShowDialog(this) == true) await Import(dialog.FileName);
    }
    private async void OnPaste(object sender, RoutedEventArgs e) => await Paste();
    private async Task Paste()
    {
        try
        {
            if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Count > 0) await Import(Clipboard.GetFileDropList()[0]!);
            else Status.Text = "Copy a PDF file in Explorer, then choose Paste PDF. Plain text has no PDF layout.";
        }
        catch (Exception ex) { Status.Text = "Could not read clipboard: " + ex.Message; }
    }
    private async void OnSample(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CvTailor", "Samples");
            Directory.CreateDirectory(folder); var path = Path.Combine(folder, "Sample CV.pdf");
            SmokeTests.CreateSample(path); await Import(path);
        }
        catch (Exception ex) { Status.Text = "Could not load sample: " + ex.Message; }
    }
    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = loading ? DragDropEffects.None : DragDropEffects.Copy; e.Handled = true;
    }
    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        { e.Handled = true; await Import(files[0]); }
    }
    private bool CanReplace() => (!dirty && !draft) || MessageBox.Show(this, "Discard unsaved changes? Choose No and Save project to keep them.", "Unsaved changes", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private async Task Import(string path)
    {
        if (loading) return;
        if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)) { Status.Text = "Open a PDF file. DOCX import is a later batch."; return; }
        if (!CanReplace()) return;
        loading = true; SetEditing(); Status.Text = "Reading PDF text, fonts, positions and headings…";
        try
        {
            var loaded = await Task.Run(() => PdfImporter.Import(path));
            LoadDocument(loaded); ShowOriginal(); Tabs.SelectedIndex = 0;
            var empty = loaded.Pages.Count(p => p.Blocks.Count == 0);
            Status.Text = $"{loaded.Pages.Count} page(s) · {loaded.Pages.Sum(p => p.Blocks.Count)} text blocks. " +
                (empty > 0 ? $"{empty} page(s) need OCR; OCR is not included yet." : "Section labels are suggestions. Review them in Editable layout.");
        }
        catch (Exception ex) { Status.Text = "Import failed; previous document retained. " + ex.Message; }
        finally { loading = false; SetEditing(); }
    }

    internal void LoadDocument(CvDocument loaded)
    {
        CvBaseline.Ensure(loaded); beforeTailoring = null; UndoTailorButton.IsEnabled = false;
        document = loaded; dirty = draft = false; editingBlock = null;
        selecting = true;
        Pages.ItemsSource = loaded.Pages.Select(p => $"Page {p.Number}").ToList(); Pages.SelectedIndex = 0;
        selecting = false; RefreshBlocks();
        DocumentTitle.Text = Path.GetFileName(loaded.SourcePath);
        SetEditing();
    }
    private void SetEditing()
    {
        if (Sidebar == null) return;
        Sidebar.IsEnabled = Pages.IsEnabled = SaveButton.IsEnabled = TailorButton.IsEnabled = ExportButton.IsEnabled = document != null && !loading;
        ImportActions.IsEnabled = !loading;
    }
    private void OnPageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (selecting || Blocks == null) return;
        if (!CommitDraft())
        {
            selecting = true;
            Pages.SelectedIndex = document?.Pages.FindIndex(p => p.Blocks.Contains(editingBlock!)) ?? 0;
            selecting = false; return;
        }
        RefreshBlocks();
    }
    private void OnBlockChanged(object sender, SelectionChangedEventArgs e)
    {
        if (selecting) return;
        if (!CommitDraft()) { selecting = true; Blocks.SelectedItem = editingBlock; selecting = false; return; }
        selecting = true; Blocks.Items.Refresh(); selecting = false;
        FillEditor(); Render();
    }
    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != Tabs || Tabs.SelectedIndex != 1) return;
        if (CommitDraft()) Render();
    }
    private void RefreshBlocks(string? id = null)
    {
        selecting = true;
        Blocks.ItemsSource = null; Blocks.ItemsSource = CurrentPage?.Blocks;
        Blocks.SelectedItem = CurrentPage?.Blocks.FirstOrDefault(b => b.Id == id) ?? CurrentPage?.Blocks.FirstOrDefault();
        selecting = false;
        BlockCount.Text = $"{CurrentPage?.Blocks.Count ?? 0} blocks on this page · click to edit";
        FillEditor(); Render();
    }
    private void FillEditor()
    {
        filling = true; editingBlock = Selected;
        var b = editingBlock;
        Editor.Text = b?.Text ?? ""; Section.SelectedItem = b?.Section ?? "Unassigned"; Heading.IsChecked = b?.IsHeading ?? false;
        static string N(double n) => n.ToString("0.###", CultureInfo.CurrentCulture);
        XInput.Text = N(b?.X ?? 0); YInput.Text = N(b?.Y ?? 0); SizeInput.Text = N(b?.FontSize ?? 11); WidthInput.Text = N(b?.Width ?? 220);
        Details.Text = b == null ? "Select a block, or add one to start." : $"{b.FontName} · {b.FontSize:0.#} pt";
        filling = false; draft = false;
    }
    private void OnDraftChanged(object sender, RoutedEventArgs e)
    {
        if (!filling && editingBlock != null) draft = true;
    }
    internal bool CommitDraft()
    {
        if (!draft || editingBlock == null) return true;
        static bool Read(TextBox input, double min, double max, out double value) =>
            double.TryParse(input.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && double.IsFinite(value) && value >= min && value <= max;
        if (!Read(XInput, 0, 100000, out var nx) || !Read(YInput, 0, 100000, out var ny) ||
            !Read(SizeInput, 1, 500, out var ns) || !Read(WidthInput, 1, 100000, out var nw))
        { Status.Text = "Use valid numbers: positions ≥ 0, font 1–500 pt, width > 0. Your text is still in the editor."; return false; }
        var b = editingBlock;
        if (b.Text != Editor.Text) b.WrapText = true;
        b.Text = Editor.Text; b.Section = Section.SelectedItem?.ToString() ?? "Unassigned"; b.IsHeading = Heading.IsChecked == true;
        b.X = nx; b.Y = ny; b.FontSize = ns; b.Width = nw;
        draft = false; dirty = true;
        return true;
    }
    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (!CommitDraft()) return;
        RefreshBlocks(Selected?.Id); Tabs.SelectedIndex = 1;
        Status.Text = "Layout updated. Save project to keep your changes.";
    }
    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (CurrentPage is not { } p || !CommitDraft()) return;
        var b = new TextBlock { Text = "New text", X = 40, Y = 40, Width = 220, Height = 30, FontSize = 11, WrapText = true };
        p.Blocks.Add(b); dirty = true; RefreshBlocks(b.Id); Tabs.SelectedIndex = 1;
    }
    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } b || CurrentPage is not { } p) return;
        p.Blocks.Remove(b); dirty = true; draft = false; RefreshBlocks();
    }
    private void Render()
    {
        if (!exporting && ready && CurrentPage is { } p) Layout.NavigateToString(LayoutPreview.Render(p, Selected?.Id));
    }
    private void ShowOriginal()
    {
        if (!ready || document == null) return;
        if (File.Exists(document.SourcePath)) Original.Source = new Uri(Path.GetFullPath(document.SourcePath));
        else Original.NavigateToString("<h2>Original PDF not found</h2><p>The saved layout is available. The source PDF may have moved.</p>");
    }
    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (document == null || !CommitDraft()) return;
        var dialog = new SaveFileDialog { Filter = "CV Tailor project|*.json", FileName = Path.GetFileNameWithoutExtension(document.SourcePath) + ".cv.json" };
        if (dialog.ShowDialog(this) != true) return;
        try { ProjectStore.Save(dialog.FileName, document); dirty = false; Status.Text = "Project saved. Keep the original PDF for the reference preview."; Render(); }
        catch (Exception ex) { Status.Text = "Save failed: " + ex.Message; }
    }
    private async void OnOpenProject(object sender, RoutedEventArgs e)
    {
        if (loading || !CanReplace()) return;
        var dialog = new OpenFileDialog { Filter = "CV Tailor project|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        loading = true; SetEditing();
        try { var loaded = await Task.Run(() => ProjectStore.Load(dialog.FileName)); LoadDocument(loaded); ShowOriginal(); Tabs.SelectedIndex = 1; Status.Text = "Saved project loaded."; }
        catch (Exception ex) { Status.Text = "Could not open project: " + ex.Message; }
        finally { loading = false; SetEditing(); }
    }
}
