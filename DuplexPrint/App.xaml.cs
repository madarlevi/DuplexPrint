using Microsoft.Win32;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;

namespace VirtualDuplexPrinter;

public partial class App : Application
{
    private FileSystemWatcher? watcher;
    private Mutex? mutex;
    private bool ownsMutex;
    private readonly CancellationTokenSource shutdown = new();
    private readonly ConcurrentDictionary<string, byte> pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> queue = new();
    private MainWindow? currentWindow;
    private string? activeInboxFile;
    private string inbox = string.Empty;
    private bool background;
    private bool installed;
    private EventWaitHandle? activationSignal;
    private RegisteredWaitHandle? activationWait;
    private EventWaitHandle? exitSignal;
    private RegisteredWaitHandle? exitWait;
    private TrayIcon? tray;
    private PrinterPipeServer? printerPipe;
    private bool exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // An isolated worker uses the same self-contained apphost, bypassing UI/watcher/mutex.
        if (e.Args.Length == 3 && e.Args[0] == "--print-pass")
        {
            try
            {
                Task.Run(() => WindowsPdfPrinter.PrintInWorkerAsync(e.Args[1], e.Args[2])).GetAwaiter().GetResult();
                Shutdown(0);
            }
            catch (Exception ex)
            {
                using var error = new StreamWriter(Console.OpenStandardError(), new System.Text.UTF8Encoding(false));
                error.WriteLine(ex.Message);
                Shutdown(1);
            }
            return;
        }
        try
        {
            installed = AppPaths.IsInstalledEdition;
            // The setup and the portable ZIP run separately: only the installed copy owns the printer pipe.
            string instanceName = "Local\\DuplexPrint.Application." + (installed ? "Installed" : "Portable");
            bool exitRequest = e.Args.Contains("--exit");
            mutex = new Mutex(true, instanceName, out ownsMutex);
            if (!ownsMutex)
            {
                // A second start hands over to the running copy: --exit asks it to quit (used by the
                // setup before updating or uninstalling), anything else brings its window forward.
                try { using var signal = EventWaitHandle.OpenExisting(instanceName + (exitRequest ? ".Exit" : ".Activate")); signal.Set(); }
                catch (WaitHandleCannotBeOpenedException) { if (!exitRequest) MessageBox.Show("A DuplexPrint éppen indul. Néhány másodperc múlva nyisd meg újra.", "DuplexPrint"); }
                Shutdown();
                return;
            }
            if (exitRequest)
            {
                Shutdown();
                return;
            }
            var args = e.Args.ToList();
            background = args.Remove("--background");
            bool register = args.Remove("--register-startup");
            bool unregister = args.Remove("--unregister-startup");
            int watchIndex = args.IndexOf("--watch");
            if (watchIndex >= 0)
            {
                if (installed)
                    throw new InvalidOperationException("A telepített kiadás a DuplexPrint nyomtató beérkezési mappáját figyeli; a --watch itt nem használható.");
                if (watchIndex + 1 >= args.Count)
                    throw new ArgumentException("A --watch után add meg a figyelt mappa elérési útját.");
                inbox = Path.GetFullPath(args[watchIndex + 1]);
                args.RemoveRange(watchIndex, 2);
            }
            else
                inbox = Path.Combine(AppPaths.DataDirectory, "Inbox");
            if (args.Count > 1 || args.Any(a => a.StartsWith("--", StringComparison.Ordinal)))
                throw new ArgumentException("Használat: DuplexPrint.exe [dokumentum.pdf] [--watch mappa] [--background] [--register-startup | --unregister-startup]");
            if (register && unregister)
                throw new ArgumentException("Egyszerre csak egy automatikus indítási beállítást adj meg.");
            bool openWindow = !background || args.Count == 1;
            // The installed copy is the printer's receiver: closing its window keeps it in the tray.
            if (installed) background = true;
            StartWatcher();
            activationSignal = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + ".Activate");
            activationWait = ThreadPool.RegisterWaitForSingleObject(activationSignal, (_, _) =>
            {
                if (!shutdown.IsCancellationRequested) Dispatcher.InvokeAsync(OpenWindow);
            }, null, Timeout.Infinite, executeOnlyOnce: false);
            exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + ".Exit");
            exitWait = ThreadPool.RegisterWaitForSingleObject(exitSignal, (_, _) =>
            {
                if (!shutdown.IsCancellationRequested) Dispatcher.InvokeAsync(ExitFromTray);
            }, null, Timeout.Infinite, executeOnlyOnce: false);
            // A process that stays alive without a window always shows a tray icon.
            if (background)
                tray = new TrayIcon(installed, OpenWindow, ExitFromTray, IsStartupEnabled, SetStartup, OpenHistory);
            if (installed)
            {
                // Jobs that arrived while no window could take them (crash, sign-out) are offered again.
                foreach (var file in Directory.EnumerateFiles(inbox, "*.pdf").OrderBy(File.GetCreationTimeUtc)) ObserveFile(file);
                printerPipe = new PrinterPipeServer(AppPaths.PrinterPipeName, inbox,
                    (message, warning) => Dispatcher.InvokeAsync(() => tray?.Notify(message, warning)));
                printerPipe.Received += ObserveFile;
                printerPipe.Start();
            }
            if (register || unregister)
                SetStartup(register);
            if (openWindow)
            {
                ShowWindow();
                if (args.Count == 1)
                    currentWindow!.StartPrintJob(args[0]);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("A DuplexPrint nem indítható el.\n\n" + ex.Message, "DuplexPrint", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }

    private void OpenWindow()
    {
        if (currentWindow is null) ShowWindow();
        else { currentWindow.WindowState = WindowState.Normal; currentWindow.Activate(); }
    }

    private void ExitFromTray()
    {
        if (currentWindow is { } window)
        {
            if (window.HasJob && MessageBox.Show(window, "Egy nyomtatási feladat még nyitva van. Biztosan kilépsz a DuplexPrintből?",
                    "DuplexPrint", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            exiting = true;
            window.Close();
            // The window refuses to close while a print pass is running.
            if (currentWindow is not null) { exiting = false; return; }
        }
        Shutdown();
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string RunValue = "VirtualDuplexPrinter";

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(RunValue) is null) return false;
        // Settings > Apps > Startup and Task Manager switch an entry off here without deleting it.
        using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedKey);
        return approved?.GetValue(RunValue) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    private void OpenHistory()
    {
        string history = Path.Combine(AppPaths.DataDirectory, "History");
        Directory.CreateDirectory(history);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{history}\"") { UseShellExecute = false });
    }

    private void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "DuplexPrint.exe");
            if (!File.Exists(exe))
                throw new FileNotFoundException("Az automatikus indításhoz a DuplexPrint.exe fájlt használd.", exe);
            // The installed copy always uses its own inbox. For a portable copy, a trailing backslash
            // before a closing quote has special command-line meaning: appending '.' keeps even a
            // drive-root watch path unambiguous.
            key.SetValue(RunValue, installed ? $"\"{exe}\" --background"
                : $"\"{exe}\" --background --watch \"{Path.Combine(inbox, ".")}\"");
            // Switching it on here also undoes "Disabled" from Settings > Apps > Startup.
            using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedKey, writable: true);
            approved?.DeleteValue(RunValue, throwOnMissingValue: false);
        }
        else
            key.DeleteValue(RunValue, throwOnMissingValue: false);
    }

    private void StartWatcher()
    {
        Directory.CreateDirectory(inbox);
        watcher = new FileSystemWatcher(inbox, "*.pdf") { NotifyFilter = NotifyFilters.FileName };
        watcher.Created += (_, e) => ObserveFile(e.FullPath);
        watcher.Renamed += (_, e) => ObserveFile(e.FullPath);
        watcher.Error += (_, _) => Dispatcher.InvokeAsync(() =>
            MessageBox.Show("A mappafigyelő hibát jelzett; néhány fájl kimaradhatott. " +
                "Nyisd meg őket kézzel, vagy indítsd újra a DuplexPrintet.", "DuplexPrint"));
        watcher.EnableRaisingEvents = true;
    }

    private void ObserveFile(string path) => _ = ObserveFileAsync(path);

    private async Task ObserveFileAsync(string path)
    {
        if (!pending.TryAdd(path, 0))
            return;
        try
        {
            await InboxFiles.WaitUntilReadyAsync(path, TimeSpan.FromSeconds(30), shutdown.Token);
            await Dispatcher.InvokeAsync(() =>
            {
                queue.Enqueue(path);
                OpenNextJob();
            });
        }
        catch (OperationCanceledException) { pending.TryRemove(path, out _); }
        catch (Exception ex)
        {
            pending.TryRemove(path, out _);
            try
            {
                if (!shutdown.IsCancellationRequested)
                    await Dispatcher.InvokeAsync(() => MessageBox.Show(ex.Message, "DuplexPrint", MessageBoxButton.OK, MessageBoxImage.Warning));
            }
            catch (Exception notificationError)
            {
                // Shutdown can race the error dialog; do not fault an unobserved watcher task.
                Trace.TraceWarning(notificationError.Message);
            }
        }
    }

    private void ShowWindow()
    {
        currentWindow = new MainWindow();
        MainWindow = currentWindow;
        currentWindow.SetInbox(inbox, printer: installed);
        var window = currentWindow;
        currentWindow.Closed += (_, _) =>
        {
            currentWindow = null;
            if (activeInboxFile is not null)
            {
                if (installed)
                {
                    try { CapturedInbox.Archive(inbox, activeInboxFile, window.WasSubmitted); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { MessageBox.Show("A fogadott PDF nem archiválható; következő indításkor újra megjelenhet.\n" + ex.Message, "DuplexPrint"); }
                }
                pending.TryRemove(activeInboxFile, out _);
            }
            activeInboxFile = null;
            if (exiting)
                return;
            if (queue.Count > 0)
                OpenNextJob();
            else if (!background)
                Shutdown();
            else
                tray?.ShowStillRunningHint();
        };
        currentWindow.Show();
        currentWindow.Activate();
    }

    private void OpenNextJob()
    {
        if (queue.Count == 0 || currentWindow?.HasJob == true)
            return;
        if (currentWindow is null)
            ShowWindow();
        activeInboxFile = queue.Dequeue();
        try { currentWindow!.StartPrintJob(activeInboxFile); currentWindow.Activate(); }
        catch (Exception ex)
        {
            pending.TryRemove(activeInboxFile, out _);
            activeInboxFile = null;
            MessageBox.Show("A fogadott PDF nem nyitható meg.\n" + ex.Message, "DuplexPrint");
            if (queue.Count > 0) Dispatcher.InvokeAsync(OpenNextJob);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        shutdown.Cancel();
        printerPipe?.Dispose();
        tray?.Dispose();
        activationWait?.Unregister(null);
        activationSignal?.Dispose();
        exitWait?.Unregister(null);
        exitSignal?.Dispose();
        watcher?.Dispose();
        if (ownsMutex)
            mutex?.ReleaseMutex();
        mutex?.Dispose();
        // In-flight watcher callbacks still hold shutdown.Token until their await resumes.
        base.OnExit(e);
    }
}
