namespace CvTailor;

public sealed class CvDocument
{
    public string SourcePath { get; set; } = "";
    public List<CvPage> Pages { get; set; } = [];
    public List<CvPage>? OriginalPages { get; set; }
    public string BaselineOrigin { get; set; } = "";
    public string JobDescription { get; set; } = "";
    public int ProfileMaxLines { get; set; } = 4;
    public string TailoringNotes { get; set; } = "Keep my original voice and distinctive experience. Use natural, specific language.";
}

public sealed class CvPage
{
    public int Number { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public List<TextBlock> Blocks { get; set; } = [];
    public List<DecorationLine> Lines { get; set; } = [];
}

public sealed class DecorationLine
{
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public double Thickness { get; set; } = .5;
    public string Color { get; set; } = "#000000";
    public double[] Dash { get; set; } = [];
    public double DashPhase { get; set; }
}

public sealed class TextRun
{
    public string Text { get; set; } = "";
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public string Color { get; set; } = "#000000";
}

public sealed class TextBlock
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    public string Section { get; set; } = "Unassigned";
    public bool IsHeading { get; set; }
    public bool WrapText { get; set; }
    public string Color { get; set; } = "#243346";
    public List<TextRun> Runs { get; set; } = [];
    public bool IsEntryTitle { get; set; }
    public string Category { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double FontSize { get; set; }
    public string FontName { get; set; } = "Arial";
    public override string ToString() => $"{(IsHeading ? "H" : "T")}  {Text.Replace('\n', ' ')}";
}
