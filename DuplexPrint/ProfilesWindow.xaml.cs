using Microsoft.Win32;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VirtualDuplexPrinter;

/// <summary>A row of the profile lists.</summary>
public sealed record ProfileRowItem(ProfileDocument Document, string Title, string Subtitle, string Badge, Brush BadgeBrush);

/// <summary>
/// The profile manager: community profiles (search, status filter, apply, Profile Assistant,
/// catalog update) and personal profiles (save, import, export, delete, submit).
/// Applying copies a profile's settings into settings.json; profile files are never changed.
/// </summary>
public partial class ProfilesWindow : Window
{
    private readonly SettingsStore store;
    private readonly ProfileLibrary library;
    private readonly IReadOnlyList<string> printers;
    private readonly string? selectedPrinter;
    private readonly Func<string, string, CancellationToken, Task>? print;
    private readonly HttpMessageHandler? handler;
    private bool updating;

    internal AppSettings Result { get; private set; }
    /// <summary>settings.json now holds another profile.</summary>
    internal bool Changed { get; private set; }

    internal ProfilesWindow(SettingsStore store, AppSettings settings, ProfileLibrary library, IEnumerable<string> printers, string? selectedPrinter,
        Func<string, string, CancellationToken, Task>? printPass = null, HttpMessageHandler? catalogHandler = null)
    {
        InitializeComponent();
        this.store = store;
        this.library = library;
        this.printers = printers.ToList();
        this.selectedPrinter = selectedPrinter;
        print = printPass;
        handler = catalogHandler;
        Result = settings;
        Refresh();
    }

    private void Refresh(string? selectPersonal = null)
    {
        var statuses = new HashSet<ModelStatus>();
        if (chkVerified.IsChecked == true) statuses.Add(ModelStatus.Verified);
        if (chkTesting.IsChecked == true) statuses.Add(ModelStatus.Testing);
        if (chkUntested.IsChecked == true) statuses.Add(ModelStatus.Untested);
        string? keep = (lstCommunity.SelectedItem as ProfileRowItem)?.Document.Id;
        lstCommunity.ItemsSource = ProfileLibrary.Search(library.Community, txtSearch.Text, statuses).Select(Row).ToList();
        lstCommunity.SelectedItem = lstCommunity.Items.Cast<ProfileRowItem>().FirstOrDefault(r => r.Document.Id == keep) ?? lstCommunity.Items.Cast<ProfileRowItem>().FirstOrDefault();
        keep = selectPersonal ?? (lstPersonal.SelectedItem as ProfileRowItem)?.Document.Id;
        lstPersonal.ItemsSource = library.Personal.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(Row).ToList();
        lstPersonal.SelectedItem = lstPersonal.Items.Cast<ProfileRowItem>().FirstOrDefault(r => r.Document.Id == keep) ?? lstPersonal.Items.Cast<ProfileRowItem>().FirstOrDefault();
        txtCatalog.Text = library.Catalog is { } catalog
            ? $"Adatbázis: {catalog.Sequence}. kiadás, {catalog.Profiles.Count} profil" + (library.CatalogIsBundled ? " (a programmal érkezett)" : " (letöltött)")
            : "Még nincs közösségi adatbázis: csak a beépített profil látszik. Frissítsd az adatbázist.";
        if (library.Warnings.Count > 0) txtStatus.Text = string.Join("\n", library.Warnings);
        UpdateDetails();
    }

    private ProfileRowItem Row(ProfileDocument p)
    {
        var revoked = library.Revocation(p);
        bool compatible = ProfileLibrary.IsCompatible(p);
        var (badge, color) = revoked is not null ? ("VISSZAVONVA", "#A43720")
            : !compatible ? ("ÚJABB PROGRAM KELL", "#A43720")
            : p.BestStatus switch
            {
                ModelStatus.Verified => ("ELLENŐRZÖTT", "#2E6B3A"),
                ModelStatus.Testing => ("TESZTELÉS ALATT", "#8A5A00"),
                _ => ("NEM TESZTELT", "#596A6C")
            };
        string models = string.Join(", ", p.Printers.Select(m => m.Model));
        return new ProfileRowItem(p, p.Name, $"{models} · {p.Version}. változat", badge, (Brush)new BrushConverter().ConvertFromString(color)!);
    }

    private ProfileDocument? Selected => (tabs.SelectedItem == tabPersonal ? lstPersonal.SelectedItem : lstCommunity.SelectedItem) is ProfileRowItem row ? row.Document : null;

    private void UpdateDetails()
    {
        var community = (lstCommunity.SelectedItem as ProfileRowItem)?.Document;
        var personal = (lstPersonal.SelectedItem as ProfileRowItem)?.Document;
        txtDetails.Text = community is null ? "Nincs a szűrésnek megfelelő profil." : Describe(community, library);
        txtPersonalDetails.Text = personal is null
            ? "Még nincs saját profilod. A Nyomtató beállítása teszt, a Profile Assistant és a „Jelenlegi beállítás mentése” készít ilyet; importálni is tudsz."
            : Describe(personal, library);
        btnApply.IsEnabled = community is not null && library.Revocation(community) is null && ProfileLibrary.IsCompatible(community);
        btnAssistant.IsEnabled = btnApply.IsEnabled;
        btnApplyPersonal.IsEnabled = btnExport.IsEnabled = btnDelete.IsEnabled = btnSubmit.IsEnabled = personal is not null;
        btnUpdate.IsEnabled = !updating;
    }

    /// <summary>Everything about a profile, as plain text.</summary>
    internal static string Describe(ProfileDocument p, ProfileLibrary library)
    {
        var text = new StringBuilder();
        text.AppendLine(p.Name).AppendLine($"Azonosító: {p.Id} · {p.Version}. változat" + (p.Authors.Count > 0 ? " · Szerző: " + string.Join(", ", p.Authors) : ""));
        if (p.BasedOn is { } basis) text.AppendLine($"Alapja: {basis.Id} ({basis.Version}. változat)");
        if (library.Revocation(p) is { } revoked) text.AppendLine().AppendLine("⚠ VISSZAVONVA: " + revoked.Reason);
        if (!ProfileLibrary.IsCompatible(p)) text.AppendLine().AppendLine($"⚠ Ehhez a profilhoz DuplexPrint {p.MinAppVersion} vagy újabb kell (most: {ProfileLibrary.AppVersion.ToString(3)}).");
        if (p.Description.Length > 0) text.AppendLine().AppendLine(p.Description);
        text.AppendLine().AppendLine("BEÁLLÍTÁSOK")
            .AppendLine("Előoldalak: " + (p.Settings.FrontOrder == PageOrder.Ascending ? "1, 3, 5…" : "…5, 3, 1") +
                        " · Hátoldalak: " + (p.Settings.BackOrder == PageOrder.Ascending ? "2, 4, 6…" : "…6, 4, 2") +
                        " · Hátoldalak forgatása: " + (p.Settings.BackRotationDegrees == 180 ? "180°" : "nincs"))
            .AppendLine("Visszahelyezés: " + p.Settings.ReinsertionInstructions);
        text.AppendLine().AppendLine("NYOMTATÓK");
        foreach (var model in p.Printers)
        {
            text.AppendLine($"• {model.Model}: " + model.Status switch
            {
                ModelStatus.Verified => "ellenőrzött",
                ModelStatus.Testing => "tesztelés alatt",
                _ => "nem tesztelt"
            });
            foreach (var test in model.Tests)
                text.AppendLine($"    {test.Date} · {test.Tester} · DuplexPrint {test.AppVersion} · {test.Pages} oldal · " +
                    (test.Result == TestResult.Pass ? "sikerült" : "nem sikerült") +
                    (test.Tray.Length > 0 ? " · " + test.Tray : "") + (test.Paper.Length > 0 ? " · " + test.Paper : "") +
                    (test.Notes.Length > 0 ? "\n    " + test.Notes.Replace("\n", " ") : ""));
        }
        return text.ToString().TrimEnd();
    }

    // The check boxes raise events while the window is still being built; the constructor refreshes then.
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (lstCommunity?.ItemsSource is not null) Refresh(); }
    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDetails();

    private void Attempt(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { txtStatus.Text = ex.Message; }
    }

    /// <summary>Copies the selected profile's settings into settings.json and remembers where they came from.</summary>
    internal void ApplySelected() => Attempt(() =>
    {
        var profile = Selected ?? throw new InvalidOperationException("Válassz profilt.");
        if (library.Revocation(profile) is { } revoked) throw new InvalidOperationException("Ezt a profilt visszavonták: " + revoked.Reason);
        if (!ProfileLibrary.IsCompatible(profile)) throw new InvalidOperationException($"Ehhez a profilhoz DuplexPrint {profile.MinAppVersion} vagy újabb kell.");
        var value = Result with { Profile = profile.ToPrintProfile() };
        store.Save(value);
        bool personal = tabs.SelectedItem == tabPersonal;
        library.WriteActive(new ActiveProfile
        {
            Kind = personal ? ProfileKind.Personal : profile.Id == ProfileDocument.BuiltIn.Id && library.Catalog?.Profiles.All(p => p.Id != profile.Id) != false ? ProfileKind.BuiltIn : ProfileKind.Community,
            Id = profile.Id, Version = profile.Version
        });
        Result = value;
        Changed = true;
        txtStatus.Text = $"Alkalmazva: {profile.Name}. A következő nyomtatástól ezt használom.";
    });

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        ApplySelected();
        if (Changed && txtStatus.Text.StartsWith("Alkalmazva", StringComparison.Ordinal)) Close();
    }

    private void BtnAssistant_Click(object sender, RoutedEventArgs e)
    {
        if (lstCommunity.SelectedItem is not ProfileRowItem row) return;
        var assistant = new PrinterSetupWindow(store, Result, printers, selectedPrinter, print, library, row.Document) { Owner = this };
        if (assistant.ShowDialog() == true && assistant.SavedProfile is { } saved)
        {
            Result = assistant.Result;
            Changed = true;
            tabs.SelectedItem = tabPersonal;
            Refresh(saved.Id);
            txtStatus.Text = $"A javított profil „{saved.Name}” néven mentve és alkalmazva. Az eredeti profil változatlan. Ha beküldöd, mások is használhatják.";
        }
    }

    private async void BtnUpdate_Click(object sender, RoutedEventArgs e) => await UpdateCatalogAsync();

    internal async Task UpdateCatalogAsync()
    {
        if (updating) return;
        updating = true;
        UpdateDetails();
        txtStatus.Text = "A közösségi adatbázis letöltése…";
        try
        {
            var catalog = await CatalogDownloader.UpdateAsync(library, handler);
            txtStatus.Text = catalog is null ? "A profiladatbázis naprakész." : $"Frissítve: {catalog.Sequence}. kiadás, {catalog.Profiles.Count} profil.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or System.Text.DecoderFallbackException)
        {
            txtStatus.Text = "A profiladatbázis nem frissült: " + ex.Message + " A meglévő profilok továbbra is használhatók.";
        }
        finally
        {
            updating = false;
            Refresh();
        }
    }

    private void BtnSaveCurrent_Click(object sender, RoutedEventArgs e) => Attempt(() =>
    {
        var current = Result.Profile;
        string model = current.PrinterModel.Trim().Length > 0 ? current.PrinterModel : Result.PrinterName;
        var document = ProfileDocument.FromPrintProfile(current with { PrinterModel = model }) with
        {
            Id = library.FreePersonalId(CalibrationState.Slug(current.Name)),
            MinAppVersion = "1.1.0",
            Description = "A beállítások ablakban megadott profil."
        };
        library.SavePersonal(document);
        tabs.SelectedItem = tabPersonal;
        Refresh(document.Id);
        txtStatus.Text = $"Mentve saját profilként: {document.Name}.";
    });

    private void BtnImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "DuplexPrint profil (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) Attempt(() =>
        {
            var imported = library.ImportPersonal(dialog.FileName);
            tabs.SelectedItem = tabPersonal;
            Refresh(imported.Id);
            txtStatus.Text = $"Importálva: {imported.Name}.";
        });
    }

    private void BtnExport_Click(object sender, RoutedEventArgs e)
    {
        if (lstPersonal.SelectedItem is not ProfileRowItem row) return;
        var dialog = new SaveFileDialog { Filter = "DuplexPrint profil (*.json)|*.json", FileName = row.Document.Id + ".json", AddExtension = true };
        if (dialog.ShowDialog(this) == true) Attempt(() => File.WriteAllText(dialog.FileName, ProfileJson.Serialize(row.Document), new UTF8Encoding(false)));
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (lstPersonal.SelectedItem is not ProfileRowItem row) return;
        if (MessageBox.Show(this, $"Törlöd a(z) „{row.Document.Name}” saját profilt? A már alkalmazott beállítás megmarad.", "DuplexPrint",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            Attempt(() => { library.DeletePersonal(row.Document.Id); Refresh(); });
    }

    private void BtnSubmit_Click(object sender, RoutedEventArgs e)
    {
        if (lstPersonal.SelectedItem is ProfileRowItem row)
            new SubmitProfileWindow(row.Document, library, Result.PrinterName) { Owner = this }.ShowDialog();
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
}
