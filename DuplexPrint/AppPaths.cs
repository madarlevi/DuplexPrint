using System.IO;

namespace VirtualDuplexPrinter;

internal static class AppPaths
{
    /// <summary>Name of the printer the setup creates (installer/setup-helper.ps1).</summary>
    public const string VirtualPrinterName = "DuplexPrint";
    /// <summary>The printer's Local Port is \\.\pipe\DuplexPrint; this process listens on it.</summary>
    public const string PrinterPipeName = "DuplexPrint";

    /// <summary>
    /// The setup places an installed.mode marker beside the executable. It turns on the
    /// tray agent, the printer pipe and the captured-job inbox (see docs/INSTALLED_EDITION.md).
    /// </summary>
    public static bool IsInstalledEdition => File.Exists(Path.Combine(AppContext.BaseDirectory, "installed.mode"));

    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuplexPrint");
    private static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.mode"));
    public static string SettingsFile => Path.Combine(IsPortable ? AppContext.BaseDirectory : DataDirectory, "settings.json");
    /// <summary>Personal profiles, the downloaded community catalog and the active profile's origin.</summary>
    public static string ProfilesDirectory => Path.Combine(IsPortable ? AppContext.BaseDirectory : DataDirectory, "Profiles");
    /// <summary>The community catalog shipped with this build (docs/COMMUNITY_PROFILES.md); may be absent.</summary>
    public static string BundledCatalogFile => Path.Combine(AppContext.BaseDirectory, "catalog", "catalog.json");
    public static bool IsCapturePrinter(string name) => string.Equals(name, VirtualPrinterName, StringComparison.OrdinalIgnoreCase);
}
