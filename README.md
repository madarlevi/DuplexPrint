# DuplexPrint

[![Windows build](https://github.com/madarlevi/DuplexPrint/actions/workflows/build.yml/badge.svg)](https://github.com/madarlevi/DuplexPrint/actions/workflows/build.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![WPF](https://img.shields.io/badge/UI-WPF-0078D4)
![Windows x64](https://img.shields.io/badge/platform-Windows_x64-0078D4)
![MIT](https://img.shields.io/badge/original_code-MIT-green)

**Print the fronts. Reload the stack. Click to print the backs.**

DuplexPrint guides you through manual duplex PDF printing on a Windows printer.
It includes its PDF-processing components and uses the Windows PDF renderer:
**no separate PDF reader is needed**. The interface is Hungarian.

New printer? The **setup wizard** prints a test sheet and works out how to put
the paper back. Or pick a ready-made, tested profile from the **community printer
profiles** ([madarlevi/duplexprint-profiles](https://github.com/madarlevi/duplexprint-profiles)),
fix it with the Profile Assistant if needed, and share your own.

![Actual DuplexPrint window with a PDF selected](assets/screenshots/main-window.png)

## Two editions

| Edition | What you get | Status |
| --- | --- | --- |
| **Setup** — `DuplexPrint-vX.Y.Z-win-x64-setup.exe` | A **DuplexPrint** printer in every program's Print dialog, a tray icon that receives those jobs, start with Windows, Start menu entry, uninstall from Settings → Apps | Install, printing into DuplexPrint, restart, update and uninstall tested ([results](docs/INSTALLED_EDITION.md#test-results)) |
| **Portable ZIP** — `DuplexPrint-vX.Y.Z-win-x64.zip` | Extract and run; open or drop a PDF | Tested |

Both editions run the same application. Choosing a PDF manually works in both.

The setup installs no driver, service or certificate of its own. The printer uses
the **Microsoft Print To PDF** driver that comes with Windows; its port is a named
pipe that DuplexPrint listens on. [How it works](docs/INSTALLED_EDITION.md).

**Release status:** builds, regression tests and the installer are validated.
Physical printer tests remain release checks. See [validation details](docs/REVIEW.md).
A successful build is not proof of perfect physical paper handling.

## Features

- Square-edged WPF interface with distinct document, reload and completion steps.
- Print from any program to the **DuplexPrint** printer (setup edition), open or
  drop one PDF, or receive queued PDFs from a watched folder.
- Choose a Windows printer and refresh the list. The app excludes its own
  DuplexPrint printer to prevent recursive jobs.
- Preserve the original HP LaserJet 4250tn workflow: odd pages ascending,
  then even pages ascending, with an explicit click before **each** batch.
- Handle single-page files and pad an unpaired last front with a blank back.
- **Printer setup wizard** (*Nyomtató beállítása*): prints a four-page (two-sheet) test, asks
  what is on the back of sheet 1 and works out how to reload the paper and in
  which order and direction to send the backs.
- **Community printer profiles** (*Profilok*): browse, search by model, filter by
  Ellenőrzött / Tesztelés alatt / Nem tesztelt, apply, fix a profile with the
  Profile Assistant, keep personal profiles and submit yours to the community.
- Import/export printer profiles; edit `settings.json` or use the settings window.
- Configure front/back order independently, optional 180° back rotation and
  printer-specific reloading instructions.
- Snapshot both passes before printing, keep source PDFs intact, and clean up
  owned temporary files.
- Isolate PDF rendering and printer-driver work in child processes with
  cancellation, timeouts and readable errors.

This is **manual** duplex printing: one simplex copy per pass. It does not enable
hardware duplex automatically. Printer/profile settings are locked once the
first pass starts. Printing is never started merely by opening a file.

## Requirements

- Windows 11 x64, or Windows 10 x64 version 1809 or later
  [supported by .NET 10](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions).
- **Setup:** an administrator account (one UAC prompt during installation) and the
  Windows feature *Microsoft Print to PDF*, which is on by default (the setup
  switches it on if needed).
- Your physical printer and its working Windows driver.
- The default release publish is **self-contained**, including .NET.
  A filename containing `framework-dependent` instead requires the
  **.NET 10 Desktop Runtime x64**.

No SumatraPDF installation or download is required. Only x64 is prepared.

## Install with the setup

1. Open [Releases](https://github.com/madarlevi/DuplexPrint/releases) and download
   `DuplexPrint-v1.1.0-win-x64-setup.exe` (or a later version).
2. Run it. While the setup is not code-signed, SmartScreen may show
   "Windows protected your PC": choose **More info → Run anyway**. You can first
   compare the download with the matching `.sha256` file.
3. Approve the Windows administrator (UAC) prompt once: adding a printer is a
   change for the whole computer.
4. Keep **Indítás a Windows-szal** ticked if DuplexPrint should wait for print jobs
   from sign-in on. Finish the wizard; the DuplexPrint icon appears in the tray.

**What the setup changes on your computer, exactly:**

| Change | Where | Removed by uninstall |
| --- | --- | --- |
| Application files | `C:\Program Files\DuplexPrint` | Yes |
| Printer **DuplexPrint** (Windows' *Microsoft Print To PDF* driver) and its port `\\.\pipe\DuplexPrint` | Settings → Bluetooth & devices → Printers & scanners | Yes, with jobs still waiting in it |
| DuplexPrint starts at sign-in, in the tray, for the user who ran the setup | `HKCU\…\CurrentVersion\Run`, value `VirtualDuplexPrinter`; switch it with the tray menu or Settings → Apps → Startup | Yes |
| Start menu shortcut (desktop shortcut if ticked), uninstall entry | Start menu, Settings → Apps | Yes |
| Your settings, received and handled documents | `%LOCALAPPDATA%\DuplexPrint` (created when used) | **No**: delete the folder yourself |

Only if *Microsoft Print to PDF* was switched off in Windows Features does the setup
switch it on. Every step, with the install log and the exact uninstall order, is in
[the setup documentation](docs/INSTALLED_EDITION.md#what-the-setup-changes-exactly).

**Update or repair:** run the newer (or the same) setup; it asks DuplexPrint to
exit, keeps the printer, settings and documents. **Uninstall:** Settings → Apps →
Installed apps → **DuplexPrint** → Uninstall. The 1.0.2 setup installed a plain
per-user copy; the new setup removes it automatically.

## Install the portable edition

1. Open [Releases](https://github.com/madarlevi/DuplexPrint/releases) when a build
   is available and download `DuplexPrint-v1.1.0-win-x64.zip` (or a later version).
2. Right-click the ZIP → **Extract All** into a writable folder.
3. Launch **DuplexPrint.exe**. Keep all extracted files together.
4. Select the physical printer and PDF; follow the two printing steps.

```text
DuplexPrint-v1.1.0-win-x64/
  DuplexPrint.exe
  DuplexPrint.PdfWorker.exe
  DuplexPrint.dll
  DuplexPrint.deps.json
  DuplexPrint.runtimeconfig.json
  PdfSharp*.dll, Microsoft*.dll, .NET runtime files, ...
  portable.mode
  settings.json                 # created locally when saving settings
  configuration/
    settings.example.json
    profile.schema.json
    profiles/hp-laserjet-4250tn.json
  LICENSE.txt
  THIRD_PARTY_NOTICES.txt
  licenses/
  assets/screenshots/
  docs/
  README.md
```

The `portable.mode` marker stores settings beside the app. Do not run directly
inside the ZIP or move individual executable files out of the extracted folder.

## Setup edition: print from any program

1. In any program choose **Print** and the printer **DuplexPrint**. Choose paper
   size and pages there, as usual. Print.
2. Windows turns the job into a PDF and hands it to DuplexPrint; its window opens
   with the document, named after it.
3. Choose your physical printer and follow the steps below. Nothing reaches paper
   before you click.

DuplexPrint runs in the notification area (tray). Left-click the icon to open the
window; right-click for **DuplexPrint megnyitása**, **Indítás a Windows-szal**
(tick to switch), **Fogadott dokumentumok mappája** and **Kilépés**. Closing the
window keeps it running; a notification says so once.

If DuplexPrint is not running when you print, the job waits in the DuplexPrint
print queue (status *Error*) and arrives when DuplexPrint starts. After a document
is closed it moves to `%LOCALAPPDATA%\DuplexPrint\History\Submitted` (printed) or
`…\Cancelled`; these are not deleted automatically.

DuplexPrint only accepts PDFs that the Windows print spooler writes for the
signed-in user; details and limits (several users, default printer) are in the
[setup documentation](docs/INSTALLED_EDITION.md).

## Print a document

1. Choose **PDF kiválasztása** or drag a PDF onto the window.
2. Select the physical printer. **Frissítés** refreshes available printers.
3. With a new printer or tray, run **Nyomtató beállítása** once (see below).
   Otherwise the default profile is **HP LaserJet 4250tn · eredeti sorrend**;
   **Beállítások** can import or edit another one.
4. Click **Első adag nyomtatása**. For five pages this sends `1, 3, 5`.
5. **Wait until every sheet physically leaves the printer.** Follow the displayed
   reloading instructions. The default preserves the original instruction:
   turn the complete stack with the writing on top, readable from the rear of
   the printer, and keep the sheets in order.
6. After reloading, click **Papír visszahelyezve · Második adag**. For five pages
   this sends `2, 4, blank`. Keep the unpaired sheet in the stack.
7. Check the output, then choose **Bezárás**. A single-page PDF needs no second pass.

The exact tray/feed path on the HP LaserJet 4250tn has not been specified or
physically revalidated in this review. Do not assume one tray's reloading
instructions fit another: run the printer setup wizard for each printer and tray.

A completed worker confirms **submission**, not that paper has finished printing.
Check the Windows queue and sheets after errors or cancellation before retrying.
Already submitted jobs can survive worker termination. A second-pass retry
resubmits backs only.

### Printer setup wizard

![Actual printer setup window](assets/screenshots/printer-setup-window.png)

**Nyomtató beállítása** (next to *Beállítások*) finds the right settings for one
printer and tray with two sheets of paper:

1. Choose the printer and put at least 2 blank A4 sheets in the tray you will use.
2. **Tesztlapok nyomtatása** prints the fronts: two pages with a large **1** and
   **3** and an arrow marked *FELÜL* (top).
3. The wizard says how to put the stack back. The first try is: turn the whole
   stack over along its long edge, like a page of a book, without rotating it.
   Then **Visszatettem · Hátoldalak nyomtatása** prints **2** and **4**.
4. Take the sheet with the **1**, arrow up, turn it over like a book page and pick
   what is on its back:

| On the back of 1 | What DuplexPrint changes |
| --- | --- |
| **2**, upright | Nothing: the settings are right. Save them. |
| **2**, upside down | Sends the backs rotated by 180°; reload the paper exactly as before. |
| **4** (upright or upside down) | Sends the backs in reverse order (and rotated if upside down). |
| Blank: the 2 was printed on the same side as the 1 | Tells you **not** to turn the stack over next time (and, as turning the stack also reverses its order, reverses the backs). |
| Something else (jam, missing sheet) | Nothing; repeat the test with new sheets. |

After any change the wizard prints a check round on 2 new sheets and asks again.
Only an upright **2** saves the result: the printer, the back order and rotation,
and the reloading text that the main window then shows before every second pass.
The profile is called *‹printer› · tesztelt beállítás*; running the wizard again
continues from it. Closing the wizard without that answer changes nothing.

### Settings and printer profiles

![Actual settings window](assets/screenshots/settings-window.png)

Use **Beállítások** to change order, rotation and the reloading text. Import/export
uses a small standalone profile JSON file. You can edit the full `settings.json`
with **JSON szerkesztése**, save it, choose **Újraolvasás**, then save settings.

The settings window shows the active path:

| Mode | Settings location |
| --- | --- |
| Portable ZIP | Next to `DuplexPrint.exe` |
| Setup, source/development build | `%LOCALAPPDATA%\DuplexPrint\settings.json` |

The prior settings are retained as `settings.json.bak` when saving. Invalid,
unsupported or oversized JSON loads safe defaults and shows a warning, without
silently overwriting the broken file. Profile files cannot contain commands.

See [configuration documentation](configuration/README.md) and the included
[HP profile](configuration/profiles/hp-laserjet-4250tn.json).

### Community printer profiles

![Actual profiles window](assets/screenshots/profiles-window.png)

**Profilok** opens profiles shared by other users. They live in a separate
repository, [madarlevi/duplexprint-profiles](https://github.com/madarlevi/duplexprint-profiles).

- **Közösségi profilok:** search by printer model or name and filter by status.
  A profile can list several models; each has its own status. *Ellenőrzött*
  means at least one recorded, passed test on that exact model. *Alkalmazás*
  applies the profile to the selected printer. *Adatbázis frissítése* downloads
  the newest approved profiles; nothing is downloaded or applied without a click,
  and each release bundles the catalog current at build time.
- **Nem működik jól…** starts the Profile Assistant: it asks what went wrong
  (the same pictures as the setup wizard), prints test sheets and saves the fix
  as a **separate personal profile**. The community profile is never changed.
- **Saját profilok:** your profiles from the setup wizard, the assistant, import
  or *Jelenlegi beállítás mentése*; apply, export, delete.
- **Beküldés a közösségnek…** adds your test report (model, tray, paper,
  result), checks the profile and opens the repository's GitHub form, filled in.
  You submit it with your own GitHub account; the app holds no token. An
  automatic check comments, a maintainer approves, and the profile appears in
  the next catalog and the next DuplexPrint release.

Profiles are data only. Downloads come from one fixed HTTPS address, are
size-limited and fully validated, and an older catalog never replaces a newer
one. Revoked profiles are marked and cannot be applied; the main window warns if
the active profile was revoked or has a newer version. Design and rules:
[docs/COMMUNITY_PROFILES.md](docs/COMMUNITY_PROFILES.md).

### Quality and paper size

The included native helper renders through **Windows.Data.Pdf at 600 DPI**.
.NET's `PrintDocument` draws the pages using your selected Windows driver.
Rendering is rasterized; it does not retain vector PDF commands.

The app preserves crop/rotation, matches physical page sizes to driver-reported
paper sizes when possible, and otherwise uses the driver's default paper.
It centers pages inside hardware margins, shrinks proportionally when needed,
and never enlarges them automatically. Printer hardware margins prevent a
universal borderless guarantee.

Fine line art, very small text, color-critical work and unusual PDFs require
visual/physical comparison. Pages over 16,384 pixels per side or 512 MiB of raw
pixels at 600 DPI are rejected rather than silently reducing quality. Each pass
is rendered and validated before its first sheet is submitted.

### Watched folder and background mode

The portable/development default inbox is `%LOCALAPPDATA%\DuplexPrint\Inbox`.
New/renamed PDFs are queued, with one document presented at a time:

```powershell
.\DuplexPrint.exe "C:\My Documents\example.pdf"
.\DuplexPrint.exe --watch "C:\My Documents\PDF inbox"
.\DuplexPrint.exe --background --watch "C:\My Documents\PDF inbox"
```

Portable watched folders do not reprint existing files on startup. The setup
edition's inbox (where the DuplexPrint printer delivers) does offer pending PDFs
again on startup; after closing a received job, its PDF moves to
`%LOCALAPPDATA%\DuplexPrint\History\Submitted` or `Cancelled` and is not offered
again. Manual source PDFs are never moved. A crash can leave a pending job, which
still requires confirmation after recovery.

Optional startup registration (the setup does this for you):

```powershell
.\DuplexPrint.exe --register-startup --background
.\DuplexPrint.exe --unregister-startup
```

These change only the current user's `VirtualDuplexPrinter` Run entry; with
`--background` the tray icon's menu can switch it too. Unregister before moving
the portable folder.

## Build and test

On Windows x64 install the **.NET 10 SDK**, MSVC x64 C++ tools (Visual Studio
Desktop development with C++, or equivalent Build Tools) and Windows SDK
**10.0.19041.0+**. The setup additionally needs **Inno Setup 6**.

```powershell
dotnet restore DuplexPrint.slnx --locked-mode
dotnet build DuplexPrint.slnx -c Debug --no-restore -warnaserror
dotnet build DuplexPrint.slnx -c Release --no-restore -warnaserror
./tests/Packaging.Tests.ps1
.\tests\DuplexPrint.Tests\bin\Release\net10.0-windows\DuplexPrint.Tests.exe
dotnet run --project DuplexPrint
```

MSBuild compiles the native PDF helper automatically; no developer-machine path
is stored. It uses the release static CRT in both configurations. End users
do not install C++ build tools or a separate VC runtime.

The executable regression harness covers actual PDF rendering, order/blank
geometry, paper fitting, errors, settings validation and UI transitions.
The separate offline PowerShell packaging suite checks runtime notice collection,
Desktop packs without a duplicate notice, SPDX license handling and failures
for missing/changed legal files. Its fixtures are synthetic, not restored runtimes.
**No real print jobs are submitted.** Workflow-transition tests use an injected
submission function; renderer tests use the real OS PDF engine.

The pipe receiver tests use a private pipe name and an injected writer check;
they never touch the spooler.

## Build packages and GitHub Releases

```powershell
./scripts/Package.ps1 -Version 1.1.0          # portable ZIP
./scripts/Package-Setup.ps1 -Version 1.1.0    # setup EXE, needs Inno Setup 6
```

Both default to self-contained win-x64, without trimming/single-file extraction.
ZIP, setup EXE and SHA-256 files go under ignored `artifacts/packages/`.
`Package-Setup.ps1` publishes the app without `portable.mode` and compiles
`installer/DuplexPrint.iss`. No signing key is needed. Add
`-CatalogFile <catalog.json>` to bundle a community profile catalog as
`catalog\catalog.json`; without it the package offers the built-in profile and
downloads the catalog on request.

[The Windows workflow](.github/workflows/build.yml) runs restore, Debug/Release
builds, nonprinting tests, the portable ZIP and the setup on branch pushes, pull
requests and manual dispatch. It downloads the latest approved profile catalog,
validates it with the app's own validator and bundles it (required for releases).

[The release workflow](.github/workflows/release.yml) runs the same checks when
you **push a `vX.Y.Z` tag**, then creates a GitHub **prerelease** with the ZIP,
the setup EXE and their checksums. The setup EXE is additionally
Authenticode-signed when the optional `CODE_SIGNING_*` secrets are set.
A normal branch push does not publish a release.

Read [GitHub setup — Hungarian guide](docs/GITHUB_HU.md) for secrets and releasing a tag.

## Troubleshooting

| Problem | Action |
| --- | --- |
| Missing PDF worker | Extract the complete ZIP again; keep both application EXEs together. |
| No printer / printer disappeared | Check the Windows driver and Print Spooler, then choose **Frissítés**. |
| Wrong pairing or upside-down backs | Run **Nyomtató beállítása** for that printer and tray; it adjusts order, 180° back rotation and the reloading instructions. |
| Invalid settings | Fix the JSON or explicitly save defaults in settings; the original file is preserved as a backup. |
| PDF cannot be prepared | Wait for copying to finish. Password-required documents and print restrictions are not bypassed. |
| Setup says DuplexPrint is still running | Finish or close the open job, right-click the tray icon → **Kilépés**, run the setup again. |
| Setup could not create the printer | Read `C:\Program Files\DuplexPrint\setup.log`. Switch on *Microsoft Print to PDF* in Windows Features (`optionalfeatures.exe`), or rename a foreign printer called DuplexPrint, then run the setup again. |
| Printing to DuplexPrint does nothing | Is the tray icon there? Start DuplexPrint from the Start menu: waiting jobs arrive within seconds. |
| Job shows *Error* in the DuplexPrint queue | DuplexPrint was not running; start it, or cancel the job in the queue. |
| Warning "a fogadócsatornát egy másik program használja" | Another signed-in user's DuplexPrint receives the printer's jobs; see [several users](docs/INSTALLED_EDITION.md#several-users-on-one-computer). |
| Warning "A kapott adat nem teljes PDF" | The DuplexPrint printer was changed to another driver; run the setup again (repair). |
| DuplexPrint became the default printer | Windows' "Let Windows manage my default printer" setting; turn it off or set your physical printer as default. |
| Timeout or cancelled operation | Inspect the Windows queue and printed sheets before retrying. |
| Runtime missing | Use a self-contained release, or install .NET 10 Desktop Runtime x64 for a framework-dependent package. |

Forced process termination can leave owned `DuplexPrint-*` temporary folders;
DuplexPrint deletes its own interrupted `Inbox\.*.partial` files at the next start. Remove only stale files after all associated processes
have stopped. Document contents are not uploaded; no telemetry, automatic PDF
downloads, shell printing or default-viewer fallback is implemented.

## License and review

Original C#, XAML, native helpers and profiles: [MIT](LICENSE),
© 2026 **Madár Levente (madarlevi)**.
[Third-party notices](THIRD_PARTY_NOTICES.md) and `licenses/` apply separately.
PDFsharp is deliberately pinned to **6.2.4**; review version-specific licensing
before upgrading. Windows PDF/print components are OS APIs, not redistributed
third-party PDF binaries. MSVC/toolchain redistribution terms remain applicable.

See the [PDF architecture review](docs/PRINTING_ARCHITECTURE.md),
[setup edition](docs/INSTALLED_EDITION.md) and
[validation record](docs/REVIEW.md).
