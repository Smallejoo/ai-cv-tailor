using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace CvTailor;

public static class SectionLayout
{
    public static List<string> Wrap(string text, double width, double fontSize, bool bold)
    {
        if (width < 20 || fontSize <= 0) throw new InvalidOperationException("This section is too narrow to edit. Correct its text-block widths first.");
        var typeface = new Typeface(new FontFamily("Arial"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        double Measure(string value) => new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, fontSize * 96 / 72, Brushes.Black, 1).WidthIncludingTrailingWhitespace * 72 / 96;
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r", "").Split('\n'))
        {
            var line = "";
            foreach (var word in Regex.Split(paragraph.Trim(), "\\s+").Where(w => w.Length > 0))
            {
                if (Measure(word) > width - 3) throw new InvalidOperationException("A word is too wide for this section. Shorten it or widen the section.");
                var next = line.Length == 0 ? word : line + " " + word;
                if (Measure(next) > width - 3 && line.Length > 0) { lines.Add(line); line = word; }
                else line = next;
            }
            if (line.Length > 0) lines.Add(line);
        }
        return lines;
    }
    public static List<CvPage> Apply(List<CvPage> source, IReadOnlyDictionary<string, string> changes, int profileMaxLines)
    {
        var pages = CvBaseline.CopyPages(source);
        var sections = CvSections.Extract(pages);
        if (changes.Keys.Any(id => sections.All(s => s.Id != id))) throw new InvalidOperationException("The CV structure changed. Generate suggestions again.");
        // Bottom-first replacement keeps each remaining section's anchor valid.
        foreach (var section in sections.Where(s => changes.ContainsKey(s.Id)).OrderByDescending(s => s.PageNumber).ThenByDescending(s => s.Y))
        {
            var text = changes[section.Id].Trim();
            if (text.Length == 0) throw new InvalidOperationException($"{section.Kind} cannot be empty.");
            if (text == section.Text.Trim()) continue;
            var blocks = section.Blocks;
            var bold = blocks.All(b => b.FontName.Contains("Bold", StringComparison.OrdinalIgnoreCase));
            var lines = Wrap(text, section.Width, section.FontSize, bold);
            if (section.Kind == "Profile" && lines.Count > profileMaxLines)
                throw new InvalidOperationException($"Profile takes {lines.Count} lines; your limit is {profileMaxLines}. Shorten the suggestion or choose a larger limit.");
            var page = pages.Single(p => p.Number == section.PageNumber);
            var other = page.Blocks.Except(blocks).ToList();
            bool SameColumn(TextBlock b) => b.X < section.X + section.Width && b.X + b.Width > section.X;
            if (other.Any(b => SameColumn(b) && b.Y < section.Bottom - 1 && b.Y + b.Height > section.Y + 1))
                throw new InvalidOperationException($"{section.Kind} contains interleaved blocks or columns. Correct its section labels before applying.");
            var existingPitch = blocks.OrderBy(b => b.Y).Zip(blocks.OrderBy(b => b.Y).Skip(1), (a, b) => b.Y - a.Y).Where(d => d >= section.FontSize && d <= section.FontSize * 1.8).ToList();
            var pitch = existingPitch.Count > 0 ? existingPitch.Min() : section.FontSize * 1.3;
            var height = Math.Max(section.FontSize * .7, blocks[0].Height);
            var newBottom = section.Y + (lines.Count - 1) * pitch + height;
            var delta = newBottom - section.Bottom;
            // Move subsequent blocks in the same column, retaining their spacing.
            var moved = other.Where(b => SameColumn(b) && b.Y >= section.Bottom - 1).ToList();
            foreach (var rule in page.Lines.Where(l => Math.Min(l.Y1, l.Y2) >= section.Bottom - 1 &&
                (moved.Any(b => b.IsHeading && Math.Abs(l.Y1 - (b.Y + b.Height / 2)) < b.FontSize) ||
                 Math.Max(l.X1, l.X2) > section.X && Math.Min(l.X1, l.X2) < section.X + section.Width)))
            { rule.Y1 += delta; rule.Y2 += delta; }
            foreach (var block in moved) block.Y += delta;
            page.Blocks.RemoveAll(b => blocks.Contains(b));
            for (var i = 0; i < lines.Count; i++)
            {
                var replacement = new TextBlock { Id = i < blocks.Count ? blocks[i].Id : Guid.NewGuid().ToString("N"), Text = lines[i], Section = section.Kind,
                    X = section.X, Y = section.Y + i * pitch, Width = section.Width, Height = height, FontSize = section.FontSize,
                    Color = blocks[0].Color, Category = i == 0 ? section.Category : "", FontName = bold ? "Arial-Bold" : "Arial" };
                if (i == 0 && section.Category.Length > 0 && lines[i].StartsWith(section.Category + ":"))
                    replacement.Runs = [new TextRun { Text = section.Category + ":", Bold = true, Color = replacement.Color }, new TextRun { Text = lines[i][(section.Category.Length + 1)..], Color = replacement.Color }];
                page.Blocks.Add(replacement);
            }
            if (page.Blocks.Any(b => b.Y < 0 || b.Y + b.Height > page.Height - 12))
                throw new InvalidOperationException($"Changes would overflow page {page.Number}. Shorten the selected suggestions; nothing has been applied.");
            page.Blocks = page.Blocks.OrderBy(b => b.Y).ThenBy(b => b.X).ToList();
        }
        return pages;
    }
}
