using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace VirtualDuplexPrinter;

/// <summary>
/// Notification-area icon for the background agent: open the window, switch starting
/// with Windows (the current user's Run entry), open the history of received jobs, and
/// exit. Created only when DuplexPrint keeps running without a window (the installed
/// edition, or a portable copy started with --background).
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly System.Drawing.Icon image;
    private readonly bool installed;
    private bool hintShown;

    public TrayIcon(bool installed, Action open, Action exit, Func<bool> startupEnabled, Action<bool> setStartup, Action openHistory)
    {
        this.installed = installed;
        image = CreateIcon();
        var menu = new Forms.ContextMenuStrip();
        var openItem = new Forms.ToolStripMenuItem("DuplexPrint megnyitása", null, (_, _) => open()) { Font = new System.Drawing.Font(Forms.Control.DefaultFont, System.Drawing.FontStyle.Bold) };
        var startup = new Forms.ToolStripMenuItem("Indítás a Windows-szal", null, (_, _) =>
        {
            try { setStartup(!startupEnabled()); }
            catch (Exception ex) { MessageBox.Show("Az automatikus indítás nem módosítható.\n" + ex.Message, "DuplexPrint"); }
        });
        menu.Opening += (_, _) => startup.Checked = startupEnabled();
        menu.Items.Add(openItem);
        menu.Items.Add(startup);
        if (installed)
            menu.Items.Add(new Forms.ToolStripMenuItem("Fogadott dokumentumok mappája", null, (_, _) =>
            {
                try { openHistory(); }
                catch (Exception ex) { MessageBox.Show("A mappa nem nyitható meg.\n" + ex.Message, "DuplexPrint"); }
            }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Kilépés", null, (_, _) => exit()));
        icon = new Forms.NotifyIcon
        {
            Icon = image,
            Text = installed ? "DuplexPrint – várja a nyomtatást" : "DuplexPrint",
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
    }

    /// <summary>Tells the user once per session that closing the window did not exit the agent.</summary>
    public void ShowStillRunningHint()
    {
        if (hintShown) return;
        hintShown = true;
        icon.ShowBalloonTip(5000, "DuplexPrint fut a háttérben",
            installed ? "A DuplexPrint nyomtatóra küldött dokumentumok itt jelennek meg. Kilépés: jobb kattintás az ikonon."
                      : "A figyelt mappába kerülő PDF-ek itt jelennek meg. Kilépés: jobb kattintás az ikonon.",
            Forms.ToolTipIcon.Info);
    }

    /// <summary>A notification from the background agent, such as a print job that could not be received.</summary>
    public void Notify(string message, bool warning) =>
        icon.ShowBalloonTip(10000, "DuplexPrint", message, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    // The DuplexPrint mark (two offset sheets), drawn at tray size.
    private static System.Drawing.Icon CreateIcon()
    {
        const int size = 32;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var ink = (Brush)new BrushConverter().ConvertFromString("#192E35")!;
            var orange = (Brush)new BrushConverter().ConvertFromString("#D7794D")!;
            context.DrawRectangle(ink, null, new Rect(0, 0, size, size));
            context.PushTransform(new ScaleTransform(size / 150.0, size / 150.0));
            context.DrawRectangle(null, new Pen(orange, 9), new Rect(60, 26, 55, 76));
            context.DrawRectangle(ink, new Pen(Brushes.White, 9), new Rect(35, 48, 55, 76));
            context.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        using var gdi = new System.Drawing.Bitmap(stream);
        IntPtr handle = gdi.GetHicon();
        try { return (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        image.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
