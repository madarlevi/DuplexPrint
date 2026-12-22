using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using VirtualDuplexPrinter;

/// <summary>Community profiles: format 2, catalog, library, download, submission, profile manager and assistant. No network, no printer.</summary>
internal static class CommunityProfileTests
{
    private static readonly ProfileTest Passed = new()
    {
        Date = "2026-12-20", Tester = "tester", AppVersion = "1.1.0", Tray = "2. tálca", Paper = "A4", Pages = 4, Result = TestResult.Pass, Notes = "jó"
    };

    internal static ProfileDocument Sample(string id, int version = 1, ModelStatus status = ModelStatus.Verified, string model = "HP LaserJet 4250tn",
        string instructions = "Fordítsd meg a köteget úgy, hogy az írás felül legyen.") => new()
    {
        Id = id, Version = version, Name = $"Minta {id}", Authors = ["tester"], MinAppVersion = "1.1.0",
        Settings = new ProfileSettings { FrontOrder = PageOrder.Ascending, BackOrder = PageOrder.Descending, BackRotationDegrees = 180, ReinsertionInstructions = instructions },
        Printers = [new PrinterCompatibility { Model = model, Status = status, Tests = status == ModelStatus.Untested ? [] : [Passed] }]
    };

    internal static ProfileCatalog Catalog(long sequence, params ProfileDocument[] profiles) => new()
    {
        Sequence = sequence, GeneratedAt = "2026-12-22T10:00:00Z", Profiles = profiles, Revoked = []
    };

    public static void Run(string root, Action<string, Action> check)
    {
        check("Profiles: format 2 round-trips; the built-in profile is valid and untested", () =>
        {
            var sample = Sample("hp-laserjet-4250-talca2");
            var parsed = ProfileJson.ParseProfile(ProfileJson.Serialize(sample));
            Assert(ProfileJson.Serialize(parsed) == ProfileJson.Serialize(sample), "Round trip changed the profile");
            Assert(ProfileJson.Serialize(sample).Contains("\"backOrder\": \"descending\"") && ProfileJson.Serialize(sample).Contains("tálca"), "Readable JSON");
            ProfileValidator.Validate(ProfileDocument.BuiltIn);
            Assert(ProfileDocument.BuiltIn.BestStatus == ModelStatus.Untested && ProfileDocument.BuiltIn.ToPrintProfile() == new PrintProfile() with { PrinterModel = "HP LaserJet 4250tn" }, "Built-in");
        });
        check("Profiles: Verified needs a passed test of that model; bad data is rejected", () =>
        {
            var good = Sample("minta");
            string json = ProfileJson.Serialize(good);
            Reject(good with { Printers = [good.Printers[0] with { Tests = [Passed with { Result = TestResult.Fail }] }] }, "verified");
            Reject(good with { Printers = [good.Printers[0] with { Status = ModelStatus.Verified, Tests = [] }] }, "verified");
            Reject(good with { Printers = [good.Printers[0] with { Status = ModelStatus.Testing, Tests = [] }] }, "testing");
            Reject(good with { Id = "Rossz ID" }, "id");
            Reject(good with { Settings = good.Settings with { BackRotationDegrees = 90 } }, "backRotation");
            Reject(good with { Name = "név\u0007csengő" }, "vezérlő");
            Reject(good with { MinAppVersion = "1.1" }, "minAppVersion");
            Reject(good with { Printers = [good.Printers[0], good.Printers[0] with { Model = " hp laserjet 4250TN " }] }, "egyszer");
            Reject(good with { Printers = [.. Enumerable.Range(1, 21).Select(i => good.Printers[0] with { Model = "M" + i })] }, "1–20");
            Reject(good with { Printers = [good.Printers[0] with { Tests = [Passed with { Date = "2026-02-30" }] }] }, "dátum");
            ExpectFailure(() => ProfileJson.ParseProfile(json.Replace("\"version\": 1,", "\"version\": 1, \"script\": \"calc.exe\",")));
            ExpectFailure(() => ProfileJson.ParseProfile(json.Replace("\"version\": 1,", "\"version\": 1, \"version\": 2,")));
            ExpectFailure(() => ProfileJson.ParseProfile(json.Replace("\"verified\"", "1")));
            ExpectFailure(() => ProfileJson.ParseProfile(json[..^20]));
            ExpectFailure(() => ProfileJson.ParseProfile(json.Replace("\"jó\"", "\"" + new string('x', 70_000) + "\"")));
        });
        check("Profiles: a format-1 export imports as an untested format-2 profile", () =>
        {
            string path = Path.Combine(root, "régi export.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new PrintProfile { Id = "regi-profil", PrinterModel = "" }, SettingsStore.JsonOptions));
            var profile = ProfileJson.ReadProfileFile(path);
            Assert(profile.Id == "regi-profil" && profile.Printers.Single() is { Status: ModelStatus.Untested, Model: "Ismeretlen nyomtató" }, "Legacy import");
        });
        check("Catalog: duplicates, bad revocations and wrong format are rejected", () =>
        {
            var catalog = Catalog(3, Sample("a"), Sample("b")) with { Revoked = [new RevokedEntry { Id = "a", UpToVersion = 1, Reason = "Rossz sorrend." }] };
            var parsed = ProfileJson.ParseCatalog(ProfileJson.Serialize(catalog));
            Assert(parsed.FindRevocation("a", 1)?.Reason == "Rossz sorrend." && parsed.FindRevocation("a", 2) is null && parsed.FindRevocation("b", 1) is null, "Revocation lookup");
            ExpectFailure(() => ProfileValidator.Validate(Catalog(3, Sample("a"), Sample("a", 2))));
            ExpectFailure(() => ProfileValidator.Validate(catalog with { Revoked = [new RevokedEntry { Id = "a", UpToVersion = 0, Reason = "x" }] }));
            ExpectFailure(() => ProfileValidator.Validate(catalog with { FormatVersion = 3 }));
            ExpectFailure(() => ProfileValidator.Validate(catalog with { Sequence = 0 }));
        });
        check("Library: newer catalog wins, invalid files are skipped with a warning, built-in always listed", () =>
        {
            string bundled = Path.Combine(root, Guid.NewGuid() + " bundled.json");
            File.WriteAllText(bundled, ProfileJson.Serialize(Catalog(5, Sample("bundled-only"))));
            var library = PrinterSetupTests.TempLibrary(root, bundled);
            Assert(library.CatalogIsBundled && library.Community.Select(p => p.Id).SequenceEqual([ProfileDocument.BuiltIn.Id, "bundled-only"]), "Bundled catalog");
            Directory.CreateDirectory(library.Directory);
            File.WriteAllText(library.DownloadedCatalogPath, ProfileJson.Serialize(Catalog(4, Sample("older-download"))));
            Assert(library.Load().CatalogIsBundled, "Older download hid the bundled catalog");
            File.WriteAllText(library.DownloadedCatalogPath, ProfileJson.Serialize(Catalog(6, Sample("newer-download"))));
            Assert(!library.Load().CatalogIsBundled && library.Community.Any(p => p.Id == "newer-download"), "Newer download not used");
            File.WriteAllText(library.DownloadedCatalogPath, "{ broken");
            Assert(library.Load().CatalogIsBundled && library.Warnings.Count == 1, "Broken download not reported");
            Directory.CreateDirectory(library.PersonalDirectory);
            File.WriteAllText(Path.Combine(library.PersonalDirectory, "rossz.json"), "{}");
            File.WriteAllText(Path.Combine(library.PersonalDirectory, "mas-nev.json"), ProfileJson.Serialize(Sample("nem-egyezik")));
            Assert(library.Load().Personal.Count == 0 && library.Warnings.Count == 3, "Invalid personal files not skipped");
        });
        check("Library: personal profiles save, import with a free id, delete; search ignores accents and filters status", () =>
        {
            var library = PrinterSetupTests.TempLibrary(root);
            library.SavePersonal(Sample("sajat"));
            Assert(library.FreePersonalId("sajat") == "sajat-2" && library.FreePersonalId("Nem Jó") == "sajat-profil", "Free id");
            string file = Path.Combine(root, Guid.NewGuid() + ".json");
            File.WriteAllText(file, ProfileJson.Serialize(Sample("sajat")));
            Assert(library.ImportPersonal(file).Id == "sajat-sajat" && library.Personal.Count == 2, "Import collision");
            library.DeletePersonal("sajat");
            Assert(library.Personal.Single().Id == "sajat-sajat", "Delete");
            ExpectFailure(() => library.DeletePersonal("..\\settings"));
            var all = new HashSet<ModelStatus>(Enum.GetValues<ModelStatus>());
            var list = new[] { Sample("a", model: "Brother HL-L2350DW"), Sample("b", status: ModelStatus.Untested, model: "Épson EcoTank L3150") };
            Assert(ProfileLibrary.Search(list, "epson", all).Single().Id == "b", "Accent-insensitive model search");
            Assert(ProfileLibrary.Search(list, "hl l2350", all).Single().Id == "a", "Spacing-insensitive search");
            Assert(ProfileLibrary.Search(list, "", new HashSet<ModelStatus> { ModelStatus.Verified }).Single().Id == "a", "Status filter");
            Assert(!ProfileLibrary.IsCompatible(Sample("x") with { MinAppVersion = "99.0.0" }) && ProfileLibrary.IsCompatible(Sample("y")), "Compatibility");
        });
        check("Library: the main window is told when the active community profile is revoked or updated", () =>
        {
            string bundled = Path.Combine(root, Guid.NewGuid() + " bundled.json");
            File.WriteAllText(bundled, ProfileJson.Serialize(Catalog(1, Sample("kozossegi", 2))));
            var library = PrinterSetupTests.TempLibrary(root, bundled);
            library.WriteActive(new ActiveProfile { Kind = ProfileKind.Community, Id = "kozossegi", Version = 1 });
            Assert(library.ActiveNotice()?.Contains("újabb változata") == true, "Update not noticed");
            File.WriteAllText(bundled, ProfileJson.Serialize(Catalog(2, Sample("kozossegi", 2)) with { Revoked = [new RevokedEntry { Id = "kozossegi", UpToVersion = 1, Reason = "Hibás." }] }));
            Assert(library.Load().ActiveNotice()?.Contains("visszavonták: Hibás.") == true, "Revocation not noticed");
            library.WriteActive(new ActiveProfile { Kind = ProfileKind.Community, Id = "kozossegi", Version = 2 });
            Assert(library.ActiveNotice() is null, "Current profile flagged");
        });
        check("Download: only newer, valid, size-limited catalogs replace the local copy", () =>
        {
            var library = PrinterSetupTests.TempLibrary(root);
            var newer = ProfileJson.Serialize(Catalog(7, Sample("letoltott")));
            Assert(Update(library, newer)?.Sequence == 7 && File.ReadAllText(library.DownloadedCatalogPath) == newer && library.Catalog?.Sequence == 7, "Newer catalog not stored");
            Assert(Update(library, newer) is null, "Same catalog reported as new");
            ExpectFailure(() => Update(library, ProfileJson.Serialize(Catalog(6, Sample("regebbi")))));
            ExpectFailure(() => Update(library, "{ \"formatVersion\": 2 }"));
            ExpectFailure(() => Update(library, new string(' ', ProfileJson.MaxCatalogBytes + 1)));
            ExpectFailure(() => Update(library, newer, HttpStatusCode.NotFound));
            Assert(File.ReadAllText(library.DownloadedCatalogPath) == newer && library.Catalog?.Sequence == 7, "A rejected download changed the catalog");
        });
        check("Submission: new profile, fix of a community profile, and the issue form address", () =>
        {
            var catalog = Catalog(2, Sample("eredeti", 3, model: "HP LaserJet 4250tn") with
            {
                Printers = [Sample("e").Printers[0], new PrinterCompatibility { Model = "HP LaserJet 4350", Status = ModelStatus.Verified, Tests = [Passed] }]
            });
            var personal = Sample("eredeti-javitott") with { BasedOn = new ProfileReference { Id = "eredeti", Version = 3 } };
            var report = new SubmissionReport { GitHubUser = "@madarlevi", Id = "uj-profil", Name = "Új", Model = "HP LaserJet 4250tn", Tray = "2. tálca", OtherModels = ["HP LaserJet 4200", "  "] };
            var created = ProfileSubmission.Build(personal, report, catalog);
            Assert(created is { Id: "uj-profil", Version: 1 } && created.Authors.Single() == "madarlevi" && created.Printers.Count == 2 &&
                   created.Printers[0] is { Status: ModelStatus.Verified } && created.Printers[1] is { Status: ModelStatus.Untested, Model: "HP LaserJet 4200" }, "New profile");
            var fix = ProfileSubmission.Build(personal, report with { AsFix = true }, catalog);
            Assert(fix is { Id: "eredeti", Version: 4 } && fix.BasedOn == new ProfileReference { Id = "eredeti", Version = 3 }, "Fix identity");
            Assert(fix.Printers.Single(p => p.Model == "HP LaserJet 4350") is { Status: ModelStatus.Untested, Tests.Count: 0 }, "Other models kept their old Verified status for new settings");
            var failed = ProfileSubmission.Build(personal, report with { Passed = false }, catalog);
            Assert(failed.Printers[0].Status == ModelStatus.Testing, "A failed test claimed Verified");
            ExpectFailure(() => ProfileSubmission.Build(personal, report with { GitHubUser = "rossz név" }, catalog));
            ExpectFailure(() => ProfileSubmission.Build(personal, report with { Id = "eredeti" }, catalog));
            ExpectFailure(() => ProfileSubmission.Build(personal, report with { Model = " " }, catalog));
            ExpectFailure(() => ProfileSubmission.Build(personal with { BasedOn = null }, report with { AsFix = true }, catalog));
            string url = ProfileSubmission.IssueUrl(created)!;
            Assert(url.StartsWith(CatalogDownloader.RepositoryUrl + "/issues/new?template=profile-submission.yml&title=", StringComparison.Ordinal) &&
                   ProfileJson.ParseProfile(Uri.UnescapeDataString(url[(url.IndexOf("&profile=", StringComparison.Ordinal) + 9)..])) is { Id: "uj-profil" }, "Issue address");
            Assert(ProfileSubmission.IssueUrl(created with { Description = new string('é', 1000), Settings = created.Settings with { ReinsertionInstructions = new string('ő', 2500) } }) is null, "Overlong address not refused");
            ExpectFailure(() => ProfileSubmission.OpenInBrowser("https://example.com/"));
        });
        check("Profile manager UI: search, apply, revoked profiles cannot be applied, catalog update", () =>
        {
            string bundled = Path.Combine(root, Guid.NewGuid() + " bundled.json");
            File.WriteAllText(bundled, ProfileJson.Serialize(Catalog(1, Sample("brother-ok", model: "Brother HL-L2350DW"), Sample("visszavont", model: "Canon LBP6030")) with
            { Revoked = [new RevokedEntry { Id = "visszavont", UpToVersion = 1, Reason = "Hibás sorrend." }] }));
            var library = PrinterSetupTests.TempLibrary(root, bundled);
            var store = new SettingsStore(Path.Combine(root, Guid.NewGuid() + " settings.json"));
            var newer = ProfileJson.Serialize(Catalog(2, Sample("brother-ok", 2, model: "Brother HL-L2350DW")));
            var window = new ProfilesWindow(store, new AppSettings { PrinterName = "Mock" }, library, ["Mock"], "Mock", (_, _, _) => Task.CompletedTask, new FakeHandler(newer));
            var list = (ListBox)window.FindName("lstCommunity");
            Assert(list.Items.Count == 3, "Built-in and both catalog profiles listed");
            ((TextBox)window.FindName("txtSearch")).Text = "canon";
            Assert(list.Items.Count == 1 && !((Button)window.FindName("btnApply")).IsEnabled, "Revoked profile can be applied");
            Assert(((TextBlock)window.FindName("txtDetails")).Text.Contains("VISSZAVONVA: Hibás sorrend."), "Revocation not shown");
            ((TextBox)window.FindName("txtSearch")).Text = "brother";
            window.ApplySelected();
            var saved = store.Load(out _);
            Assert(window.Changed && saved.Profile.Id == "brother-ok" && saved.Profile.BackRotationDegrees == 180 && saved.PrinterName == "Mock", "Apply");
            Assert(library.ReadActive() is { Kind: ProfileKind.Community, Id: "brother-ok", Version: 1 }, "Active origin");
            Assert(File.ReadAllText(bundled).Contains("\"visszavont\""), "Catalog file touched");
            OnDispatcher(window.UpdateCatalogAsync);
            Assert(library.Catalog?.Sequence == 2 && library.ActiveNotice()?.Contains("újabb változata") == true, "Update after apply");
            window.Close();
        });
        check("Profile Assistant: asks the problem, checks with test sheets, saves a new personal profile; original untouched", () =>
        {
            var original = Sample("kozossegi-profil", 3, instructions: "Saját szavakkal írt útmutató.") with { Settings = Sample("x").Settings with { BackOrder = PageOrder.Ascending, BackRotationDegrees = 0, ReinsertionInstructions = "Saját szavakkal írt útmutató." } };
            string bundled = Path.Combine(root, Guid.NewGuid() + " bundled.json");
            string catalogJson = ProfileJson.Serialize(Catalog(1, original));
            File.WriteAllText(bundled, catalogJson);
            var library = PrinterSetupTests.TempLibrary(root, bundled);
            var store = new SettingsStore(Path.Combine(root, Guid.NewGuid() + " settings.json"));
            int passes = 0;
            var window = new PrinterSetupWindow(store, new AppSettings(), ["Mock"], "Mock", (_, _, _) => { passes++; return Task.CompletedTask; }, library, library.Community.Single(p => p.Id == "kozossegi-profil"));
            PrinterSetupTests.Click(window, "btnStart");
            Assert(PrinterSetupTests.Visible(window, "panelQuestion") && passes == 0 && ((Button)window.FindName("optCorrect")).Visibility == System.Windows.Visibility.Collapsed, "Problem question first, without printing");
            PrinterSetupTests.Answer(window, "SameSide");
            Assert(PrinterSetupTests.Visible(window, "panelFlip"), "Unknown flip not asked");
            PrinterSetupTests.Raise((Button)window.FindName("btnNotTurnedOver"));
            Assert(window.State.FlipStack == true && window.State.BackOrder == PageOrder.Descending, "Same side with an untouched stack must mean: turn it over");
            PrinterSetupTests.Click(window, "btnResult"); ProfileWorkflowTests.PumpUntil(() => PrinterSetupTests.Visible(window, "panelReload"));
            Assert(((TextBlock)window.FindName("txtReload")).Text == CalibrationState.FlipInstructions, "Check round instructions");
            PrinterSetupTests.Click(window, "btnBacks"); ProfileWorkflowTests.PumpUntil(() => PrinterSetupTests.Visible(window, "panelQuestion"));
            PrinterSetupTests.Answer(window, "Correct");
            Assert(window.SaveResult() && passes == 2, "Save");
            var saved = window.SavedProfile!;
            Assert(saved.Id == "kozossegi-profil-javitott" && saved.BasedOn == new ProfileReference { Id = "kozossegi-profil", Version = 3 } &&
                   saved.Settings.ReinsertionInstructions == CalibrationState.FlipInstructions && library.Personal.Single().Id == saved.Id, "Personal copy");
            Assert(File.ReadAllText(bundled) == catalogJson && ProfileJson.Serialize(library.Community.Single(p => p.Id == "kozossegi-profil")) == ProfileJson.Serialize(original), "Original changed");
            Assert(store.Load(out _).Profile.Id == saved.Id && library.ReadActive() is { Kind: ProfileKind.Personal }, "Not applied");
            window.Close();
        });
        check("Submission window: opens only the repository form, with the checked JSON", () =>
        {
            var library = PrinterSetupTests.TempLibrary(root);
            string? opened = null;
            var window = new SubmitProfileWindow(Sample("tesztelt-iroda"), library, "Iroda", url => opened = url, _ => { });
            Assert(((TextBox)window.FindName("txtId")).Text == "iroda", "Suggested id");
            window.Send();
            Assert(opened is null && ((TextBlock)window.FindName("txtStatus")).Text.Contains("GitHub-felhasználóneved"), "Sent without a user name");
            ((TextBox)window.FindName("txtUser")).Text = "madarlevi";
            window.Send();
            Assert(opened?.StartsWith(CatalogDownloader.RepositoryUrl + "/issues/new", StringComparison.Ordinal) == true && window.Built is { Id: "iroda", Version: 1 }, "Form not opened");
            window.Close();
        });
    }

    /// <summary>Runs UI work that awaits, the way WPF would: continuations come back to this thread.</summary>
    private static void OnDispatcher(Func<Task> work)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        try
        {
            var task = work();
            ProfileWorkflowTests.PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private static ProfileCatalog? Update(ProfileLibrary library, string body, HttpStatusCode status = HttpStatusCode.OK) =>
        CatalogDownloader.UpdateAsync(library, new FakeHandler(body, status)).GetAwaiter().GetResult();

    /// <summary>Answers the catalog address from memory; any other address fails the test.</summary>
    private sealed class FakeHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.ToString() != CatalogDownloader.CatalogUrl) throw new InvalidOperationException("Unexpected address " + request.RequestUri);
            return Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request, Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static void Reject(ProfileDocument profile, string expected)
    {
        try { ProfileValidator.Validate(profile); }
        catch (InvalidDataException ex)
        {
            if (!ex.Message.Contains(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"Rejected for another reason ({expected}): {ex.Message}");
            return;
        }
        throw new InvalidOperationException("Accepted invalid profile: " + expected);
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void ExpectFailure(Action action)
    {
        try { action(); } catch { return; }
        throw new InvalidOperationException("Expected rejection");
    }
}
