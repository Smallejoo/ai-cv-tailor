using System.Text.Json;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace CvTailor;

internal static class SmokeTests
{
    public static void CreateSample(string path)
    {
        var builder = new PdfDocumentBuilder();
        var normal = builder.AddStandard14Font(Standard14Font.Helvetica);
        var bold = builder.AddStandard14Font(Standard14Font.HelveticaBold);
        var page = builder.AddPage(595, 842);
        page.AddText("ALEX MORGAN", 26, new PdfPoint(45, 780), bold);
        page.AddText("Software Developer | alex@example.com | London", 11, new PdfPoint(45, 753), normal);
        page.AddText("PROFILE", 14, new PdfPoint(250, 700), bold);
        page.AddText("Developer building practical desktop tools and reliable services.", 11, new PdfPoint(45, 675), normal);
        page.AddText("Enjoys turning complex workflows into clear user experiences.", 11, new PdfPoint(45, 659), normal);
        page.AddText("EXPERIENCE", 14, new PdfPoint(45, 600), bold);
        page.AddText("Software Developer - Example Studio | 2022-present", 12, new PdfPoint(45, 573), bold);
        page.AddText("Built internal C# tools and improved document processing.", 11, new PdfPoint(45, 549), normal);
        page.AddText("Worked with designers to simplify everyday editing tasks.", 11, new PdfPoint(45, 533), normal);
        page.AddText("EDUCATION", 14, new PdfPoint(45, 470), bold);
        page.AddText("BSc Computer Science - Example University", 11, new PdfPoint(45, 445), normal);
        page.AddText("SKILLS", 14, new PdfPoint(45, 380), bold);
        page.AddText("C# | .NET | SQL | Git | Testing", 11, new PdfPoint(45, 355), normal);
        var second = builder.AddPage(595, 842);
        second.AddText("PROJECTS", 14, new PdfPoint(45, 770), bold);
        second.AddText("Desktop document editor", 11, new PdfPoint(45, 740), normal);
        second.AddText("Local workflow automation", 11, new PdfPoint(45, 720), normal);
        second.AddText("LANGUAGES", 14, new PdfPoint(350, 770), bold);
        second.AddText("English", 11, new PdfPoint(350, 740), normal);
        second.AddText("French", 11, new PdfPoint(350, 720), normal);
        File.WriteAllBytes(path, builder.Build());
    }

    public static void Run()
    {
        var dir = Path.Combine(Environment.CurrentDirectory, "TestResults"); Directory.CreateDirectory(dir);
        try
        {
            var sample = Path.Combine(dir, "Sample CV.pdf"); CreateSample(sample);
            var cv = PdfImporter.Import(sample);
            void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
            Check(cv.Pages.Count == 2, "Multipage extraction failed");
            Check(cv.Pages[0].Blocks.Any(b => b.Text.Contains("ALEX MORGAN")), "Name missing");
            Check(cv.Pages[0].Blocks.Any(b => b.IsHeading && b.Section == "Profile"), "Profile heading not recognized");
            Check(cv.Pages[0].Blocks.Any(b => !b.IsHeading && b.Section == "Profile"), "Profile body association failed");
            Check(PdfImporter.DetectSection("SELECTED PROJECTS") == "Projects" && PdfImporter.DetectSection("EDUCATION AND TRAINING") == "Education", "Heading aliases failed");
            Check(cv.Pages[1].Blocks.Any(b => b.Section == "Languages" && b.X > 300), "Right column missing");
            Check(!cv.Pages[1].Blocks.Any(b => b.Text.Contains("PROJECTS") && b.Text.Contains("LANGUAGES")), "Columns merged");
            Check(cv.Pages.SelectMany(p => p.Blocks).All(b => b.X >= 0 && b.Y >= 0 && b.FontSize > 0), "Invalid text geometry");
            var block = cv.Pages[0].Blocks[0]; block.Text = "<script>alert('test')</script> & edited"; block.X += 12;
            var json = JsonSerializer.Serialize(cv); var restored = JsonSerializer.Deserialize<CvDocument>(json)!;
            Check(restored.Pages[0].Blocks[0].Text == block.Text && restored.Pages[0].Blocks[0].X == block.X, "Project round trip failed");
            var html = LayoutPreview.Render(cv.Pages[0], block.Id);
            Check(html.Contains("&lt;script&gt;") && !html.Contains("<script>alert"), "Preview must encode imported text");
            var empty = new PdfDocumentBuilder(); empty.AddPage(595, 842); var blankPath = Path.Combine(dir, "Blank.pdf"); File.WriteAllBytes(blankPath, empty.Build());
            Check(PdfImporter.Import(blankPath).Pages[0].Blocks.Count == 0, "Blank-page detection failed");
            var invalid = Path.Combine(dir, "Invalid.pdf"); File.WriteAllText(invalid, "This is not a PDF.");
            var rejected = false; try { PdfImporter.Import(invalid); } catch { rejected = true; }
            Check(rejected, "Invalid PDF was accepted");
            File.WriteAllText(Path.Combine(dir, "results.txt"), "PASS: multipage extraction, heading recognition, body association, column separation, geometry, edited JSON round trip, HTML escaping, blank page, invalid PDF rejection.");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "results.txt"), "FAIL: " + ex); Environment.ExitCode = 1; }
    }
}
