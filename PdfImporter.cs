using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;

namespace CvTailor;

public static class PdfImporter
{
    public static readonly string[] Sections = ["Unassigned", "Contact", "Profile", "Experience", "Education", "Skills", "Projects", "Certifications", "Languages", "Other"];

    public static CvDocument Import(string path)
    {
        using var pdf = PdfDocument.Open(path);
        var result = new CvDocument { SourcePath = Path.GetFullPath(path) };
        foreach (var page in pdf.GetPages())
        {
            var target = new CvPage { Number = page.Number, Width = page.Width, Height = page.Height };
            foreach (var pathItem in page.Paths.Where(p => p.IsStroked && !p.IsClipping))
                foreach (var subpath in pathItem)
                    foreach (var segment in subpath.Commands.OfType<PdfSubpath.Line>())
                        target.Lines.Add(new DecorationLine { X1 = segment.From.X, Y1 = page.Height - segment.From.Y,
                            X2 = segment.To.X, Y2 = page.Height - segment.To.Y, Thickness = pathItem.LineWidth,
                            Color = ColorHex(pathItem.StrokeColor), Dash = pathItem.LineDashPattern?.Array.ToArray() ?? [], DashPhase = pathItem.LineDashPattern?.Phase ?? 0 });
            var words = page.GetWords(NearestNeighbourWordExtractor.Instance).ToList();
            var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
            foreach (var block in blocks)
            foreach (var line in block.TextLines)
            {
                var letters = line.Words.SelectMany(w => w.Letters).ToList();
                if (letters.Count == 0) continue;
                var box = line.BoundingBox;
                var text = string.Join(" ", line.Words.Select(w => w.Text));
                var section = DetectSection(text);
                var runs = new List<TextRun>();
                foreach (var word in line.Words)
                {
                    if (runs.Count > 0) runs[^1].Text += " ";
                    foreach (var letter in word.Letters)
                    {
                        var fontName = letter.FontName ?? "Arial";
                        var bold = fontName.Contains("Bold", StringComparison.OrdinalIgnoreCase);
                        var italic = fontName.Contains("Italic", StringComparison.OrdinalIgnoreCase) || fontName.Contains("Oblique", StringComparison.OrdinalIgnoreCase);
                        var color = ColorHex(letter.Color);
                        if (runs.Count == 0 || runs[^1].Bold != bold || runs[^1].Italic != italic || runs[^1].Color != color)
                            runs.Add(new TextRun { Bold = bold, Italic = italic, Color = color });
                        runs[^1].Text += letter.Value;
                    }
                }
                target.Blocks.Add(new TextBlock
                {
                    Text = text, X = box.Left, Y = page.Height - box.Top,
                    Width = box.Width, Height = box.Height,
                    FontSize = letters.Select(l => l.FontSize).Order().ElementAt(letters.Count / 2),
                    FontName = letters.GroupBy(l => l.FontName).OrderByDescending(g => g.Count()).First().Key ?? "Arial",
                    Section = section, IsHeading = section != "Unassigned" && text.Length < 65,
                    Color = ColorHex(letters[0].Color), Runs = runs
                });
            }
            target.Blocks = target.Blocks.OrderBy(b => b.Y).ThenBy(b => b.X).ToList();
            // Associate body blocks with the closest preceding heading in the same column.
            foreach (var block in target.Blocks.Where(b => !b.IsHeading))
            {
                var heading = target.Blocks.Where(h => h.IsHeading && h.Y < block.Y &&
                        (Math.Abs(h.X - block.X) < 65 || (h.X < block.X + block.Width && h.X + h.Width > block.X)))
                    .OrderByDescending(h => h.Y).FirstOrDefault();
                if (heading != null && block.Section == "Unassigned") block.Section = heading.Section;
            }
            foreach (var item in target.Blocks.Where(b => !b.IsHeading))
            {
                item.IsEntryTitle = (item.Section is "Experience" or "Projects") && item.Text.Contains('|') && item.Runs.FirstOrDefault()?.Bold == true && !item.Text.TrimStart().StartsWith('•');
                if (item.Section == "Skills" && item.Text.IndexOf(':') is var colon && colon > 0 && colon < 60)
                    item.Category = item.Text[..colon].Trim();
            }
            result.Pages.Add(target);
        }
        CvBaseline.Ensure(result, "Imported PDF");
        return result;
    }

    private static string ColorHex(IColor? color)
    {
        if (color == null) return "#000000";
        try { var (r, g, b) = color.ToRGBValues(); return $"#{(int)Math.Round(Math.Clamp(r, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(g, 0, 1) * 255):X2}{(int)Math.Round(Math.Clamp(b, 0, 1) * 255):X2}"; }
        catch (NotSupportedException) { return "#000000"; }
    }

    public static string DetectSection(string text)
    {
        var title = text.Trim().TrimEnd(':').ToLowerInvariant();
        return title switch
        {
            "profile" or "summary" or "professional summary" or "about me" or "objective" or "personal profile" => "Profile",
            "experience" or "work experience" or "employment history" or "professional experience" => "Experience",
            "education" or "academic background" or "education and training" or "education & training" => "Education",
            "skills" or "technical skills" or "core competencies" or "key skills" => "Skills",
            "projects" or "personal projects" or "selected projects" => "Projects",
            "certifications" or "certificates" => "Certifications",
            "languages" => "Languages",
            "contact" or "contact details" => "Contact",
            "military service" or "volunteering" or "volunteer experience" or "interests" => "Other",
            _ => "Unassigned"
        };
    }
}
