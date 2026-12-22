using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using VirtualDuplexPrinter;

/// <summary>The printer setup wizard. Printing is replaced by a recorder; no printer is contacted.</summary>
internal static class PrinterSetupTests
{
    public static void Run(string root, Action<string, Action> check)
    {
        check("Setup wizard: every answer changes exactly what it should", () =>
        {
            var start = CalibrationState.Initial;
            Assert(start.Apply(BackObservation.Correct) == start, "Correct changed the state");
            Assert(start.Apply(BackObservation.UpsideDown) == start with { BackRotationDegrees = 180 }, "Upside down");
            Assert(start.Apply(BackObservation.UpsideDown).Apply(BackObservation.UpsideDown) == start, "Two turns are not a full circle");
            Assert(start.Apply(BackObservation.WrongSheet) == start with { BackOrder = PageOrder.Descending }, "Wrong sheet");
            Assert(start.Apply(BackObservation.WrongSheetUpsideDown) == start with { BackOrder = PageOrder.Descending, BackRotationDegrees = 180 }, "Wrong sheet upside down");
            var same = start.Apply(BackObservation.SameSide);
            Assert(same.FlipStack == false && same.BackOrder == PageOrder.Descending && same.BackRotationDegrees == 0, "Same side");
            Assert(same.Instructions == CalibrationState.KeepInstructions && start.Instructions == CalibrationState.FlipInstructions, "Instructions");
            Assert(start.Apply(BackObservation.UpsideDown).DescribeChangesFrom(start).Single().Contains("180°"), "Rotation not explained");
            Assert(same.DescribeChangesFrom(start).Count == 2, "Flip and order not both explained");
        });
        check("Setup wizard: saved profile is valid and reopens where it left off", () =>
        {
            var state = new CalibrationState(false, PageOrder.Descending, 180);
            var profile = state.ToProfile("HP ő & printer");
            Assert(profile.Id == CalibrationState.ProfileId && profile.PrinterModel == "HP ő & printer" && profile.FrontOrder == PageOrder.Ascending, "Profile fields");
            Assert(CalibrationState.From(profile) == state, "Saved state not recognised");
            Assert(CalibrationState.From(new PrintProfile()) == CalibrationState.Initial, "A hand-written profile was guessed at");
            var longName = state.ToProfile(new string('x', 400));
            Assert(longName.Name.Length <= 150 && longName.PrinterModel.Length == 150, "Long printer name not shortened");
        });
        check("Setup wizard: test sheet is 4 numbered A4 pages; backs follow order and rotation", () =>
        {
            string pdf = Path.Combine(root, "nyomtatóteszt.pdf");
            PrinterTestSheet.Create(pdf);
            using (var document = PdfReader.Open(pdf, PdfDocumentOpenMode.Import))
            {
                Assert(document.PageCount == 4, "Page count");
                Assert(document.Pages.Cast<PdfPage>().All(p => Math.Abs(p.Width.Point - 595) < 1 && Math.Abs(p.Height.Point - 842) < 1), "Not A4");
                Assert(document.Pages.Cast<PdfPage>().All(p => p.Contents.Elements.Count > 0), "Empty page");
            }
            using var job = PdfPrintJob.Prepare(pdf, new CalibrationState(true, PageOrder.Descending, 180).ToProfile("Printer"));
            using var backs = PdfReader.Open(job.EvenPath, PdfDocumentOpenMode.Import);
            Assert(backs.PageCount == 2 && backs.Pages.Cast<PdfPage>().All(p => p.Rotate == 180), "Back rotation");
        });
        check("Setup wizard: test sheet is created in a fresh process (font setup happens once)", () =>
        {
            string pdf = Path.Combine(root, "fresh process test sheet.pdf");
            var info = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardError = true };
            info.ArgumentList.Add("--test-sheet");
            info.ArgumentList.Add(pdf);
            using var child = System.Diagnostics.Process.Start(info)!;
            string error = child.StandardError.ReadToEnd();
            child.WaitForExit();
            Assert(child.ExitCode == 0 && File.Exists(pdf), "Test sheet failed in a fresh process: " + error);
        });
        check("Setup wizard UI: upside-down answer, check round, then saves 180° for that printer", () =>
        {
            var calls = new List<(string Printer, int[] Rotations)>();
            var store = new SettingsStore(Path.Combine(root, Guid.NewGuid() + " settings.json"));
            var library = TempLibrary(root);
            var window = new PrinterSetupWindow(store, new AppSettings(), ["DuplexPrint", "Mock A", "Mock B"], "Mock B", (printer, path, _) =>
            {
                using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
                calls.Add((printer, pdf.Pages.Cast<PdfPage>().Select(p => p.Rotate).ToArray()));
                return Task.CompletedTask;
            }, library);
            var printers = (ComboBox)window.FindName("cmbPrinter");
            Assert(printers.Items.Count == 2 && (string)printers.SelectedItem == "Mock B", "Capture printer offered or selection lost");
            Click(window, "btnStart"); PumpUntil(() => Visible(window, "panelReload"));
            Assert(((TextBlock)window.FindName("txtReload")).Text == CalibrationState.FlipInstructions, "Reload instructions");
            Click(window, "btnBacks"); PumpUntil(() => Visible(window, "panelQuestion"));
            Answer(window, "UpsideDown");
            Assert(Visible(window, "panelResult") && ((TextBlock)window.FindName("txtResult")).Text.Contains("180°"), "Correction not shown");
            Click(window, "btnResult"); PumpUntil(() => Visible(window, "panelReload"));
            Click(window, "btnBacks"); PumpUntil(() => Visible(window, "panelQuestion"));
            Answer(window, "Correct");
            Assert(!File.Exists(store.FilePath), "Saved before the user confirmed");
            Assert(window.SaveResult(), "Save failed");
            window.Close();
            Assert(calls.Count == 4 && calls.All(c => c.Printer == "Mock B"), "Wrong number of passes or printer");
            Assert(calls[0].Rotations.SequenceEqual([0, 0]) && calls[1].Rotations.SequenceEqual([0, 0]) && calls[3].Rotations.SequenceEqual([180, 180]), "Check round did not use the correction");
            var saved = store.Load(out var warning);
            Assert(warning is null && saved.PrinterName == "Mock B" && saved.Profile.BackRotationDegrees == 180 && saved.Profile.Id == "tesztelt-mock-b", "Saved settings");
            Assert(window.Result == saved, "Result differs from saved file");
            var personal = library.Personal.Single();
            Assert(personal.Id == "tesztelt-mock-b" && personal.Version == 1 && personal.Printers.Single().Status == ModelStatus.Verified &&
                   personal.Printers.Single().Tests.Single().Result == TestResult.Pass && personal.Settings.BackRotationDegrees == 180, "Personal profile from the test");
            Assert(library.ReadActive() is { Kind: ProfileKind.Personal, Id: "tesztelt-mock-b", Version: 1 }, "Active origin");
        });
        check("Setup wizard UI: a failed pass stays on its step; 'something else' repeats without changes", () =>
        {
            int attempts = 0;
            var store = new SettingsStore(Path.Combine(root, Guid.NewGuid() + " settings.json"));
            var window = new PrinterSetupWindow(store, new AppSettings(), ["Mock"], null, (_, _, _) =>
                ++attempts == 1 ? Task.FromException(new IOException("Controlled test failure")) : Task.CompletedTask, TempLibrary(root));
            Click(window, "btnStart"); PumpUntil(() => ((TextBlock)window.FindName("txtStatus")).Text.Length > 0 && ((Button)window.FindName("btnStart")).IsEnabled);
            Assert(Visible(window, "panelStart") && ((TextBlock)window.FindName("txtStatus")).Text.Contains("Controlled test failure"), "Failure not reported");
            Click(window, "btnStart"); PumpUntil(() => Visible(window, "panelReload"));
            Click(window, "btnBacks"); PumpUntil(() => Visible(window, "panelQuestion"));
            Answer(window, "Other");
            Click(window, "btnResult"); PumpUntil(() => Visible(window, "panelReload"));
            Assert(window.State == CalibrationState.Initial && attempts == 4 && !File.Exists(store.FilePath), "Repeat changed the state or saved");
            window.Close();
        });
    }

    internal static ProfileLibrary TempLibrary(string root, string? bundled = null) =>
        new ProfileLibrary(Path.Combine(root, "profiles " + Guid.NewGuid().ToString("N")), bundled ?? Path.Combine(root, "no bundled catalog.json")).Load();

    internal static bool Visible(Window window, string name) => ((UIElement)window.FindName(name)).Visibility == Visibility.Visible;

    internal static void Answer(Window window, string tag)
    {
        var grid = (UniformGrid)((StackPanel)window.FindName("panelQuestion")).Children.OfType<UniformGrid>().Single();
        Raise(grid.Children.OfType<Button>().Single(b => (string)b.Tag == tag));
    }

    internal static void Click(Window window, string name) => Raise((Button)window.FindName(name));

    internal static void Raise(Button button)
    {
        if (!button.IsEnabled) throw new InvalidOperationException("Button disabled: " + button.Name);
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private static void PumpUntil(Func<bool> condition) => ProfileWorkflowTests.PumpUntil(condition);

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
