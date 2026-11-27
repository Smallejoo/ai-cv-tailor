using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace CvTailor;

public static class LayoutPreview
{
    private static string N(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);
    private static string SafeColor(string color) => System.Text.RegularExpressions.Regex.IsMatch(color ?? "", "^#[0-9a-fA-F]{6}$") ? color! : "#000000";
    private static string Family(TextBlock b) => b.FontName.Contains("Times", StringComparison.OrdinalIgnoreCase) ? "Times New Roman" : b.FontName.Contains("Courier", StringComparison.OrdinalIgnoreCase) ? "Courier New" : "Arial";
    private static string Content(TextBlock b)
    {
        if (b.Runs.Count == 0 || string.Concat(b.Runs.Select(r => r.Text)) != b.Text) return WebUtility.HtmlEncode(b.Text);
        return string.Concat(b.Runs.Select(r => $"<span style=\"font-weight:{(r.Bold ? 700 : 400)};font-style:{(r.Italic ? "italic" : "normal")};color:{SafeColor(r.Color)}\">{WebUtility.HtmlEncode(r.Text)}</span>"));
    }
    private static string Style(TextBlock b) => $"font-family:'{Family(b)}';color:{SafeColor(b.Color)};white-space:{(b.WrapText ? "pre-wrap" : "pre")};left:{N(b.X)}pt;top:{N(b.Y - b.FontSize * .12)}pt;width:{N(Math.Max(24, b.Width))}pt;min-height:{N(Math.Max(12, b.Height))}pt;font-size:{N(b.FontSize)}pt;font-weight:{(b.IsHeading || b.FontName.Contains("Bold", StringComparison.OrdinalIgnoreCase) ? 700 : 400)}";
    private static string Decorations(CvPage page)
    {
        var svg = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {N(page.Width)} {N(page.Height)}\" style=\"position:absolute;inset:0;width:100%;height:100%;pointer-events:none\">");
        foreach (var line in page.Lines)
            svg.Append($"<line x1=\"{N(line.X1)}\" y1=\"{N(line.Y1)}\" x2=\"{N(line.X2)}\" y2=\"{N(line.Y2)}\" stroke=\"{SafeColor(line.Color)}\" stroke-width=\"{N(Math.Max(.1, line.Thickness))}\" stroke-dasharray=\"{(line.Dash.Length == 0 ? "none" : string.Join(" ", line.Dash.Select(N)))}\" stroke-dashoffset=\"{N(line.DashPhase)}\"/>");
        return svg.Append("</svg>").ToString();
    }
    public static string RenderForPrint(CvDocument document)
    {
        static string N(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);
        var first = document.Pages[0];
        var html = new StringBuilder($"<!doctype html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\"><style>@page{{size:{N(first.Width)}pt {N(first.Height)}pt;margin:0}}*{{box-sizing:border-box}}body{{margin:0;padding:0;background:white}}.page{{position:relative;break-after:page;overflow:hidden}}.page:last-child{{break-after:auto}}.block{{position:absolute;font-family:Arial,sans-serif;white-space:pre-wrap;line-height:1.15;border:1px solid transparent;color:#243346}}</style></head><body>");
        foreach (var page in document.Pages)
        {
            html.Append($"<div class=\"page\" style=\"width:{N(page.Width)}pt;height:{N(page.Height)}pt\">");
            html.Append(Decorations(page));
            foreach (var b in page.Blocks)
                html.Append($"<div class=\"block\" style=\"{Style(b)}\">{Content(b)}</div>");
            html.Append("</div>");
        }
        return html.Append("</body></html>").ToString();
    }
    public static string Render(CvPage page, string? selectedId)
    {
        static string N(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);
        var html = new StringBuilder("""
            <!doctype html><html><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
            <style>
            *{box-sizing:border-box} body{margin:0;background:#e9eef3;font-family:Segoe UI,sans-serif;padding:24px}
            .note{font:13px Segoe UI;color:#516174;margin:0 auto 18px;max-width:790px;line-height:1.6}
            #page{position:relative;background:white;box-shadow:0 6px 30px #23364c20;margin:auto;transform-origin:top left}
            .block{position:absolute;font-family:Arial,sans-serif;white-space:pre-wrap;overflow:visible;border:1px dashed #a3b9ca;cursor:move;line-height:1.15;user-select:none;color:#243346}
            .block:hover{background:#e9f4ff80;border-color:#2484c6}.selected{outline:2px solid #177f80;background:#dff6f080}
            .heading{border-color:#438c83}.tag{display:none;position:absolute;top:-20px;left:-1px;white-space:nowrap;font:11px Segoe UI;background:#177f80;color:white;padding:2px 6px}
            .selected .tag,.block:hover .tag{display:block}
            </style></head><body><div class="note"><b>Detected layout</b> · Click a block to edit it. Drag to reposition it.<br>Text colors, emphasis and straight rules are retained. Fonts may be substituted; images and complex graphics are not reconstructed. Labels are suggestions.</div>
            """);
        html.Append($"<div id=\"page\" style=\"width:{N(page.Width)}pt;height:{N(page.Height)}pt\">");
        html.Append(Decorations(page));
        foreach (var b in page.Blocks)
        {
            html.Append($"<div class=\"block {(b.IsHeading ? "heading" : "")} {(b.Id == selectedId ? "selected" : "")}\" data-id=\"{WebUtility.HtmlEncode(b.Id)}\" data-offset=\"{N(b.FontSize * .12)}\" style=\"{Style(b)}\"><span class=\"tag\">{WebUtility.HtmlEncode(b.Section)}</span>{Content(b)}</div>");
        }
        html.Append("""
            </div><script>
            const page=document.getElementById('page'); let drag=null;
            document.querySelectorAll('.block').forEach(el=>{
              el.onpointerdown=e=>{if(e.button!==0)return;document.querySelectorAll('.selected').forEach(x=>x.classList.remove('selected'));el.classList.add('selected');
                drag={el,x:e.clientX,y:e.clientY,left:parseFloat(el.style.left),top:parseFloat(el.style.top)};el.setPointerCapture(e.pointerId)};
              el.onpointermove=e=>{if(!drag||drag.el!==el)return;
                el.style.left=Math.max(0,Math.min(page.clientWidth*0.75-el.offsetWidth*0.75,drag.left+(e.clientX-drag.x)*0.75))+'pt';
                el.style.top=Math.max(0,Math.min(page.clientHeight*0.75-el.offsetHeight*0.75,drag.top+(e.clientY-drag.y)*0.75))+'pt'};
              el.onpointerup=e=>{if(!drag)return;drag=null;window.chrome.webview.postMessage({id:el.dataset.id,x:parseFloat(el.style.left),y:parseFloat(el.style.top)+parseFloat(el.dataset.offset)})};
              el.onpointercancel=()=>drag=null;
            });
            </script></body></html>
            """);
        return html.ToString();
    }
}
