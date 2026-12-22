Printer setup wizard and community printer profiles. Everything from 1.0.3 (the
DuplexPrint printer, tray icon, setup and portable ZIP) works as before.

- **New: Nyomtató beállítása (printer setup wizard).** Prints a four-page test
  sheet, asks what came out (upside down, wrong sheet, same side, …) with
  pictures, changes the page order, back rotation and reloading instructions,
  checks the result with another test, and saves it for that printer.
- **New: Profilok (community printer profiles).** Browse profiles made by other
  users, search by printer model and filter by status: *Ellenőrzött* (a recorded,
  passed test on that exact model), *Tesztelés alatt*, *Nem tesztelt*. One profile
  can cover several models, each with its own status and test reports.
  *Adatbázis frissítése* downloads the newest approved profiles without a program
  update; this release also bundles the catalog current at build time.
- **New: Profile Assistant.** If a profile does not work on your printer,
  *Nem működik jól…* asks what went wrong, prints test sheets and saves the fix
  as a separate personal profile. The original is never changed.
- **New: submit your profile.** *Saját profilok → Beküldés a közösségnek…*
  validates the profile and opens the submission form of the
  madarlevi/duplexprint-profiles repository on GitHub, filled in. An automatic
  check comments; after a maintainer's approval the profile is published.
- **Safety:** profiles are data only (order, rotation, text). Downloads come from
  one fixed HTTPS address, are size-limited and fully validated, and an older
  catalog never replaces a newer one. Revoked profiles are marked and cannot be
  applied, and the main window warns if the active one is revoked or updated.
- **Unchanged:** settings.json keeps its format; existing settings, the built-in
  HP LaserJet 4250tn profile and profile import/export work as before, offline too.
- **Validation:** 96 automated tests (no print jobs); physical paper handling still
  depends on supervised tests on your printer.

Wait for all first-pass sheets to leave the printer before reloading the stack
and clicking the second-pass button. See the README and docs/COMMUNITY_PROFILES.md.
