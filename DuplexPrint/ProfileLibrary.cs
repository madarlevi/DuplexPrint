using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VirtualDuplexPrinter;

public enum ProfileKind { BuiltIn, Community, Personal, Other }

/// <summary>Where the profile in settings.json came from, so updates and revocations can be shown.</summary>
public sealed record ActiveProfile
{
    [JsonRequired] public ProfileKind Kind { get; init; } = ProfileKind.Other;
    [JsonRequired] public string Id { get; init; } = "";
    [JsonRequired] public int Version { get; init; }
}

/// <summary>
/// All profiles the app knows: the built-in one, the community catalog (the newer of the copy
/// shipped with the app and the last downloaded one) and the user's personal profiles.
/// Catalog files are only ever replaced as a whole by a newer validated download; profiles
/// from them are never edited. Changes always go to the personal folder.
/// </summary>
public sealed class ProfileLibrary
{
    private const string DownloadedCatalogName = "community-catalog.json";
    public string BundledCatalogPath { get; }
    public string Directory { get; }
    public string PersonalDirectory => Path.Combine(Directory, "Personal");
    public string DownloadedCatalogPath => Path.Combine(Directory, DownloadedCatalogName);
    private string ActiveFile => Path.Combine(Directory, "active-profile.json");

    public ProfileCatalog? Catalog { get; private set; }
    public bool CatalogIsBundled { get; private set; }
    public IReadOnlyList<ProfileDocument> Personal { get; private set; } = [];
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    public ProfileLibrary(string directory, string bundledCatalogPath)
    {
        Directory = Path.GetFullPath(directory);
        BundledCatalogPath = Path.GetFullPath(bundledCatalogPath);
    }

    public static ProfileLibrary ForApp() => new(AppPaths.ProfilesDirectory, AppPaths.BundledCatalogFile);

    public static Version AppVersion
    {
        get
        {
            var v = typeof(ProfileLibrary).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>Community profiles: the catalog's, plus the built-in one when the catalog lacks it.</summary>
    public IReadOnlyList<ProfileDocument> Community =>
        (Catalog?.Profiles ?? []).Any(p => p.Id == ProfileDocument.BuiltIn.Id)
            ? Catalog!.Profiles
            : [ProfileDocument.BuiltIn, .. Catalog?.Profiles ?? []];

    public ProfileLibrary Load()
    {
        var warnings = new List<string>();
        var bundled = TryReadCatalog(BundledCatalogPath, "a programmal érkezett profiladatbázis", warnings);
        var downloaded = TryReadCatalog(DownloadedCatalogPath, "a letöltött profiladatbázis", warnings);
        // The higher sequence is newer; an older download never hides a newer bundled catalog.
        CatalogIsBundled = downloaded is null || (bundled is not null && bundled.Sequence > downloaded.Sequence);
        Catalog = CatalogIsBundled ? bundled : downloaded;
        var personal = new List<ProfileDocument>();
        if (System.IO.Directory.Exists(PersonalDirectory))
            foreach (string file in System.IO.Directory.EnumerateFiles(PersonalDirectory, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var profile = ProfileJson.ReadProfileFile(file);
                    if (!string.Equals(Path.GetFileNameWithoutExtension(file), profile.Id, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("a fájlnév és az id eltér");
                    personal.Add(profile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                { warnings.Add($"Saját profil kihagyva ({Path.GetFileName(file)}): {ex.Message}"); }
            }
        Personal = personal;
        Warnings = warnings;
        return this;
    }

    private static ProfileCatalog? TryReadCatalog(string path, string what, List<string> warnings)
    {
        if (!File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > ProfileJson.MaxCatalogBytes) throw new InvalidDataException("túl nagy");
            return ProfileJson.ParseCatalog(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            warnings.Add($"{char.ToUpperInvariant(what[0])}{what[1..]} nem használható: {ex.Message}");
            return null;
        }
    }

    public RevokedEntry? Revocation(ProfileDocument profile) => Catalog?.FindRevocation(profile.Id, profile.Version);
    public static bool IsCompatible(ProfileDocument profile) => ProfileValidator.ParseAppVersion(profile.MinAppVersion) <= AppVersion;

    /// <summary>Search by model or name (case and accent insensitive), keeping the chosen statuses.</summary>
    public static IEnumerable<ProfileDocument> Search(IEnumerable<ProfileDocument> profiles, string? query, IReadOnlySet<ModelStatus> statuses)
    {
        string needle = Fold(query ?? "");
        return profiles
            .Where(p => p.Printers.Any(m => statuses.Contains(m.Status) && (needle.Length == 0 || Fold(m.Model).Contains(needle))) ||
                        (needle.Length > 0 && Fold(p.Name).Contains(needle) && p.Printers.Any(m => statuses.Contains(m.Status))))
            .OrderByDescending(p => p.BestStatus).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    private static string Fold(string text)
    {
        var builder = new StringBuilder();
        foreach (char c in text.Normalize(NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark && !char.IsWhiteSpace(c) && c is not '-' and not '_')
                builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }

    /// <summary>A personal id that is free, based on the wanted one.</summary>
    public string FreePersonalId(string wanted)
    {
        string baseId = ProfileValidator.IsSafeId(wanted) ? wanted : "sajat-profil";
        if (baseId.Length > 70) baseId = baseId[..70].TrimEnd('-');
        string id = baseId;
        for (int n = 2; Personal.Any(p => p.Id == id) || File.Exists(Path.Combine(PersonalDirectory, id + ".json")); n++) id = $"{baseId}-{n}";
        return id;
    }

    public ProfileDocument SavePersonal(ProfileDocument profile)
    {
        ProfileValidator.Validate(profile);
        System.IO.Directory.CreateDirectory(PersonalDirectory);
        WriteAtomic(Path.Combine(PersonalDirectory, profile.Id + ".json"), ProfileJson.Serialize(profile));
        Load();
        return profile;
    }

    public void DeletePersonal(string id)
    {
        if (!ProfileValidator.IsSafeId(id)) throw new InvalidDataException("Érvénytelen profilazonosító.");
        File.Delete(Path.Combine(PersonalDirectory, id + ".json"));
        Load();
    }

    /// <summary>Copies a profile file into the personal folder; an id already in use gets a new one.</summary>
    public ProfileDocument ImportPersonal(string path)
    {
        var profile = ProfileJson.ReadProfileFile(path);
        if (Personal.Any(p => p.Id == profile.Id) || Community.Any(p => p.Id == profile.Id))
            profile = profile with { Id = FreePersonalId(profile.Id + "-sajat") };
        return SavePersonal(profile);
    }

    public ActiveProfile? ReadActive()
    {
        try
        {
            if (!File.Exists(ActiveFile) || new FileInfo(ActiveFile).Length > 4096) return null;
            var active = JsonSerializer.Deserialize<ActiveProfile>(File.ReadAllText(ActiveFile), ActiveOptions);
            return active is not null && Enum.IsDefined(active.Kind) && (active.Kind == ProfileKind.Other || ProfileValidator.IsSafeId(active.Id)) ? active : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public void WriteActive(ActiveProfile active)
    {
        System.IO.Directory.CreateDirectory(Directory);
        WriteAtomic(ActiveFile, JsonSerializer.Serialize(active, ActiveOptions));
    }

    /// <summary>The profile settings.json uses, if it came from this library and still exists.</summary>
    public ProfileDocument? Find(ActiveProfile? active) => active?.Kind switch
    {
        ProfileKind.BuiltIn => ProfileDocument.BuiltIn,
        ProfileKind.Community => Community.FirstOrDefault(p => p.Id == active.Id),
        ProfileKind.Personal => Personal.FirstOrDefault(p => p.Id == active.Id),
        _ => null
    };

    /// <summary>A warning for the main window, if the active community profile was withdrawn or updated.</summary>
    public string? ActiveNotice()
    {
        var active = ReadActive();
        if (active?.Kind != ProfileKind.Community) return null;
        var revoked = Catalog?.FindRevocation(active.Id, active.Version);
        if (revoked is not null) return $"A használt közösségi profilt visszavonták: {revoked.Reason} Válassz másikat a Profilok ablakban.";
        var current = Community.FirstOrDefault(p => p.Id == active.Id);
        return current is not null && current.Version > active.Version
            ? $"A használt közösségi profilnak újabb változata van ({current.Version}.). A Profilok ablakban alkalmazhatod." : null;
    }

    internal void ReplaceDownloadedCatalog(string json)
    {
        System.IO.Directory.CreateDirectory(Directory);
        WriteAtomic(DownloadedCatalogPath, json);
        Load();
    }

    private static readonly JsonSerializerOptions ActiveOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<ProfileKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private static void WriteAtomic(string path, string content)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content, new UTF8Encoding(false));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

/// <summary>
/// Fetches the latest community catalog from one fixed HTTPS address. The download is size-limited,
/// fully validated and must not be older than the catalog in use before it replaces anything.
/// </summary>
public static class CatalogDownloader
{
    public const string CatalogUrl = "https://github.com/madarlevi/duplexprint-profiles/releases/latest/download/catalog.json";
    public const string RepositoryUrl = "https://github.com/madarlevi/duplexprint-profiles";

    /// <summary>Returns the new catalog, or null when the one in use is already the newest.</summary>
    public static async Task<ProfileCatalog?> UpdateAsync(ProfileLibrary library, HttpMessageHandler? handler = null, CancellationToken cancellationToken = default)
    {
        using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"DuplexPrint/{ProfileLibrary.AppVersion}");
        using var response = await client.GetAsync(CatalogUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("A profiladatbázis csak HTTPS-en tölthető le.");
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"A profiladatbázis nem tölthető le (HTTP {(int)response.StatusCode}).");
        if (response.Content.Headers.ContentLength > ProfileJson.MaxCatalogBytes)
            throw new InvalidDataException("A letöltött profiladatbázis túl nagy.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > ProfileJson.MaxCatalogBytes) throw new InvalidDataException("A letöltött profiladatbázis túl nagy.");
            buffer.Write(chunk, 0, read);
        }
        string json = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(buffer.ToArray());
        var catalog = ProfileJson.ParseCatalog(json);
        long current = library.Catalog?.Sequence ?? 0;
        if (catalog.Sequence < current)
            throw new InvalidDataException($"A letöltött profiladatbázis ({catalog.Sequence}.) régebbi a használtnál ({current}.); nem cseréltem le.");
        if (catalog.Sequence == current) return null;
        library.ReplaceDownloadedCatalog(json);
        return catalog;
    }
}
