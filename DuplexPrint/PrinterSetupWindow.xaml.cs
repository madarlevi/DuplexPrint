using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace VirtualDuplexPrinter;

/// <summary>
/// Prints a two-sheet test, asks what came out and works out the reload instructions, the
/// back order and the back rotation for the chosen printer. Saved only when the test passes.
/// <para>
/// As the Profile Assistant it starts from a profile that did not work: it first asks what went
/// wrong, changes the settings, checks them with the test sheets, and saves the result as a new
/// personal profile. The original profile is never changed.
/// </para>
/// </summary>
public partial class PrinterSetupWindow : Window
{
    private readonly SettingsStore store;
    private readonly AppSettings settings;
    private readonly ProfileLibrary library;
    private readonly ProfileDocument? source;
    private readonly Func<string, string, CancellationToken, Task> print;
    private readonly string workDirectory;
    private readonly string testPdf;
    private CalibrationState state;
    private PdfPrintJob? job;
    private string? printer;
    private int round;
    private bool busy;
    private bool succeeded;
    private bool askingProblem;
    private CancellationTokenSource? cancellation;

    internal AppSettings Result { get; private set; }
    internal ProfileDocument? SavedProfile { get; private set; }
    internal CalibrationState State => state;
    internal bool IsAssistant => source is not null;

    internal PrinterSetupWindow(SettingsStore store, AppSettings settings, IEnumerable<string> printers, string? selectedPrinter,
        Func<string, string, CancellationToken, Task>? printPass = null, ProfileLibrary? library = null, ProfileDocument? assistantFor = null)
    {
        InitializeComponent();
        this.store = store;
        this.settings = Result = settings;
        this.library = library ?? ProfileLibrary.ForApp().Load();
        source = assistantFor;
        print = printPass ?? WindowsPdfPrinter.PrintAsync;
        state = source is null ? CalibrationState.From(settings.Profile) : CalibrationState.ForAssistant(source.ToPrintProfile());
        var list = printers.Where(p => !AppPaths.IsCapturePrinter(p)).ToList();
        cmbPrinter.ItemsSource = list;
        cmbPrinter.SelectedItem = list.Contains(selectedPrinter ?? "") ? selectedPrinter : list.FirstOrDefault();
        if (list.Count == 0) txtStatus.Text = "Nincs telepített nyomtató. Telepíts egyet, majd nyisd meg újra az ablakot.";
        string title = "Állítsuk be a nyomtatódat.";
        if (source is not null)
        {
            Title = "DuplexPrint · Profile Assistant";
            title = "Javítsuk ki a profilt.";
            txtStartIntro.Text = $"A(z) „{source.Name}” profil nem működött jól. Elmondod, mi lett rossz, én módosítom a beállítást, " +
                "aztán egy kétlapos teszttel ellenőrizzük. Az eredeti profil változatlan marad: a javítás új, saját profilként mentődik.";
            paperHint.Visibility = Visibility.Collapsed;
            btnStart.Content = "Tovább a hibához  →";
        }
        workDirectory = Directory.CreateTempSubdirectory("DuplexPrint-setup-").FullName;
        testPdf = Path.Combine(workDirectory, "DuplexPrint nyomtatóteszt.pdf");
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            job?.Dispose();
            try { Directory.Delete(workDirectory, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
        SetControls();
        ShowPanel(panelStart, 1, title);
    }

    private void ShowPanel(StackPanel panel, int step, string title)
    {
        foreach (var each in new[] { panelStart, panelReload, panelQuestion, panelFlip, panelResult })
            each.Visibility = each == panel ? Visibility.Visible : Visibility.Collapsed;
        string name = IsAssistant ? "PROFILE ASSISTANT" : "NYOMTATÓ BEÁLLÍTÁSA";
        txtStep.Text = step > 0 ? $"{name} · {step} / 3" : name;
        txtTitle.Text = title;
        txtRound.Text = round > 1 ? $"{round}. teszt" : "";
    }

    private async void BtnStart_Click(object sender, RoutedEventArgs e)
    {
        printer = cmbPrinter.SelectedItem as string;
        if (printer is null) { txtStatus.Text = "Válassz nyomtatót."; return; }
        SetControls();
        if (IsAssistant)
        {
            askingProblem = true;
            optCorrect.Visibility = Visibility.Collapsed;
            txtQuestionIntro.Text = "Vedd elő a rosszul sikerült nyomtatást. Fogd meg az első lapot úgy, hogy az 1. oldal álljon egyenesen, " +
                "és fordítsd át jobbról balra, mint egy könyv lapját. A képeken a 2-es a dokumentumod 2. oldala, a 4-es bármely más oldala. " +
                "Melyik hasonlít a hátoldalára?";
            ShowPanel(panelQuestion, 2, "Mi lett rossz?");
            return;
        }
        await PrintFrontsAsync();
    }

    private async Task PrintFrontsAsync()
    {
        round++;
        job?.Dispose();
        job = null;
        bool sent = await RunAsync(async token =>
        {
            if (!File.Exists(testPdf)) await Task.Run(() => PrinterTestSheet.Create(testPdf), token);
            var profile = state.ToProfile(printer!);
            job = await Task.Run(() => PdfPrintJob.Prepare(testPdf, profile), token);
            await print(printer!, job.OddPath, token);
        });
        if (!sent) { round--; return; }
        txtReload.Text = state.Instructions;
        ShowPanel(panelReload, 2, "Most tedd vissza a papírt.");
    }

    private async void BtnBacks_Click(object sender, RoutedEventArgs e)
    {
        if (job is null) return;
        if (await RunAsync(token => print(printer!, job.EvenPath, token)))
        {
            askingProblem = false;
            optCorrect.Visibility = Visibility.Visible;
            txtQuestionIntro.Text = "Várd meg, amíg mindkét lap kijön. Vedd kézbe azt a lapot, amelyiken a nagy 1-es van, úgy, hogy a nyíl felfelé mutasson. " +
                "Fordítsd át jobbról balra, mint egy könyv lapját. Melyik képhez hasonlít a hátoldala?";
            ShowPanel(panelQuestion, 3, "Mi van az 1-es lap hátoldalán?");
        }
    }

    private void Observation_Click(object sender, RoutedEventArgs e)
    {
        if (busy || sender is not Button { Tag: string tag }) return;
        txtStatus.Text = "";
        if (tag == "Other")
        {
            succeeded = false;
            txtResult.Text = askingProblem
                ? "Ezt nem tudom beállítással kijavítani: elakadás, hiányzó vagy gyűrött lap esetén a nyomtatót kell ellenőrizni. " +
                  "Ha a párosítás vagy az irány is rossz volt, lépj vissza a Mégse gombbal, és válaszd az ahhoz illő képet. A teszttel most is megnézheted, mi a helyzet."
                : "Semmi gond, ismételjük meg. Nézd meg a Windows nyomtatási sorát, és ha elakadt papír, vedd ki. " +
                  "Dobd ki a tesztlapokat, és tegyél be 2 új lapot ugyanabba a tálcába.";
            btnResult.Content = "Teszt nyomtatása  →";
            ShowPanel(panelResult, 0, askingProblem ? "Ellenőrizzük teszttel." : "Kezdjük újra.");
            return;
        }
        var observation = Enum.Parse<BackObservation>(tag);
        if (observation == BackObservation.Correct)
        {
            succeeded = true;
            txtResult.Text = $"Az 1-es lap hátoldalán egyenesen áll a 2-es: a(z) „{printer}” nyomtatóval jó a kétoldalas nyomtatás.\n\n" +
                "Ezt jegyzem meg:\n" +
                "•  Visszatételkor: " + (state.FlipStack switch
                {
                    true => "fordítsd át a köteget, mint egy könyv lapját.",
                    false => "ne fordítsd át a köteget: a nyomtatott oldal maradjon felül.",
                    null => "a profil eredeti útmutatója szerint."
                }) + "\n" +
                "•  Hátoldalak sorrendje: " + (state.BackOrder == PageOrder.Ascending ? "növekvő (2, 4, 6…)." : "fordított (…6, 4, 2).") + "\n" +
                "•  Hátoldalak forgatása: " + (state.BackRotationDegrees == 180 ? "180°." : "nincs.") + "\n\n" +
                (IsAssistant ? "Új saját profilként mentem, az eredeti profil változatlan marad. A Profilok ablakban be is küldheted a javítást."
                             : "A második adag előtt mindig kiírom, hogyan tedd vissza a papírt. A beállítás a saját profiljaid közé is bekerül.");
            btnResult.Content = "Mentés és bezárás";
            ShowPanel(panelResult, 0, IsAssistant ? "Kész, a javítás működik." : "Kész, a nyomtatód be van állítva.");
            return;
        }
        if (observation == BackObservation.SameSide && state.FlipStack is null)
        {
            ShowPanel(panelFlip, 0, "Még egy kérdés.");
            return;
        }
        Correct(observation);
    }

    private void Flip_Click(object sender, RoutedEventArgs e)
    {
        if (busy || sender is not Button { Tag: string tag }) return;
        state = state.WithKnownFlip(tag == "True");
        Correct(BackObservation.SameSide);
    }

    private void Correct(BackObservation observation)
    {
        var previous = state;
        state = state.Apply(observation);
        succeeded = false;
        txtResult.Text = "Megvan, mit kell másképp csinálni:\n\n" + string.Join("\n", state.DescribeChangesFrom(previous).Select(c => "•  " + c)) +
            "\n\nNézzük meg egy ellenőrző teszttel, hogy most jó-e. " + (askingProblem ? "Tegyél be 2 üres lapot abba a tálcába, amelyikből nyomtatsz." :
            "Dobd ki a mostani tesztlapokat, és tegyél be 2 új lapot ugyanabba a tálcába.") +
            (round >= 3 ? "\n\nHa többszöri próbára sem jön ki, a Beállításokban kézzel is megadhatod a sorrendet és a forgatást." : "");
        btnResult.Content = "Ellenőrző teszt nyomtatása  →";
        ShowPanel(panelResult, 0, "Javítottam a beállítást.");
    }

    private async void BtnResult_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (!succeeded)
        {
            await PrintFrontsAsync();
            return;
        }
        if (SaveResult()) DialogResult = true;
    }

    /// <summary>
    /// Stores the tested settings: in settings.json for the tested printer, and as a personal profile
    /// (the setup's own one for that printer, or a new corrected copy from the assistant).
    /// </summary>
    internal bool SaveResult()
    {
        if (!succeeded || printer is null) return false;
        try
        {
            ProfileDocument document;
            if (source is null)
            {
                string id = "tesztelt-" + CalibrationState.Slug(printer);
                int version = (library.Personal.FirstOrDefault(p => p.Id == id)?.Version ?? 0) + 1;
                document = state.ToDocument(printer, id, version, state.ToProfile(printer).Name, null,
                    "A DuplexPrint nyomtatóbeállító varázsló sikeres tesztje alapján.");
            }
            else
            {
                string name = source.Name.Length > 140 ? source.Name[..140] : source.Name;
                document = state.ToDocument(printer, library.FreePersonalId(source.Id + "-javitott"), 1, name + " · javított",
                    new ProfileReference { Id = source.Id, Version = source.Version },
                    $"A(z) „{name}” ({source.Version}. változat) javítása a Profile Assistanttel.");
            }
            var value = settings with { PrinterName = printer, Profile = document.ToPrintProfile() };
            store.Save(value);
            library.SavePersonal(document);
            library.WriteActive(new ActiveProfile { Kind = ProfileKind.Personal, Id = document.Id, Version = document.Version });
            Result = value;
            SavedProfile = document;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            txtStatus.Text = "A beállítás nem menthető: " + ex.Message;
            return false;
        }
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();

    private async Task<bool> RunAsync(Func<CancellationToken, Task> action)
    {
        busy = true;
        using var tokens = new CancellationTokenSource();
        cancellation = tokens;
        txtStatus.Text = "";
        SetControls();
        try
        {
            await action(tokens.Token);
            return true;
        }
        catch (Exception ex)
        {
            txtStatus.Text = tokens.IsCancellationRequested ? "A nyomtatás megszakítva."
                : "A nyomtatás nem sikerült: " + ex.Message + " Ellenőrizd a nyomtatót és a Windows nyomtatási sorát, majd próbáld újra.";
            return false;
        }
        finally
        {
            busy = false;
            cancellation = null;
            SetControls();
        }
    }

    private void SetControls()
    {
        progress.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        btnStart.IsEnabled = btnBacks.IsEnabled = btnResult.IsEnabled = !busy;
        btnStart.IsEnabled &= cmbPrinter.Items.Count > 0;
        cmbPrinter.IsEnabled = !busy && printer is null;
        panelQuestion.IsEnabled = panelFlip.IsEnabled = !busy;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        // Stop the print worker first; the test files are deleted only after it has exited.
        if (!busy) return;
        e.Cancel = true;
        cancellation?.Cancel();
        txtStatus.Text = "A nyomtatás megszakítása folyamatban...";
    }
}
