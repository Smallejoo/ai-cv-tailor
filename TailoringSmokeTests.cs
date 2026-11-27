using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CvTailor.Ai;

namespace CvTailor;

internal static class TailoringSmokeTests
{
    public const string SampleJob = "We need a C#/.NET developer to build desktop document editing tools. Experience with SQL, Git, testing and clear user experiences is useful. Collaborate with designers. No extra qualifications should be assumed.";
    public static void Run()
    {
        var dir = Path.Combine(Environment.CurrentDirectory, "TestResults"); Directory.CreateDirectory(dir);
        try
        {
            static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
            static void Reject(Action action, string message) { var failed = false; try { action(); } catch { failed = true; } Check(failed, message); }
            var path = Path.Combine(dir, "Tailoring sample.pdf"); SmokeTests.CreateSample(path);
            var cv = PdfImporter.Import(path); var baseline = JsonSerializer.Serialize(cv.OriginalPages);
            var sections = CvSections.Extract(cv.Pages); var profile = sections.Single(s => s.Kind == "Profile"); var skills = sections.Single(s => s.Kind == "Skills");
            Check(profile.Blocks.Count == 2 && profile.Text.Contains("Enjoys"), "Profile lines not grouped");
            Check(sections.Where(s => s.PageNumber == 2).Select(s => s.Kind).Distinct().Count() == 2, "Two-column sections merged");
            var request = TailoringRequest.Build(cv, [profile, skills], SampleJob, 4, "Keep my voice.");
            Check(!request.Payload.Contains("alex@example.com") && !request.Payload.Contains(cv.SourcePath), "Contact or path leaked into request");
            Check(request.Payload.Contains("Enjoys turning") && request.Payload.Contains("original_text"), "Original voice missing from request");
            var proof = request.EvidenceIds.First();
            string Response(string id, string text, string[] skillIds) => JsonSerializer.Serialize(new { changes = new[] { new { section_id = id, replacement_text = text, selected_skill_ids = skillIds, evidence_ids = new[] { proof }, reason = "Relevant existing experience." } } });
            var changes = request.Parse(Response(profile.Id, "Developer building practical C# desktop tools and reliable services. Enjoys making document workflows clear and easy to use.", []));
            var updated = SectionLayout.Apply(cv.Pages, changes.ToDictionary(c => c.SectionId, c => c.Replacement), 4);
            Check(JsonSerializer.Serialize(cv.OriginalPages) == baseline, "Original baseline mutated");
            Check(!CvSections.Extract(cv.Pages).Single(s => s.Kind == "Profile").Text.Contains("C# desktop"), "Apply mutated source before acceptance");
            Check(CvSections.Extract(updated).Single(s => s.Kind == "Profile").Text.Contains("C# desktop"), "Replacement not applied");
            var parsedSkills = request.Parse(Response(skills.Id, "INVENTED SKILL MUST BE IGNORED", [request.Skills[0].Id]));
            Check(parsedSkills[0].Replacement == request.Skills[0].Text, "Skill names not constrained to source");
            Reject(() => request.Parse(Response(skills.Id, "", ["invented-skill"])), "Invented skill accepted");
            Reject(() => request.Parse(Response("unknown-section", "text", [])), "Unknown section accepted");
            Reject(() => request.Parse("{\"changes\":[{}]}"), "Malformed AI response accepted");
            Reject(() => SectionLayout.Apply(cv.Pages, new Dictionary<string, string> { [profile.Id] = string.Join(" ", Enumerable.Repeat("long profile text", 80)) }, 3), "Profile limit not enforced");
            var crowded = CvBaseline.CopyPages(cv.Pages); crowded[0].Blocks.Add(new TextBlock { Text = "Footer", Section = "Other", X = profile.X, Y = 812, Width = 80, Height = 15, FontSize = 11 });
            var expansion = "Developer building practical desktop tools and reliable services with clear user experiences. Enjoys working with designers on document processing and internal tools. Builds software with C# and SQL and tests changes carefully.";
            Reject(() => SectionLayout.Apply(crowded, new Dictionary<string, string> { [profile.Id] = expansion }, 5), "Page overflow not blocked");
            cv.Pages = updated; cv.JobDescription = SampleJob; ProjectStore.Save(Path.Combine(dir, "Tailored project.json"), cv);
            var restored = ProjectStore.Load(Path.Combine(dir, "Tailored project.json"));
            Check(JsonSerializer.Serialize(restored.OriginalPages) == baseline && restored.JobDescription == SampleJob, "Baseline/job lost during save");
            var again = TailoringRequest.Build(restored, CvSections.Extract(restored.Pages).Where(s => s.Include), SampleJob, 4, "Keep my voice");
            Check(again.Payload.Contains("Enjoys turning complex workflows"), "Repeated tailoring lost original profile");
            var window = new TailorWindow(restored); var job = (TextBox)window.FindName("Job");
            Check(job.Text == SampleJob && window.Prepare().Targets.Count == 2, "Tailoring form did not load saved job/sections");
            var content = (FrameworkElement)window.Content; content.Measure(new Size(1130, 800)); content.Arrange(new Rect(0, 0, 1130, 800)); content.UpdateLayout();
            var visual = new DrawingVisual(); using (var drawing = visual.RenderOpen()) { drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(243, 246, 248)), null, new Rect(0, 0, 1130, 800)); }
            var bitmap = new RenderTargetBitmap(1130, 800, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); bitmap.Render(content);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(Path.Combine(dir, "Tailoring workspace.png"))) encoder.Save(output);
            window.PresentSuggestions(request, changes);
            var suggestedEditor = (TextBox)window.FindName("AfterText"); suggestedEditor.Text = "A shorter, human-reviewed profile.";
            Check(changes[0].Replacement == suggestedEditor.Text, "Review edits did not update the suggestion");
            content.UpdateLayout();
            var reviewBitmap = new RenderTargetBitmap(1130, 800, 96, 96, PixelFormats.Pbgra32); reviewBitmap.Render(visual); reviewBitmap.Render(content);
            var reviewEncoder = new PngBitmapEncoder(); reviewEncoder.Frames.Add(BitmapFrame.Create(reviewBitmap)); using (var output = File.Create(Path.Combine(dir, "Tailoring review.png"))) reviewEncoder.Save(output);
            File.WriteAllText(Path.Combine(dir, "tailoring-results.txt"), "PASS: section grouping, two columns, baseline immutability, contact/path exclusion, original voice in prompts, validated changes, skills allowlist, unknown/malformed response rejection, line limit and page overflow protection, transactional apply, repeat tailoring, JSON save/load, WPF tailoring form and offscreen render.");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "tailoring-results.txt"), "FAIL: " + ex); Environment.ExitCode = 1; }
    }
    public static async Task RunLive()
    {
        var dir = Path.Combine(Environment.CurrentDirectory, "TestResults"); Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "Live fictional CV.pdf"); SmokeTests.CreateSample(path); var cv = PdfImporter.Import(path);
            var request = TailoringRequest.Build(cv, CvSections.Extract(cv.Pages).Where(s => s.Include), SampleJob, 4, "Keep the original specific voice and do not add qualifications.");
            using var ai = new ChatGptConnection(); var state = ai.ReadAccounts(); var account = state.Accounts.Single(a => a.ClientId == state.ActiveClientId);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            var models = await ai.ModelsAsync(account.ClientId, timeout.Token); var model = models.First();
            var response = await ai.GenerateAsync(account.ClientId, model.Id, TailoringRequest.Instructions, request.Payload, timeout.Token);
            File.WriteAllText(Path.Combine(dir, "fictional-ai-suggestions.json"), response);
            var suggestions = request.Parse(response);
            if (suggestions.Count == 0) throw new Exception("AI returned no suggestions for the fictional fixture.");
            cv.Pages = SectionLayout.Apply(cv.Pages, suggestions.ToDictionary(s => s.SectionId, s => s.Replacement), 4);
            ProjectStore.Save(Path.Combine(dir, "Live tailored fictional CV.json"), cv);
            File.WriteAllText(Path.Combine(dir, "tailoring-live-results.txt"), $"PASS: real ChatGPT request using {model.Name}; {suggestions.Count} validated suggestions; application and profile/page fit checks succeeded. Only fictional CV/job data was sent.");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "tailoring-live-results.txt"), "FAIL: " + ex.Message); Environment.ExitCode = 1; }
    }
}
