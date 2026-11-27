using System.Text.RegularExpressions;

namespace CvTailor;

public sealed class CvSection
{
    public string Id { get; init; } = "";
    public int PageNumber { get; init; }
    public string Kind { get; init; } = "";
    public string Title { get; init; } = "";
    public string Category => Blocks[0].Category;
    public string Label => Kind + (Title.Length > 0 ? " · " + Title : Category.Length > 0 ? " · " + Category : "");
    public List<TextBlock> Blocks { get; init; } = [];
    public string Text => string.Join("\n", Blocks.OrderBy(b => b.Y).ThenBy(b => b.X).Select(b => b.Text));
    public double X => Blocks.Min(b => b.X);
    public double Y => Blocks.Min(b => b.Y);
    public double Width => Blocks.Max(b => b.X + b.Width) - X;
    public double Bottom => Blocks.Max(b => b.Y + b.Height);
    public double FontSize => Blocks.Select(b => b.FontSize).Order().ElementAt(Blocks.Count / 2);
    public bool Include { get; set; }
    public override string ToString() => $"{Kind} · page {PageNumber}";
}

public sealed record SkillChoice(string Id, string Text, string SectionId = "");

public static class CvSections
{
    public static readonly string[] ContentKinds = ["Profile", "Skills", "Experience", "Education", "Projects", "Certifications", "Languages"];
    public static List<CvSection> Extract(List<CvPage> pages)
    {
        var result = new List<CvSection>();
        foreach (var page in pages)
        {
            var groups = new Dictionary<string, List<TextBlock>>();
            foreach (var block in page.Blocks.Where(b => !b.IsHeading && !b.IsEntryTitle && ContentKinds.Contains(b.Section) && !string.IsNullOrWhiteSpace(b.Text)).OrderBy(b => b.Y).ThenBy(b => b.X))
            {
                var heading = page.Blocks.Where(h => h.IsHeading && h.Section == block.Section && h.Y <= block.Y &&
                    (Math.Abs(h.X - block.X) < 65 || h.X < block.X + block.Width && h.X + h.Width > block.X))
                    .OrderByDescending(h => h.Y).FirstOrDefault();
                var entry = page.Blocks.Where(b => b.IsEntryTitle && b.Section == block.Section && b.Y <= block.Y && Math.Abs(b.X - block.X) < 65 && (heading == null || b.Y > heading.Y)).OrderByDescending(b => b.Y).FirstOrDefault();
                var category = block.Section == "Skills" ? page.Blocks.Where(b => b.Section == "Skills" && b.Category.Length > 0 && b.Y <= block.Y && Math.Abs(b.X - block.X) < 65 && (heading == null || b.Y > heading.Y)).OrderByDescending(b => b.Y).FirstOrDefault() : null;
                var id = $"p{page.Number}:{block.Section}:{entry?.Id ?? category?.Id ?? heading?.Id ?? "manual"}";
                if (!groups.TryGetValue(id, out var group)) groups[id] = group = [];
                group.Add(block);
            }
            foreach (var (id, blocks) in groups)
                result.Add(new CvSection { Id = id, PageNumber = page.Number, Kind = blocks[0].Section, Blocks = blocks,
                    Title = page.Blocks.FirstOrDefault(b => b.IsEntryTitle && id.EndsWith(":" + b.Id))?.Text ?? "", Include = blocks[0].Section is "Profile" or "Skills" });
        }
        return result;
    }
    public static List<SkillChoice> Skills(CvDocument document)
    {
        CvBaseline.Ensure(document);
        return OriginalSections(document).Where(s => s.Kind == "Skills")
            .SelectMany(s => Regex.Split(s.Text.Contains(':') ? s.Text[(s.Text.IndexOf(':') + 1)..] : s.Text, "[,;|•\\n]")
                .Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Select(t => (Text: t, SectionId: s.Id)))
            .Select((item, i) => new SkillChoice($"skill-{i + 1}", item.Text, item.SectionId)).ToList();
    }
    public static List<CvSection> OriginalSections(CvDocument document)
    {
        CvBaseline.Ensure(document);
        var original = CvBaseline.CopyPages(document.OriginalPages!);
        var current = document.Pages.SelectMany(p => p.Blocks).GroupBy(b => b.Id).ToDictionary(g => g.Key, g => g.First());
        // Reuse corrected labels for original text without changing the baseline content.
        foreach (var b in original.SelectMany(p => p.Blocks))
            if (current.TryGetValue(b.Id, out var corrected) && b.Section == "Unassigned") { b.Section = corrected.Section; b.IsHeading = corrected.IsHeading; }
        return Extract(original);
    }
}
