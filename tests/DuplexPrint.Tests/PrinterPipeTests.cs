using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using VirtualDuplexPrinter;

/// <summary>
/// The printer pipe receiver with a private pipe name and an injected client check:
/// no printer, spooler or print job is involved.
/// </summary>
internal static class PrinterPipeTests
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << >> endobj\ntrailer << >>\n%%EOF\n");

    public static void Run(string root, Action<string, Action> check)
    {
        check("Printer pipe: a spooler PDF lands in the inbox named after the document", () =>
        {
            using var t = new Harness(root, job: new SpoolerJob(Environment.UserName, "Számla: 2026/12 <végleges>"));
            Send(t.Pipe, Pdf);
            string file = t.WaitForFile();
            Assert(Path.GetFileName(file).StartsWith("Számla 2026 12 végleges ", StringComparison.Ordinal), "Unsafe or unexpected name: " + file);
            Assert(File.ReadAllBytes(file).SequenceEqual(Pdf), "Received bytes changed");
            Assert(t.Received.Single() == file, "Received event missing");
        });
        check("Printer pipe: the empty probe connection and non-PDF data leave no file", () =>
        {
            using var t = new Harness(root);
            Send(t.Pipe, []);
            Send(t.Pipe, Encoding.ASCII.GetBytes("PK\u0003\u0004 not a pdf, but long enough"));
            Send(t.Pipe, Encoding.ASCII.GetBytes("%PDF-1.7 truncated without the end marker"));
            Send(t.Pipe, Pdf);
            t.WaitForFile();
            Thread.Sleep(300);
            Assert(Directory.GetFiles(t.Inbox).Length == 1, "Rejected data left files: " + string.Join(", ", Directory.GetFiles(t.Inbox)));
            Assert(t.Messages.Count(m => m.warning) == 2, "Rejections were not reported");
        });
        check("Printer pipe: data from a process other than the spooler is ignored", () =>
        {
            using var t = new Harness(root, trusted: false);
            Send(t.Pipe, Pdf);
            Thread.Sleep(500);
            Assert(Directory.GetFiles(t.Inbox).Length == 0, "Untrusted client delivered a document");
        });
        check("Printer pipe: another user's job is not opened", () =>
        {
            using var t = new Harness(root, job: new SpoolerJob("someone-else", "Titkos"));
            Send(t.Pipe, Pdf);
            Thread.Sleep(500);
            Assert(Directory.GetFiles(t.Inbox).Length == 0, "Another user's document was kept");
            Assert(t.Messages.Any(m => m.warning && m.message.Contains("someone-else")), "Owner mismatch not reported");
        });
        check("Printer pipe: a second owner of the pipe name is refused and reported", () =>
        {
            using var first = new Harness(root);
            using var second = new Harness(root, pipe: first.Pipe);
            Stopwatch wait = Stopwatch.StartNew();
            while (second.Messages.Count == 0 && wait.Elapsed < TimeSpan.FromSeconds(5)) Thread.Sleep(50);
            Assert(second.Messages.Any(m => m.warning), "Pipe squatting was not reported");
            Send(first.Pipe, Pdf);
            first.WaitForFile();
        });
        check("Printer pipe: interrupted receives are cleaned up on start", () =>
        {
            string inbox = Path.Combine(root, "pipe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(inbox);
            File.WriteAllText(Path.Combine(inbox, ".stale.partial"), "x");
            using var t = new Harness(root, inbox: inbox);
            Assert(!File.Exists(Path.Combine(inbox, ".stale.partial")), "Stale partial file kept");
        });
        check("Printer pipe: target names are unique and never empty", () =>
        {
            string dir = Path.Combine(root, "names-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string a = PrinterPipeServer.UniqueTarget(dir, "   ...   ");
            Assert(Path.GetFileName(a).StartsWith("Nyomtatás ", StringComparison.Ordinal), "Empty name not replaced");
            File.WriteAllText(a, "");
            string b = PrinterPipeServer.UniqueTarget(dir, "   ...   ");
            Assert(a != b && Path.GetDirectoryName(b) == dir, "Name collision");
            Assert(Path.GetFileNameWithoutExtension(PrinterPipeServer.UniqueTarget(dir, new string('x', 300))).Length < 110, "Long name not shortened");
        });
    }

    private static void Send(string pipe, byte[] data)
    {
        using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out);
        client.Connect(5000);
        // A rejected client sees the pipe closed under it; that is the expected outcome.
        try
        {
            client.Write(data);
            client.Flush();
            client.WaitForPipeDrain();
        }
        catch (IOException) { }
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Harness : IDisposable
    {
        private readonly PrinterPipeServer server;
        public string Pipe { get; }
        public string Inbox { get; }
        public List<string> Received { get; } = [];
        public List<(string message, bool warning)> Messages { get; } = [];

        public Harness(string root, bool trusted = true, SpoolerJob? job = null, string? pipe = null, string? inbox = null)
        {
            Pipe = pipe ?? "DuplexPrint.Tests." + Guid.NewGuid().ToString("N");
            Inbox = inbox ?? Path.Combine(root, "pipe-" + Guid.NewGuid().ToString("N"));
            server = new PrinterPipeServer(Pipe, Inbox, (m, w) => { lock (Messages) Messages.Add((m, w)); }, _ => trusted, () => job);
            server.Received += f => { lock (Received) Received.Add(f); };
            server.Start();
            Thread.Sleep(200);
        }

        public string WaitForFile()
        {
            var wait = Stopwatch.StartNew();
            while (wait.Elapsed < TimeSpan.FromSeconds(5))
            {
                var files = Directory.GetFiles(Inbox, "*.pdf");
                if (files.Length > 0) return files[0];
                Thread.Sleep(50);
            }
            throw new TimeoutException("No PDF arrived in " + Inbox);
        }

        public void Dispose() => server.Dispose();
    }
}
