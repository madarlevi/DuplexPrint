using System.IO;
using System.Windows;

namespace VirtualDuplexPrinter;

/// <summary>Collects the test report for a personal profile and opens the repository's submission form.</summary>
public partial class SubmitProfileWindow : Window
{
    private readonly ProfileDocument personal;
    private readonly ProfileLibrary library;
    private readonly Action<string> openBrowser;
    private readonly Action<string> copy;

    internal ProfileDocument? Built { get; private set; }

    internal SubmitProfileWindow(ProfileDocument personal, ProfileLibrary library, string? printerName,
        Action<string>? openInBrowser = null, Action<string>? copyToClipboard = null)
    {
        InitializeComponent();
        this.personal = personal;
        this.library = library;
        openBrowser = openInBrowser ?? ProfileSubmission.OpenInBrowser;
        copy = copyToClipboard ?? Clipboard.SetText;
        txtTitle.Text = $"„{personal.Name}” beküldése";
        txtName.Text = personal.Name;
        txtDescription.Text = personal.Description;
        txtId.Text = personal.Id.StartsWith("tesztelt-", StringComparison.Ordinal) ? personal.Id["tesztelt-".Length..] : personal.Id;
        var tested = personal.Printers.FirstOrDefault(p => p.Status == ModelStatus.Verified) ?? personal.Printers.FirstOrDefault();
        txtModel.Text = tested?.Model == printerName ? "" : tested?.Model ?? "";
        var original = personal.BasedOn is { } basis ? library.Catalog?.Profiles.FirstOrDefault(p => p.Id == basis.Id) : null;
        if (original is null) panelMode.Visibility = Visibility.Collapsed;
        else
        {
            rbFix.Content = $"Javításként a(z) „{original.Name}” profilhoz ({original.Version + 1}. változat)";
            rbFix.IsChecked = true;
        }
        Mode_Changed(this, new RoutedEventArgs());
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (panelId is not null) panelId.Visibility = rbFix.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    internal ProfileDocument Build()
    {
        if (!int.TryParse(txtPages.Text.Trim(), out int pages)) throw new InvalidDataException("Az oldalszám legyen egy szám (például 4).");
        var report = new SubmissionReport
        {
            GitHubUser = txtUser.Text, AsFix = rbFix.IsChecked == true, Id = txtId.Text, Name = txtName.Text, Description = txtDescription.Text,
            Model = txtModel.Text, Tray = txtTray.Text, Paper = txtPaper.Text, Pages = pages, Passed = rbPassed.IsChecked == true, Notes = txtNotes.Text,
            OtherModels = txtOtherModels.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        };
        return ProfileSubmission.Build(personal, report, library.Catalog);
    }

    private bool Check()
    {
        try
        {
            Built = Build();
            txtPreview.Text = ProfileJson.Serialize(Built);
            txtPreview.Visibility = Visibility.Visible;
            txtStatus.Text = "";
            return true;
        }
        catch (InvalidDataException ex)
        {
            txtStatus.Text = ex.Message;
            return false;
        }
    }

    private void BtnCheck_Click(object sender, RoutedEventArgs e)
    {
        if (Check()) txtStatus.Text = "A profil megfelel a szabályoknak. Ezt a JSON-t küldöd be:";
    }

    internal void Send()
    {
        if (!Check() || Built is null) return;
        try
        {
            string? url = ProfileSubmission.IssueUrl(Built);
            if (url is null)
            {
                copy(ProfileJson.Serialize(Built));
                openBrowser(ProfileSubmission.FormUrl(Built));
                txtStatus.Text = "A profil túl hosszú a címbe: a JSON a vágólapra került, illeszd be a GitHub-űrlap „Profil” mezőjébe.";
            }
            else
            {
                openBrowser(url);
                txtStatus.Text = "Megnyílt a GitHub-űrlap a böngészőben. Jelentkezz be, nézd át, és kattints a „Submit new issue” gombra.";
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            txtStatus.Text = "A böngésző nem nyílt meg: " + ex.Message;
        }
    }

    private void BtnSend_Click(object sender, RoutedEventArgs e) => Send();
    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();
}
