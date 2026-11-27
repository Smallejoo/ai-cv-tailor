using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CvTailor;

internal static class WpfSmokeTests
{
    public static void Run()
    {
        var dir = Path.Combine(Environment.CurrentDirectory, "TestResults"); Directory.CreateDirectory(dir);
        try
        {
            void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
            var sample = Path.Combine(dir, "Wpf sample.pdf"); SmokeTests.CreateSample(sample);
            var doc = PdfImporter.Import(sample);
            var window = new MainWindow(); // Never Show(): no foreground window, mouse or keyboard access.
            window.LoadDocument(doc);
            var editor = (TextBox)window.FindName("Editor");
            var blocks = (ListBox)window.FindName("Blocks");
            var pages = (ComboBox)window.FindName("Pages");
            Check(blocks.Items.Count == doc.Pages[0].Blocks.Count, "Block list is not populated");
            var first = doc.Pages[0].Blocks[0];
            editor.Text = "Edited in WPF";
            blocks.SelectedIndex = 1;
            Check(first.Text == "Edited in WPF", "Changing selection lost draft text");
            var width = (TextBox)window.FindName("WidthInput");
            width.Text = "not a number";
            Check(!window.CommitDraft(), "Invalid geometry was accepted");
            blocks.SelectedIndex = 2;
            Check(blocks.SelectedIndex == 1, "Invalid draft did not prevent navigation");
            width.Text = "250";
            Check(window.CommitDraft(), "Valid draft could not be committed");
            pages.SelectedIndex = 1;
            Check(blocks.Items.Count == doc.Pages[1].Blocks.Count, "Page selection did not update blocks");
            var project = Path.Combine(dir, "Wpf project.json"); ProjectStore.Save(project, doc);
            var restored = ProjectStore.Load(project);
            Check(restored.Pages[0].Blocks[0].Text == "Edited in WPF", "Saved WPF edit was lost");
            var bad = Path.Combine(dir, "Bad project.json"); File.WriteAllText(bad, "{\"Pages\":null}");
            var rejected = false; try { ProjectStore.Load(bad); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Null project pages accepted");
            pages.SelectedIndex = 0;
            var content = (FrameworkElement)window.Content;
            content.Measure(new Size(1340, 850)); content.Arrange(new Rect(0, 0, 1340, 850)); content.UpdateLayout();
            Check(editor.ActualHeight > 0 && blocks.ActualHeight > 50, "Editor or block list has no usable size");
            var bitmap = new RenderTargetBitmap(1340, 850, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(content);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(dir, "Wpf workspace.png"))) encoder.Save(stream);
            // Verify small-window layout without making a visible OS window.
            content.Measure(new Size(950, 650)); content.Arrange(new Rect(0, 0, 950, 650)); content.UpdateLayout();
            Check(blocks.ActualHeight >= 80 && editor.ActualHeight > 0, "Small-window editor collapsed");
            ((Microsoft.Web.WebView2.Wpf.WebView2)window.FindName("Original")).Dispose();
            ((Microsoft.Web.WebView2.Wpf.WebView2)window.FindName("Layout")).Dispose();
            File.WriteAllText(Path.Combine(dir, "wpf-results.txt"), "PASS: WPF XAML creation, block list, draft persistence, invalid number validation, selection protection, page switching, project compatibility, invalid JSON rejection, full and small window layout. Offscreen render saved. WebView runtime and interactive drag were not exercised.");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "wpf-results.txt"), "FAIL: " + ex); Environment.ExitCode = 1; }
    }
}
