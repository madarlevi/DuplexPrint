using System.IO;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace VirtualDuplexPrinter;

/// <summary>What the user finds on the back of sheet 1 (page 1) after the second pass.</summary>
internal enum BackObservation { Correct, UpsideDown, WrongSheet, WrongSheetUpsideDown, SameSide }

/// <summary>
/// The three things a manual duplex test can find out: whether the stack must be turned over
/// before reloading, and the order and rotation in which the backs must be sent. Only the first
/// is up to the user; the other two DuplexPrint corrects itself.
/// <para>
/// <see cref="FlipStack"/> is null when the state comes from a profile with its own reloading
/// text (Profile Assistant): then that text is kept until a test shows it must change.
/// </para>
/// </summary>
internal sealed record CalibrationState(bool? FlipStack, PageOrder BackOrder, int BackRotationDegrees)
{
    public const string ProfileId = "tesztelt-nyomtato";

    public const string FlipInstructions =
        "Várd meg, amíg az első adag minden lapja kijön. Vedd ki a köteget, a lapok sorrendjén ne változtass. " +
        "Fordítsd át az egész köteget a hosszabbik éle mentén, mint egy könyv lapját, de ne forgasd el. " +
        "Így tedd vissza ugyanabba a tálcába, ahonnan a papír jött, majd indítsd a második adagot.";

    public const string KeepInstructions =
        "Várd meg, amíg az első adag minden lapja kijön. Vedd ki a köteget, a lapok sorrendjén ne változtass. " +
        "Ne fordítsd át és ne forgasd el: a nyomtatott oldal maradjon felül, és így tedd vissza ugyanabba a tálcába, " +
        "ahonnan a papír jött. Majd indítsd a második adagot.";

    public static CalibrationState Initial { get; } = new(true, PageOrder.Ascending, 0);

    /// <summary>Kept from the source profile; the assistant never reorders the fronts.</summary>
    public PageOrder FrontOrder { get; init; } = PageOrder.Ascending;
    /// <summary>The source profile's own reloading text, used while <see cref="FlipStack"/> is unknown.</summary>
    public string? OriginalInstructions { get; init; }

    public string Instructions => FlipStack switch
    {
        true => FlipInstructions,
        false => KeepInstructions,
        null => OriginalInstructions ?? FlipInstructions
    };

    /// <summary>Continues from a profile this wizard saved earlier; any other profile starts afresh.</summary>
    public static CalibrationState From(PrintProfile profile) => Recognise(profile) ?? Initial;

    /// <summary>For the Profile Assistant: everything of the profile, including its own reloading text.</summary>
    public static CalibrationState ForAssistant(PrintProfile profile) => Recognise(profile) ??
        new CalibrationState(null, profile.BackOrder, profile.BackRotationDegrees)
        { FrontOrder = profile.FrontOrder, OriginalInstructions = profile.ReinsertionInstructions };

    private static CalibrationState? Recognise(PrintProfile profile) => profile.ReinsertionInstructions switch
    {
        FlipInstructions => new(true, profile.BackOrder, profile.BackRotationDegrees) { FrontOrder = profile.FrontOrder },
        KeepInstructions => new(false, profile.BackOrder, profile.BackRotationDegrees) { FrontOrder = profile.FrontOrder },
        _ => null
    };

    /// <summary>Before a "same side" answer can be used, an unknown flip must be told: did the user turn the stack over?</summary>
    public CalibrationState WithKnownFlip(bool turnedOver) => this with { FlipStack = turnedOver };

    public CalibrationState Apply(BackObservation observation) => observation switch
    {
        BackObservation.Correct => this,
        BackObservation.UpsideDown => this with { BackRotationDegrees = Turn(BackRotationDegrees) },
        BackObservation.WrongSheet => this with { BackOrder = Reverse(BackOrder) },
        BackObservation.WrongSheetUpsideDown => this with { BackOrder = Reverse(BackOrder), BackRotationDegrees = Turn(BackRotationDegrees) },
        // Turning the stack over also reverses which sheet the printer takes first, so the
        // order is the best guess to change with it. The check round confirms both.
        BackObservation.SameSide => FlipStack is bool flip
            ? this with { FlipStack = !flip, BackOrder = Reverse(BackOrder) }
            : throw new InvalidOperationException("Előbb meg kell tudni, átfordította-e a felhasználó a köteget."),
        _ => throw new ArgumentOutOfRangeException(nameof(observation))
    };

    private static int Turn(int degrees) => (degrees + 180) % 360;
    private static PageOrder Reverse(PageOrder order) => order == PageOrder.Ascending ? PageOrder.Descending : PageOrder.Ascending;

    /// <summary>What changed, in the words the wizard shows to the user.</summary>
    public IReadOnlyList<string> DescribeChangesFrom(CalibrationState previous)
    {
        var changes = new List<string>();
        if (FlipStack != previous.FlipStack && FlipStack is bool flip)
            changes.Add(flip
                ? "A köteget visszatétel előtt fordítsd át, mint egy könyv lapját. Ezt mostantól a második adag előtt mindig kiírom."
                : "A köteget visszatétel előtt NE fordítsd át: a nyomtatott oldal maradjon felül. Ezt mostantól a második adag előtt mindig kiírom.");
        if (BackRotationDegrees != previous.BackRotationDegrees)
            changes.Add(BackRotationDegrees == 180
                ? "A hátoldalakat mostantól 180°-kal elforgatva küldöm, így a papírt ugyanúgy teheted vissza, mint eddig."
                : "A hátoldalakat mostantól nem forgatom el; a papírt ugyanúgy teheted vissza, mint eddig.");
        if (BackOrder != previous.BackOrder)
            changes.Add(BackOrder == PageOrder.Descending
                ? "A hátoldalakat mostantól fordított sorrendben küldöm (…6, 4, 2)."
                : "A hátoldalakat mostantól növekvő sorrendben küldöm (2, 4, 6…).");
        return changes;
    }

    public PrintProfile ToProfile(string printer, string id = ProfileId, string? name = null)
    {
        string model = printer.Length > 150 ? printer[..150] : printer;
        const string suffix = " · tesztelt beállítás";
        name ??= (model.Length + suffix.Length > 150 ? model[..(150 - suffix.Length)] : model) + suffix;
        var profile = new PrintProfile
        {
            Id = id,
            Name = name.Length > 150 ? name[..150] : name,
            PrinterModel = model,
            FrontOrder = FrontOrder,
            BackOrder = BackOrder,
            BackRotationDegrees = BackRotationDegrees,
            ReinsertionInstructions = Instructions
        };
        profile.Validate();
        return profile;
    }

    /// <summary>
    /// A personal format-2 profile from a passed test on <paramref name="printer"/>: that queue is
    /// listed as Verified with the test as evidence. Submitting it later asks for the real model.
    /// </summary>
    public ProfileDocument ToDocument(string printer, string id, int version, string name, ProfileReference? basedOn, string description)
    {
        var profile = ToProfile(printer, id, name);
        var document = ProfileDocument.FromPrintProfile(profile) with
        {
            Version = version,
            BasedOn = basedOn,
            Description = description,
            MinAppVersion = "1.1.0",
            Printers = [new PrinterCompatibility
            {
                Model = profile.PrinterModel.Trim().Length > 0 ? profile.PrinterModel.Trim() : "Ismeretlen nyomtató",
                Status = ModelStatus.Verified,
                Tests = [new ProfileTest
                {
                    Date = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    Tester = "saját teszt",
                    AppVersion = ProfileLibrary.AppVersion.ToString(3),
                    Pages = PrinterTestSheet.PageCount,
                    Result = TestResult.Pass,
                    Notes = "DuplexPrint nyomtatóteszt: az 1. lap hátoldalán egyenesen állt a 2. oldal."
                }]
            }]
        };
        ProfileValidator.Validate(document);
        return document;
    }

    /// <summary>A file-name-safe id from a printer name: "HP LaserJet 4250 (Iroda)" -> "hp-laserjet-4250-iroda".</summary>
    public static string Slug(string text)
    {
        var builder = new System.Text.StringBuilder();
        foreach (char c in text.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            char lower = char.ToLowerInvariant(c);
            builder.Append(lower is >= 'a' and <= 'z' or >= '0' and <= '9' ? lower : '-');
        }
        string slug = System.Text.RegularExpressions.Regex.Replace(builder.ToString(), "-+", "-").Trim('-');
        if (slug.Length > 60) slug = slug[..60].Trim('-');
        return slug.Length == 0 ? "nyomtato" : slug;
    }
}

/// <summary>Four numbered A4 pages: sheet 1 carries 1 and 2, sheet 2 carries 3 and 4.</summary>
internal static class PrinterTestSheet
{
    public const int PageCount = 4;
    private static readonly Lock FontGate = new();
    private static bool fontsReady;

    // PDFsharp uses the fonts installed with Windows only when told so, and accepts that setting
    // once per process: even reading it first locks it. So set it, exactly once, without reading.
    private static void EnsureWindowsFonts()
    {
        lock (FontGate)
        {
            if (fontsReady) return;
            try { GlobalFontSettings.UseWindowsFontsUnderWindows = true; }
            catch (InvalidOperationException) { /* Already decided earlier in this process. */ }
            fontsReady = true;
        }
    }

    public static void Create(string path)
    {
        EnsureWindowsFonts();
        using var document = new PdfDocument();
        document.Info.Title = "DuplexPrint nyomtatóteszt";
        var big = new XFont("Arial", 300, XFontStyleEx.Bold);
        var label = new XFont("Arial", 30, XFontStyleEx.Bold);
        var small = new XFont("Arial", 13, XFontStyleEx.Regular);
        for (int number = 1; number <= PageCount; number++)
        {
            var page = document.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            double w = page.Width.Point, h = page.Height.Point;
            using var g = XGraphics.FromPdfPage(page);
            // An arrow towards the top edge, so "upside down" can be seen at a glance.
            g.DrawPolygon(XBrushes.Black, [new XPoint(w / 2, 60), new XPoint(w / 2 - 45, 125), new XPoint(w / 2 - 15, 125),
                new XPoint(w / 2 - 15, 185), new XPoint(w / 2 + 15, 185), new XPoint(w / 2 + 15, 125), new XPoint(w / 2 + 45, 125)], XFillMode.Winding);
            g.DrawString("FELÜL", label, XBrushes.Black, new XRect(0, 195, w, 40), XStringFormats.Center);
            g.DrawString(number.ToString(), big, XBrushes.Black, new XRect(0, 250, w, 330), XStringFormats.Center);
            string side = number % 2 == 1 ? "előoldal" : "hátoldal";
            g.DrawString($"{(number + 1) / 2}. lap · {side}", label, XBrushes.Black, new XRect(0, 600, w, 40), XStringFormats.Center);
            g.DrawRectangle(new XPen(XColors.Black, 3), 30, 30, w - 60, h - 60);
            g.DrawString("DuplexPrint nyomtatóteszt · a varázsló kérdéseihez", small, XBrushes.Black, new XRect(0, h - 80, w, 20), XStringFormats.Center);
        }
        document.Save(path);
    }
}
