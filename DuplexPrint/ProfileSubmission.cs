using System.Globalization;
using System.IO;

namespace VirtualDuplexPrinter;

/// <summary>What the user tells about a profile they send to the community repository.</summary>
public sealed record SubmissionReport
{
    public string GitHubUser { get; init; } = "";
    /// <summary>Send as a new version of the profile this one is based on, instead of as a new profile.</summary>
    public bool AsFix { get; init; }
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Model { get; init; } = "";
    public string Tray { get; init; } = "";
    public string Paper { get; init; } = "";
    public int Pages { get; init; } = 4;
    public bool Passed { get; init; } = true;
    public string Notes { get; init; } = "";
    /// <summary>Further models the profile probably fits; they are listed as untested.</summary>
    public IReadOnlyList<string> OtherModels { get; init; } = [];
}

/// <summary>
/// Builds the format-2 profile for a submission and the address of the repository's issue form.
/// The app holds no token and calls no GitHub API: the user submits in the browser, with their
/// own account, and the repository's workflows validate it; a maintainer approves it.
/// </summary>
public static class ProfileSubmission
{
    public const string IssueForm = "profile-submission.yml";
    /// <summary>Browsers and GitHub accept long addresses, but stay well below common limits.</summary>
    public const int MaxUrlLength = 7500;

    public static ProfileDocument Build(ProfileDocument personal, SubmissionReport report, ProfileCatalog? catalog)
    {
        string user = report.GitHubUser.Trim().TrimStart('@');
        if (!System.Text.RegularExpressions.Regex.IsMatch(user, @"\A[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}\z"))
            throw new InvalidDataException("Add meg a GitHub-felhasználóneved (betűk, számok, kötőjel).");
        string model = report.Model.Trim();
        if (model.Length == 0) throw new InvalidDataException("Add meg a nyomtató pontos típusát (például HP LaserJet 4250tn).");
        var tested = new PrinterCompatibility
        {
            Model = model,
            Status = report.Passed ? ModelStatus.Verified : ModelStatus.Testing,
            Tests = [new ProfileTest
            {
                Date = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Tester = user,
                AppVersion = ProfileLibrary.AppVersion.ToString(3),
                Tray = report.Tray.Trim(),
                Paper = report.Paper.Trim(),
                Pages = report.Pages,
                Result = report.Passed ? TestResult.Pass : TestResult.Fail,
                Notes = report.Notes.Trim().Replace("\r\n", "\n")
            }]
        };
        string id, name, description;
        int version;
        ProfileReference? basedOn;
        var printers = new List<PrinterCompatibility> { tested };
        if (report.AsFix)
        {
            var original = personal.BasedOn is { } basis ? catalog?.Profiles.FirstOrDefault(p => p.Id == basis.Id) : null;
            if (original is null)
                throw new InvalidDataException("Javításként csak olyan saját profil küldhető be, amely egy közösségi profilból készült.");
            // A fix replaces the settings: earlier results of other models no longer apply to them.
            printers.AddRange(original.Printers.Where(p => !Same(p.Model, model)).Select(p => p with { Status = ModelStatus.Untested, Tests = [] }));
            (id, version, basedOn) = (original.Id, original.Version + 1, new ProfileReference { Id = original.Id, Version = original.Version });
            name = string.IsNullOrWhiteSpace(report.Name) ? original.Name : report.Name.Trim();
            description = report.Description.Trim().Length > 0 ? report.Description.Trim() : original.Description;
        }
        else
        {
            id = report.Id.Trim();
            if (!ProfileValidator.IsSafeId(id)) throw new InvalidDataException("Az azonosító csak kisbetűket, számokat és kötőjelet tartalmazhat (például hp-laserjet-4250-talca2).");
            if (catalog?.Profiles.Any(p => p.Id == id) == true || id == ProfileDocument.BuiltIn.Id)
                throw new InvalidDataException($"A(z) „{id}” azonosító már foglalt a közösségi profilok között. Válassz másikat, vagy küldd be javításként.");
            (version, basedOn) = (1, personal.BasedOn);
            name = report.Name.Trim();
            description = report.Description.Trim();
        }
        foreach (string other in report.OtherModels.Select(m => m.Trim()).Where(m => m.Length > 0))
            if (!printers.Any(p => Same(p.Model, other)))
                printers.Add(new PrinterCompatibility { Model = other, Status = ModelStatus.Untested, Tests = [] });
        var document = personal with
        {
            Id = id, Version = version, Name = name, Description = description.Replace("\r\n", "\n"),
            Authors = [user], MinAppVersion = "1.1.0", BasedOn = basedOn, Printers = printers
        };
        ProfileValidator.Validate(document);
        return document;
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The issue form with the profile filled in; null if the address would be too long (then paste it).</summary>
    public static string? IssueUrl(ProfileDocument profile)
    {
        string url = FormUrl(profile) + "&profile=" + Uri.EscapeDataString(ProfileJson.Serialize(profile));
        return url.Length <= MaxUrlLength ? url : null;
    }

    public static string FormUrl(ProfileDocument profile) =>
        $"{CatalogDownloader.RepositoryUrl}/issues/new?template={IssueForm}&title=" +
        Uri.EscapeDataString($"[Profil] {profile.Id} {profile.Version}. változat");

    /// <summary>Opens only addresses inside the profile repository.</summary>
    public static void OpenInBrowser(string url)
    {
        if (!url.StartsWith(CatalogDownloader.RepositoryUrl + "/", StringComparison.Ordinal))
            throw new InvalidOperationException("Csak a profilrepó címe nyitható meg.");
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
    }
}
