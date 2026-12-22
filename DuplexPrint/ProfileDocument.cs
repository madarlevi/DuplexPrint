using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VirtualDuplexPrinter;

// Community profile format 2 (docs/COMMUNITY_PROFILES.md). Data only: every value is
// shown as plain text or mapped onto the four print settings; nothing is executed.

public enum ModelStatus { Untested, Testing, Verified }
public enum TestResult { Pass, Fail }

public sealed record ProfileSettings
{
    [JsonRequired] public PageOrder FrontOrder { get; init; }
    [JsonRequired] public PageOrder BackOrder { get; init; }
    [JsonRequired] public int BackRotationDegrees { get; init; }
    [JsonRequired] public string ReinsertionInstructions { get; init; } = "";
}

public sealed record ProfileTest
{
    [JsonRequired] public string Date { get; init; } = "";
    [JsonRequired] public string Tester { get; init; } = "";
    [JsonRequired] public string AppVersion { get; init; } = "";
    public string Tray { get; init; } = "";
    public string Paper { get; init; } = "";
    [JsonRequired] public int Pages { get; init; }
    [JsonRequired] public TestResult Result { get; init; }
    public string Notes { get; init; } = "";
}

public sealed record PrinterCompatibility
{
    [JsonRequired] public string Model { get; init; } = "";
    [JsonRequired] public ModelStatus Status { get; init; }
    [JsonRequired] public IReadOnlyList<ProfileTest> Tests { get; init; } = [];
}

public sealed record ProfileReference
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public int Version { get; init; }
}

public sealed record ProfileDocument
{
    public const int CurrentFormat = 2;
    [JsonRequired] public int FormatVersion { get; init; } = CurrentFormat;
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public int Version { get; init; } = 1;
    [JsonRequired] public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    [JsonRequired] public IReadOnlyList<string> Authors { get; init; } = [];
    [JsonRequired] public string MinAppVersion { get; init; } = "1.0.0";
    public ProfileReference? BasedOn { get; init; }
    [JsonRequired] public ProfileSettings Settings { get; init; } = new();
    [JsonRequired] public IReadOnlyList<PrinterCompatibility> Printers { get; init; } = [];

    /// <summary>The best status of any listed model, for sorting and badges.</summary>
    [JsonIgnore] public ModelStatus BestStatus => Printers.Count == 0 ? ModelStatus.Untested : Printers.Max(p => p.Status);

    /// <summary>The four settings the print job uses, as the existing settings.json profile.</summary>
    public PrintProfile ToPrintProfile()
    {
        string models = string.Join(", ", Printers.Select(p => p.Model));
        var profile = new PrintProfile
        {
            Id = Id,
            Name = Name,
            PrinterModel = models.Length > 150 ? models[..149] + "…" : models,
            FrontOrder = Settings.FrontOrder,
            BackOrder = Settings.BackOrder,
            BackRotationDegrees = Settings.BackRotationDegrees,
            ReinsertionInstructions = Settings.ReinsertionInstructions
        };
        profile.Validate();
        return profile;
    }

    /// <summary>A format-1 profile (the settings window's export) as an untested format-2 profile.</summary>
    public static ProfileDocument FromPrintProfile(PrintProfile profile, string? author = null) => new()
    {
        Id = profile.Id,
        Name = profile.Name,
        Authors = string.IsNullOrWhiteSpace(author) ? [] : [author],
        Settings = new ProfileSettings
        {
            FrontOrder = profile.FrontOrder, BackOrder = profile.BackOrder,
            BackRotationDegrees = profile.BackRotationDegrees, ReinsertionInstructions = profile.ReinsertionInstructions
        },
        Printers = [new PrinterCompatibility { Model = string.IsNullOrWhiteSpace(profile.PrinterModel) ? "Ismeretlen nyomtató" : profile.PrinterModel.Trim() }]
    };

    /// <summary>The profile built into the app: the author's original HP LaserJet 4250tn workflow.</summary>
    public static ProfileDocument BuiltIn { get; } = FromPrintProfile(new PrintProfile(), "madarlevi") with
    {
        Description = "A szerző eredeti munkamenete: páratlan oldalak növekvő, páros oldalak növekvő sorrendben. A tálca nincs megadva; fizikai teszt még nincs rögzítve."
    };
}

public sealed record RevokedEntry
{
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public int UpToVersion { get; init; }
    [JsonRequired] public string Reason { get; init; } = "";
}

public sealed record ProfileCatalog
{
    [JsonRequired] public int FormatVersion { get; init; } = ProfileDocument.CurrentFormat;
    [JsonRequired] public long Sequence { get; init; }
    [JsonRequired] public string GeneratedAt { get; init; } = "";
    [JsonRequired] public IReadOnlyList<ProfileDocument> Profiles { get; init; } = [];
    [JsonRequired] public IReadOnlyList<RevokedEntry> Revoked { get; init; } = [];

    public RevokedEntry? FindRevocation(string id, int version) =>
        Revoked.FirstOrDefault(r => r.Id == id && version <= r.UpToVersion);
}

/// <summary>Reading, writing and checking format-2 profiles and catalogs.</summary>
public static class ProfileJson
{
    public const int MaxProfileBytes = 64 * 1024;
    public const int MaxCatalogBytes = 2 * 1024 * 1024;

    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
        // An absent basedOn is left out, as in the files of the profile repository.
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        // Non-ASCII stays readable in files people review on GitHub.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters =
        {
            new JsonStringEnumConverter<PageOrder>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<ModelStatus>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<TestResult>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
        }
    };

    public static string Serialize(ProfileDocument profile) => JsonSerializer.Serialize(profile, Options);
    public static string Serialize(ProfileCatalog catalog) => JsonSerializer.Serialize(catalog, Options);

    public static ProfileDocument ParseProfile(string json)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxProfileBytes) throw new InvalidDataException("A profil túl nagy (legfeljebb 64 KiB).");
        var profile = Deserialize<ProfileDocument>(json, "profil");
        ProfileValidator.Validate(profile);
        return profile;
    }

    public static ProfileCatalog ParseCatalog(string json)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxCatalogBytes) throw new InvalidDataException("A profiladatbázis túl nagy (legfeljebb 2 MiB).");
        var catalog = Deserialize<ProfileCatalog>(json, "profiladatbázis");
        ProfileValidator.Validate(catalog);
        return catalog;
    }

    /// <summary>A profile file of either format: format 2, or a format-1 export of the settings window.</summary>
    public static ProfileDocument ReadProfileFile(string path)
    {
        if (new FileInfo(path).Length > MaxProfileBytes) throw new InvalidDataException("A profilfájl túl nagy (legfeljebb 64 KiB).");
        string json = File.ReadAllText(path);
        bool format2;
        try
        {
            using var document = JsonDocument.Parse(json);
            format2 = document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("formatVersion", out _);
        }
        catch (JsonException ex) { throw new InvalidDataException("A profilfájl nem érvényes JSON: " + ex.Message, ex); }
        if (format2) return ParseProfile(json);
        PrintProfile legacy;
        try { legacy = SettingsStore.ImportProfile(path); }
        catch (JsonException ex) { throw new InvalidDataException("A profilfájl nem DuplexPrint-profil: " + ex.Message, ex); }
        var converted = ProfileDocument.FromPrintProfile(legacy);
        ProfileValidator.Validate(converted);
        return converted;
    }

    private static T Deserialize<T>(string json, string what)
    {
        try { return JsonSerializer.Deserialize<T>(json, Options) ?? throw new InvalidDataException($"Üres {what}."); }
        catch (JsonException ex) { throw new InvalidDataException($"Hibás {what}: {ex.Message}", ex); }
    }
}

/// <summary>The format-2 rules. scripts/validate.py in the profile repository checks the same.</summary>
public static partial class ProfileValidator
{
    [GeneratedRegex(@"\A[a-z0-9]+(?:-[a-z0-9]+)*\z")] private static partial Regex IdPattern();
    [GeneratedRegex(@"\A(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\z")] private static partial Regex VersionPattern();

    public static void Validate(ProfileDocument p)
    {
        var errors = new List<string>();
        void Fail(string message) => errors.Add(message);
        if (p.FormatVersion != ProfileDocument.CurrentFormat) Fail("formatVersion: csak a 2-es formátum támogatott");
        if (p.Id is null || p.Id.Length > 80 || !IdPattern().IsMatch(p.Id)) Fail("id: kisbetűk, számok és kötőjel, legfeljebb 80 karakter");
        if (p.Version is < 1 or > 1_000_000) Fail("version: 1 és 1000000 közötti egész");
        Text(p.Name, "name", 1, 150, false, Fail);
        Text(p.Description, "description", 0, 1000, true, Fail);
        if (p.Authors is null || p.Authors.Count > 10) Fail("authors: legfeljebb 10 név");
        else foreach (var author in p.Authors) Text(author, "authors", 1, 60, false, Fail);
        if (p.MinAppVersion is null || !VersionPattern().IsMatch(p.MinAppVersion)) Fail("minAppVersion: major.minor.patch alakú verzió");
        if (p.BasedOn is { } basis && (basis.Id is null || !IdPattern().IsMatch(basis.Id) || basis.Id.Length > 80 || basis.Version < 1))
            Fail("basedOn: érvényes id és version kell");
        if (p.Settings is null) Fail("settings: hiányzik");
        else
        {
            if (!Enum.IsDefined(p.Settings.FrontOrder) || !Enum.IsDefined(p.Settings.BackOrder)) Fail("settings: ismeretlen sorrend");
            if (p.Settings.BackRotationDegrees is not (0 or 180)) Fail("settings.backRotationDegrees: 0 vagy 180");
            Text(p.Settings.ReinsertionInstructions, "settings.reinsertionInstructions", 1, 2500, true, Fail);
        }
        if (p.Printers is null || p.Printers.Count is < 1 or > 20) Fail("printers: 1–20 nyomtatómodell");
        else
        {
            if (p.Printers.Select(m => m.Model?.Trim().ToLowerInvariant()).Distinct().Count() != p.Printers.Count) Fail("printers: minden modell csak egyszer szerepelhet");
            foreach (var model in p.Printers) ValidateModel(model, Fail);
        }
        if (errors.Count > 0) throw new InvalidDataException("Érvénytelen profil" + (IdPattern().IsMatch(p.Id ?? "") ? $" ({p.Id})" : "") + ":\n• " + string.Join("\n• ", errors));
    }

    private static void ValidateModel(PrinterCompatibility model, Action<string> fail)
    {
        Text(model.Model, "printers.model", 1, 150, false, fail);
        if (!Enum.IsDefined(model.Status)) fail("printers.status: verified, testing vagy untested");
        if (model.Tests is null || model.Tests.Count > 20) { fail("printers.tests: legfeljebb 20 teszt"); return; }
        foreach (var test in model.Tests)
        {
            if (!DateOnly.TryParseExact(test.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                date > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1) || date.Year < 2020)
                fail("tests.date: létező dátum ÉÉÉÉ-HH-NN alakban");
            Text(test.Tester, "tests.tester", 1, 60, false, fail);
            if (test.AppVersion is null || !VersionPattern().IsMatch(test.AppVersion)) fail("tests.appVersion: major.minor.patch");
            Text(test.Tray, "tests.tray", 0, 80, false, fail);
            Text(test.Paper, "tests.paper", 0, 80, false, fail);
            if (test.Pages is < 1 or > 1000) fail("tests.pages: 1–1000");
            if (!Enum.IsDefined(test.Result)) fail("tests.result: pass vagy fail");
            Text(test.Notes, "tests.notes", 0, 500, true, fail);
        }
        // Only real tests earn a status: Verified needs a passed test of this very model.
        if (model.Status == ModelStatus.Verified && !model.Tests.Any(t => t.Result == TestResult.Pass))
            fail($"„{model.Model}”: verified állapothoz legalább egy sikeres (pass) teszt kell ezen a modellen");
        if (model.Status == ModelStatus.Testing && model.Tests.Count == 0)
            fail($"„{model.Model}”: testing állapothoz legalább egy teszt kell");
    }

    public static void Validate(ProfileCatalog catalog)
    {
        if (catalog.FormatVersion != ProfileDocument.CurrentFormat) throw new InvalidDataException("A profiladatbázis formátuma nem támogatott.");
        if (catalog.Sequence < 1) throw new InvalidDataException("A profiladatbázis sorszáma érvénytelen.");
        if (!DateTimeOffset.TryParse(catalog.GeneratedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _))
            throw new InvalidDataException("A profiladatbázis dátuma érvénytelen.");
        if (catalog.Profiles is null || catalog.Profiles.Count > 2000 || catalog.Revoked is null || catalog.Revoked.Count > 2000)
            throw new InvalidDataException("A profiladatbázis túl sok elemet tartalmaz.");
        foreach (var profile in catalog.Profiles) Validate(profile);
        if (catalog.Profiles.Select(p => p.Id).Distinct().Count() != catalog.Profiles.Count)
            throw new InvalidDataException("A profiladatbázisban egy azonosító többször szerepel.");
        foreach (var revoked in catalog.Revoked)
        {
            var problems = new List<string>();
            if (revoked.Id is null || !IdPattern().IsMatch(revoked.Id) || revoked.Id.Length > 80) problems.Add("id");
            if (revoked.UpToVersion < 1) problems.Add("upToVersion");
            Text(revoked.Reason, "reason", 1, 500, true, problems.Add);
            if (problems.Count > 0) throw new InvalidDataException("Érvénytelen visszavonási bejegyzés: " + string.Join(", ", problems));
        }
    }

    public static bool IsSafeId(string? id) => id is not null && id.Length <= 80 && IdPattern().IsMatch(id);

    public static Version ParseAppVersion(string value) => VersionPattern().IsMatch(value ?? "")
        ? Version.Parse(value!) : throw new InvalidDataException("Érvénytelen verziószám: " + value);

    /// <summary>Plain text only: no control characters; line breaks only where a paragraph makes sense.</summary>
    private static void Text(string? value, string field, int min, int max, bool multiline, Action<string> fail)
    {
        if (value is null) { fail($"{field}: hiányzik"); return; }
        if (value.Trim().Length < min || value.Length > max) { fail($"{field}: {min}–{max} karakter"); return; }
        if (value.Any(c => char.IsControl(c) && !(multiline && c == '\n')) || value.Any(c => c is '\u2028' or '\u2029' or '\u202E' or '\u202D'))
            fail($"{field}: nem tartalmazhat vezérlőkaraktert");
    }
}
