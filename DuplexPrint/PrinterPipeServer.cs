using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace VirtualDuplexPrinter;

/// <summary>A print job as the Windows spooler lists it on the DuplexPrint queue.</summary>
internal sealed record SpoolerJob(string? Owner, string? Document);

/// <summary>
/// Receives the jobs printed to the "DuplexPrint" printer.
///
/// The setup creates that printer with Windows' built-in "Microsoft Print To PDF" driver
/// and a Local Port named \\.\pipe\DuplexPrint. For each job the spooler renders a PDF
/// and writes it into that pipe. This class owns the pipe, checks that the writer is the
/// spooler, stores the bytes under a temporary name and renames them to a .pdf in the
/// inbox, where the app's folder watcher picks them up.
///
/// No listener (DuplexPrint not running): the spooler cannot open the port, the job
/// waits in the queue with an error status, and is retried until DuplexPrint starts.
/// </summary>
internal sealed class PrinterPipeServer : IDisposable
{
    public const long MaxDocumentBytes = 512L * 1024 * 1024;
    private const string PartialSuffix = ".partial";
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(15);

    private readonly string pipeName;
    private readonly string inbox;
    private readonly Func<int, bool> isTrustedClient;
    private readonly Func<SpoolerJob?> currentJob;
    private readonly Action<string, bool> notify;
    private readonly CancellationTokenSource stop = new();
    private Task? loop;

    /// <param name="notify">Message for the user; the flag marks a warning. Called on a worker thread.</param>
    public PrinterPipeServer(string pipeName, string inbox, Action<string, bool> notify,
        Func<int, bool>? isTrustedClient = null, Func<SpoolerJob?>? currentJob = null)
    {
        this.pipeName = pipeName;
        this.inbox = inbox;
        this.notify = notify;
        this.isTrustedClient = isTrustedClient ?? IsSpooler;
        this.currentJob = currentJob ?? (() => Spooler.FindPrintingJob(AppPaths.VirtualPrinterName));
    }

    /// <summary>Raised after a new PDF was moved into the inbox (full path).</summary>
    public event Action<string>? Received;

    public void Start()
    {
        Directory.CreateDirectory(inbox);
        // Leftovers of a receive interrupted by a crash or sign-out are incomplete by definition.
        foreach (var partial in Directory.EnumerateFiles(inbox, "*" + PartialSuffix))
            TryDelete(partial);
        loop = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        bool unavailableReported = false;
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = CreateServer();
                unavailableReported = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another process (typically DuplexPrint of another signed-in user) owns the pipe.
                if (!unavailableReported)
                    notify("A DuplexPrint nyomtató most nem ehhez a példányhoz érkezik: a fogadócsatornát egy másik program " +
                        "(például egy másik bejelentkezett felhasználó DuplexPrintje) használja. Újrapróbálom a háttérben.", true);
                unavailableReported = true;
                try { await Task.Delay(RetryDelay, stop.Token); } catch (OperationCanceledException) { return; }
                continue;
            }
            using (server)
            {
                try { await server.WaitForConnectionAsync(stop.Token); }
                catch (OperationCanceledException) { return; }
                catch (IOException) { continue; }
                try { await ReceiveAsync(server); }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    notify("Egy nyomtatás fogadása nem sikerült; a dokumentumot nyomtasd ki újra a DuplexPrint nyomtatóra.\n" + ex.Message, true);
                }
            }
        }
    }

    private NamedPipeServerStream CreateServer()
    {
        // Only the spooler (LocalSystem) and this user may open the pipe. FirstPipeInstance makes
        // creation fail, instead of silently sharing the name, when another process owns it.
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }

    private async Task ReceiveAsync(NamedPipeServerStream server)
    {
        if (!GetNamedPipeClientProcessId(server.SafePipeHandle, out uint clientId) || !isTrustedClient((int)clientId))
        {
            Trace.TraceWarning($"DuplexPrint pipe: rejected client process {clientId}.");
            return;
        }
        // Ask the spooler before reading: while the port is open the job is listed as printing.
        SpoolerJob? job = null;
        try { job = currentJob(); }
        catch (Exception ex) { Trace.TraceWarning("DuplexPrint pipe: job lookup failed: " + ex.Message); }

        string partial = Path.Combine(inbox, "." + Guid.NewGuid().ToString("N") + PartialSuffix);
        try
        {
            long length = 0;
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    timeout.CancelAfter(ReadTimeout);
                    int read;
                    try { read = await server.ReadAsync(buffer, timeout.Token); }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                    { throw new TimeoutException("A nyomtatási szolgáltatás két percig nem küldött adatot."); }
                    if (read == 0) break;
                    length += read;
                    if (length > MaxDocumentBytes)
                        throw new InvalidDataException("A dokumentum nagyobb 512 MiB-nál, ezért nem fogadtam.");
                    await file.WriteAsync(buffer.AsMemory(0, read), stop.Token);
                }
            }
            // Windows opens the port once without data when it is created or checked.
            if (length == 0) return;
            if (!LooksLikeCompletePdf(partial))
                throw new InvalidDataException("A kapott adat nem teljes PDF. A DuplexPrint nyomtatónak a „Microsoft Print To PDF” illesztőprogramot kell használnia.");
            if (job?.Owner is { Length: > 0 } owner && !string.Equals(owner, Environment.UserName, StringComparison.OrdinalIgnoreCase))
            {
                notify($"Egy másik felhasználó ({owner}) nyomtatása ide érkezett, ezért nem nyitottam meg, és töröltem. " +
                    "Az ő DuplexPrintjének kell futnia, amikor nyomtat.", true);
                return;
            }
            string target = UniqueTarget(inbox, job?.Document);
            File.Move(partial, target);
            Received?.Invoke(target);
        }
        finally { TryDelete(partial); }
    }

    internal static bool LooksLikeCompletePdf(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < 16) return false;
        var head = new byte[5];
        stream.ReadExactly(head);
        if (Encoding.ASCII.GetString(head) != "%PDF-") return false;
        int tailLength = (int)Math.Min(1024, stream.Length);
        var tail = new byte[tailLength];
        stream.Seek(-tailLength, SeekOrigin.End);
        stream.ReadExactly(tail);
        return Encoding.ASCII.GetString(tail).Contains("%%EOF", StringComparison.Ordinal);
    }

    /// <summary>"&lt;document name&gt; &lt;timestamp&gt;.pdf", made safe for the file system and unique.</summary>
    internal static string UniqueTarget(string directory, string? document)
    {
        var name = new StringBuilder();
        foreach (char c in document ?? string.Empty)
            name.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 || char.IsControl(c) ? ' ' : c);
        string clean = string.Join(' ', name.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (clean.Length > 80) clean = clean[..80].TrimEnd('.', ' ');
        if (clean.Length == 0) clean = "Nyomtatás";
        string stem = clean + " " + DateTime.Now.ToString("yyyy-MM-dd HHmmss");
        string candidate = Path.Combine(directory, stem + ".pdf");
        for (int i = 2; File.Exists(candidate); i++)
            candidate = Path.Combine(directory, $"{stem} ({i}).pdf");
        return candidate;
    }

    /// <summary>
    /// The writer must be the Print Spooler: a process named spoolsv in session 0. Session 0
    /// holds only services, so a signed-in user's program cannot pass this check.
    /// </summary>
    private static bool IsSpooler(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.SessionId == 0 && string.Equals(process.ProcessName, "spoolsv", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Trace.TraceWarning(ex.Message); }
    }

    public void Dispose()
    {
        stop.Cancel();
        try { loop?.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { }
        stop.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint clientProcessId);
}

/// <summary>Reads the job list of a local printer through winspool.</summary>
internal static class Spooler
{
    private const uint JobStatusPrinting = 0x10;

    public static SpoolerJob? FindPrintingJob(string printer)
    {
        if (!OpenPrinterW(printer, out IntPtr handle, IntPtr.Zero)) return null;
        try
        {
            EnumJobsW(handle, 0, 64, 1, IntPtr.Zero, 0, out uint needed, out _);
            if (needed == 0) return null;
            IntPtr buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!EnumJobsW(handle, 0, 64, 1, buffer, needed, out _, out uint count)) return null;
                int size = Marshal.SizeOf<JobInfo1>();
                for (int i = 0; i < count; i++)
                {
                    var job = Marshal.PtrToStructure<JobInfo1>(buffer + i * size);
                    if ((job.Status & JobStatusPrinting) != 0)
                        return new SpoolerJob(Marshal.PtrToStringUni(job.UserName), Marshal.PtrToStringUni(job.Document));
                }
                return null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { ClosePrinter(handle); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobInfo1
    {
        public uint JobId;
        public IntPtr PrinterName, MachineName, UserName, Document, Datatype, StatusText;
        public uint Status, Priority, Position, TotalPages, PagesPrinted;
        public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinterW(string printerName, out IntPtr printer, IntPtr defaults);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr printer);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumJobsW(IntPtr printer, uint firstJob, uint jobCount, uint level, IntPtr jobs, uint bufferSize, out uint needed, out uint returned);
}
