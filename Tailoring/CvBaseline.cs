using System.Text.Json;

namespace CvTailor;

public static class CvBaseline
{
    public static List<CvPage> CopyPages(List<CvPage> pages) => JsonSerializer.Deserialize<List<CvPage>>(JsonSerializer.Serialize(pages))!;
    public static void Ensure(CvDocument document, string origin = "Existing project at first tailoring")
    {
        if (document.OriginalPages != null) return;
        document.OriginalPages = CopyPages(document.Pages);
        document.BaselineOrigin = origin;
    }
}
