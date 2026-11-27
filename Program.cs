namespace CvTailor;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--tailor-live-test")) { TailoringSmokeTests.RunLive().GetAwaiter().GetResult(); return; }
        if (args.Contains("--auth-test")) { AuthSmokeTests.Run().GetAwaiter().GetResult(); return; }
        if (args.Contains("--self-test")) { SmokeTests.Run(); return; }
        var app = new System.Windows.Application();
        if (args.Length == 2 && args[0] == "--design-test") { app.Run(new MainWindow(designTestPath: args[1])); return; }
        if (args.Contains("--tailor-test")) { TailoringSmokeTests.Run(); return; }
        if (args.Contains("--connect-test")) { app.Run(new ConnectionWindow(liveTest: true)); return; }
        if (args.Contains("--ui-test")) { WpfSmokeTests.Run(); return; }
        app.Run(new MainWindow(args.Contains("--preview-test")));
    }
}
