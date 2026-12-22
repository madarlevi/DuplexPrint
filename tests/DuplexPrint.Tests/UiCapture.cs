using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PdfSharp.Pdf;
using VirtualDuplexPrinter;

internal static class UiCapture
{
    // Export the real WPF windows' rendered client areas. No composed mockups,
    // no simulated print completion, no production or mocked print calls.
    public static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string temporary = Directory.CreateTempSubdirectory("DuplexPrint-screenshot-").FullName;
        try
        {
            // A neutral, always-present printer, so screenshots show no machine-specific queue.
            const string shownPrinter = "Microsoft Print to PDF";
            var store = new SettingsStore(Path.Combine(temporary, "settings.json"));
            store.Save(new AppSettings { PrinterName = shownPrinter });
            var window = new MainWindow(null, store: store);
            window.SetInbox(Path.Combine(AppPaths.DataDirectory, "Inbox"));
            window.Show();
            Drain();
            string pdfPath = Path.Combine(temporary, "DuplexPrint-demo.pdf");
            using (var pdf = new PdfDocument()) { for (int i = 0; i < 5; i++) pdf.AddPage(); pdf.Save(pdfPath); }
            window.StartPrintJob(pdfPath);
            Drain();
            Save(window, Path.Combine(directory, "main-window.png"));
            var settings = new SettingsWindow(new SettingsStore(AppPaths.SettingsFile), new AppSettings()) { Owner = window };
            settings.Show();
            Drain();
            Save(settings, Path.Combine(directory, "settings-window.png"));
            settings.Close();
            // The wizard's first step only; its later steps need real printed sheets.
            // Profiles in a temporary folder: only the built-in profile, nothing of this computer.
            var library = new ProfileLibrary(Path.Combine(temporary, "Profiles"), Path.Combine(temporary, "no-catalog.json")).Load();
            IEnumerable<string> printers = window.FindName("PrinterComboBox") is System.Windows.Controls.ComboBox { ItemsSource: IEnumerable<string> listed } ? listed : [];
            var setup = new PrinterSetupWindow(new SettingsStore(Path.Combine(temporary, "setup-settings.json")), new AppSettings(), printers, shownPrinter,
                (_, _, _) => throw new InvalidOperationException("Screenshots never print."), library) { Owner = window };
            setup.Show();
            Drain();
            Save(setup, Path.Combine(directory, "printer-setup-window.png"));
            setup.Close();
            var profiles = new ProfilesWindow(new SettingsStore(Path.Combine(temporary, "profiles-settings.json")), new AppSettings { PrinterName = shownPrinter },
                library, printers, shownPrinter, (_, _, _) => throw new InvalidOperationException("Screenshots never print."),
                new NoNetwork()) { Owner = window };
            profiles.Show();
            Drain();
            Save(profiles, Path.Combine(directory, "profiles-window.png"));
            profiles.Close();
            window.Close();
            application.Shutdown();
            Console.WriteLine("Captured actual WPF client areas; no printing was invoked.");
            return 0;
        }
        finally { Directory.Delete(temporary, true); }
    }
    private sealed class NoNetwork : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Screenshots never download.");
    }

    private static void Drain()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        var frame = new DispatcherFrame();
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
    private static void Save(Window window, string path)
    {
        // The window's own root visual: unlike Content, it has no margin to shift and clip the picture.
        window.UpdateLayout();
        var client = (FrameworkElement)VisualTreeHelper.GetChild(window, 0);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(client.ActualWidth), (int)Math.Ceiling(client.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(client);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }
}
