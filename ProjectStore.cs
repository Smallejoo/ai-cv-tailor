using System.Text.Json;

namespace CvTailor;

public static class ProjectStore
{
    public static CvDocument Load(string path)
    {
        var doc = JsonSerializer.Deserialize<CvDocument>(File.ReadAllText(path));
        if (doc == null || doc.Pages == null || doc.Pages.Count == 0 || doc.SourcePath == null ||
            doc.Pages.Any(p => p == null || !Valid(p.Width, 1) || !Valid(p.Height, 1) || p.Blocks == null ||
                p.Blocks.Any(b => b == null || b.Id == null || b.Text == null || b.FontName == null || b.Section == null ||
                    !Valid(b.X) || !Valid(b.Y) || !Valid(b.Width) || !Valid(b.Height) || !Valid(b.FontSize, .01))))
            throw new InvalidDataException("This file is not a valid CV Tailor project.");
        if (doc.OriginalPages != null && (doc.OriginalPages.Count == 0 || doc.OriginalPages.Any(p => p == null || p.Blocks == null || !Valid(p.Width, 1) || !Valid(p.Height, 1) || p.Blocks.Any(b => b == null || b.Text == null || b.Id == null || b.Section == null || b.FontName == null || !Valid(b.X) || !Valid(b.Y) || !Valid(b.Width) || !Valid(b.Height) || !Valid(b.FontSize, .01)))))
            throw new InvalidDataException("Invalid original CV snapshot.");
        foreach (var page in doc.Pages.Concat(doc.OriginalPages ?? []))
        {
            if (page.Lines == null || page.Lines.Any(l => l == null || !Valid(l.X1) || !Valid(l.Y1) || !Valid(l.X2) || !Valid(l.Y2) || !Valid(l.Thickness) || !double.IsFinite(l.DashPhase) || l.Dash == null || l.Dash.Any(d => !Valid(d)) || l.Color == null) ||
                page.Blocks.Any(b => b.Color == null || b.Category == null || b.Runs == null || b.Runs.Any(r => r == null || r.Text == null || r.Color == null)))
                throw new InvalidDataException("Invalid CV styles or decorative rules.");
        }
        doc.JobDescription ??= ""; doc.TailoringNotes ??= "";
        doc.ProfileMaxLines = Math.Clamp(doc.ProfileMaxLines, 3, 5);
        CvBaseline.Ensure(doc);
        return doc;
    }
    private static bool Valid(double n, double min = 0) => double.IsFinite(n) && n >= min && n <= 100000;
    public static void Save(string path, CvDocument document)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(document, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
