# Setup edition (Inno Setup): how it works

The setup edition is one file, `DuplexPrint-vX.Y.Z-win-x64-setup.exe`, built with
Inno Setup. It installs the same WPF application as the portable ZIP and adds three
things the ZIP cannot do on its own:

1. a printer called **DuplexPrint** that appears in every program's Print dialog;
2. a **tray agent**: DuplexPrint keeps running in the notification area and
   receives what you print to that printer;
3. **start with Windows** for the user who installed it.

There is no driver, service, certificate or app package of DuplexPrint's own. The
printer uses **Microsoft Print To PDF**, the PDF printer driver that ships with
Windows 10 and 11, and the "Local Port" mechanism that has been part of the Windows
print spooler for decades.

## What happens when you print to DuplexPrint

```text
 Word, Notepad, a browser...                   (your user)
        │  Print → printer "DuplexPrint"
        ▼
 Windows print spooler (spoolsv.exe)           (system service)
        │  driver "Microsoft Print To PDF" renders the job into one PDF
        │  port \\.\pipe\DuplexPrint: the spooler writes that PDF into a named pipe
        ▼
 DuplexPrint.exe in the tray                   (your user)
        │  checks the writer, the owner and the data, then saves
        │  %LOCALAPPDATA%\DuplexPrint\Inbox\<document name> <date time>.pdf
        ▼
 DuplexPrint window opens with the document: you choose the physical printer and
 follow the two passes. Nothing is printed until you click.
        │  window closed
        ▼
 the PDF moves to %LOCALAPPDATA%\DuplexPrint\History\Submitted (printed)
                                            or History\Cancelled (closed without printing)
```

Details:

- **The PDF.** Your program's own Print dialog shows the options of the Microsoft
  Print To PDF driver: paper size, orientation, pages. The result is an ordinary PDF,
  the same as printing to "Microsoft Print to PDF" and saving the file, except that
  no Save As dialog appears.
- **Name.** The file is named after the document name the program gave the print
  job (for example `Számla.docx 2026-12-19 171359.pdf`), with characters that are
  invalid in file names replaced by spaces. Without a name it is `Nyomtatás <date time>.pdf`.
- **One window at a time.** Several jobs queue up; the next one opens after you
  close the current one.
- **DuplexPrint is not running** (you chose *Kilépés*, or turned off starting with
  Windows): the spooler cannot open the port. The job stays in the printer's queue
  with the status *Error – Printing*, and Windows retries it. When DuplexPrint
  starts, the job arrives within a few seconds (tested: 11 s). To drop it instead,
  cancel it in Settings → Bluetooth & devices → Printers & scanners → DuplexPrint →
  Open print queue.
- **After a crash or sign-out**, DuplexPrint offers every PDF still in `Inbox`
  again at the next start. Closing the window moves it to `History`.
- **History is not deleted automatically.** Tray icon → *Fogadott dokumentumok
  mappája* opens it; delete what you no longer need.

### Checks on every received job

The pipe is a local channel between the spooler and DuplexPrint. DuplexPrint only
accepts what the spooler sends for the signed-in user:

| Check | Why |
| --- | --- |
| The pipe allows only **SYSTEM** (the spooler) and **the signed-in user** to connect | Other users' programs cannot write into it |
| The writer must be **`spoolsv.exe` in session 0** (services only) | A program you run cannot pretend to be the printer |
| DuplexPrint creates the pipe as **its first and only instance** | If another program already holds the name, DuplexPrint does not share it: it shows a warning and retries every 15 s |
| The job's **owner must be the signed-in user** | With several users signed in at once, one user's document never opens on another user's screen: it is deleted, and a warning names the owner |
| The data must be a **complete PDF** (`%PDF-` … `%%EOF`) and at most **512 MiB** | A wrong driver or a broken job gives a warning instead of a broken document |

Nothing leaves the computer: DuplexPrint has no network access, telemetry or
upload. The document exists only in the spooler (while printing), in `Inbox` and in
`History`.

## The tray icon

| Action | What it does |
| --- | --- |
| Left click | Opens the DuplexPrint window |
| *DuplexPrint megnyitása* | Same |
| *Indítás a Windows-szal* (tick) | Adds or removes the current user's start-with-Windows entry (below). It also overrides "Disabled" set in Settings → Apps → Startup |
| *Fogadott dokumentumok mappája* | Opens `%LOCALAPPDATA%\DuplexPrint\History` in Explorer |
| *Kilépés* | Ends DuplexPrint (asks first if a job is open). Jobs printed afterwards wait in the queue |

Closing the window keeps the agent running; a notification says so once per session.
Opening DuplexPrint from the Start menu while the agent runs brings its window forward
instead of starting a second copy.

## What the setup changes, exactly

The setup needs administrator rights once (UAC), because adding a printer changes
the whole computer.

| # | Change | Where | Removed by uninstall |
| --- | --- | --- | --- |
| 1 | Application files, `installed.mode` marker, `setup-helper.ps1`, `setup.log` | `C:\Program Files\DuplexPrint` | Yes |
| 2 | Local printer port `\\.\pipe\DuplexPrint` | Print spooler, Local Port monitor | Yes |
| 3 | Printer **DuplexPrint**, driver *Microsoft Print To PDF*, comment "Kézi kétoldalas nyomtatás…" | Settings → Bluetooth & devices → Printers & scanners | Yes, with any jobs still waiting in it |
| 4 | Only if *Microsoft Print to PDF* is switched off in Windows Features: switches it on | Windows optional feature `Printing-PrintToPDFServices-Features` | No: it is part of Windows |
| 5 | Start-with-Windows entry for the user who ran the setup (task *Indítás a Windows-szal*, ticked by default) | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `VirtualDuplexPrinter` = `"C:\Program Files\DuplexPrint\DuplexPrint.exe" --background` | Yes, for every signed-in user |
| 6 | Starts DuplexPrint in the tray for that user | — | Ended before removal |
| 7 | Start menu shortcut; desktop shortcut only if ticked | All users' Start menu / desktop | Yes |
| 8 | Uninstall entry "DuplexPrint" | Settings → Apps → Installed apps | Yes |
| 9 | 1.0.2 only: ends the running 1.0.2 app and removes the earlier per-user installation (`%LOCALAPPDATA%\Programs\DuplexPrint`, its uninstall entry and start-with-Windows entry) | — | — |

Created later by the app, for each user who uses it, and **kept** on uninstall
(delete the folder yourself if you want it gone):

| Data | Where |
| --- | --- |
| Settings, `settings.json.bak` | `%LOCALAPPDATA%\DuplexPrint\settings.json` |
| Received jobs not yet handled | `%LOCALAPPDATA%\DuplexPrint\Inbox` |
| Handled jobs | `%LOCALAPPDATA%\DuplexPrint\History\Submitted`, `…\History\Cancelled` |

Every printer step is logged with a time stamp in `C:\Program Files\DuplexPrint\setup.log`.

### Install, step by step

1. **Before copying files** the setup asks a running DuplexPrint to exit (it starts
   `DuplexPrint.exe --exit` as you). If a job is open, DuplexPrint asks you first.
   If it is still running after 20 s, the interactive setup stops with a message;
   a silent setup (`/VERYSILENT`) ends it.
2. Copies the files.
3. If the 1.0.2 per-user installation is present: ends its running
   `DuplexPrint.exe` (1.0.2 cannot be asked to exit), then runs its uninstaller
   silently. That also removes its start-with-Windows entry.
4. Runs `setup-helper.ps1 -Action InstallPrinter` (elevated, hidden): checks the
   driver (switching the Windows feature on if needed), adds the port if missing,
   adds the printer if missing. A printer called DuplexPrint with a **different**
   driver is never taken over: the setup reports it and leaves it alone. If this
   step fails, the setup shows the log and continues: the app works without the
   printer too.
5. Starts `DuplexPrint.exe --background --register-startup` **as the user who
   started the setup** (not as the administrator account). Without the startup
   task it runs `--unregister-startup` instead.
6. The last page offers *DuplexPrint megnyitása*, which opens the window.

Running the same or a newer setup again repairs or updates: every step above is safe
to repeat, the printer and port are kept, settings and history are kept.

Silent install: `DuplexPrint-vX.Y.Z-win-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`.
Leave out the start-with-Windows entry with `/MERGETASKS="!startup"`.

### Uninstall, step by step

Settings → Apps → Installed apps → **DuplexPrint** → Uninstall. Then:

1. asks the running DuplexPrint to exit, waits up to 15 s, then ends every
   `DuplexPrint.exe` started from the install folder, for all users;
2. removes the printer (and the jobs in it) and the port, but only if they are
   still DuplexPrint's (driver Microsoft Print To PDF, port `\\.\pipe\DuplexPrint`);
3. removes the start-with-Windows entry of every signed-in user if it points to
   this installation;
4. deletes the program folder and shortcuts.

A user who was not signed in during uninstall keeps a Run entry that points to the
removed program; Windows skips it silently. Delete it in Settings → Apps → Startup.

## Command line

| Command | Effect |
| --- | --- |
| `DuplexPrint.exe` | Opens the window (or brings the running agent's window forward) |
| `DuplexPrint.exe document.pdf` | Opens that PDF |
| `DuplexPrint.exe --background` | Tray agent only, no window (what starts with Windows) |
| `DuplexPrint.exe --register-startup` / `--unregister-startup` | Adds / removes the current user's start-with-Windows entry |
| `DuplexPrint.exe --exit` | Asks the running agent to exit |

In the installed edition `--watch` is refused: the agent always uses its own inbox.

## Several users on one computer

The printer is shared by everyone, but the pipe can belong to one DuplexPrint at a
time. With fast user switching, the user whose DuplexPrint started first receives
jobs; another user's DuplexPrint shows "a fogadócsatornát egy másik program
használja" and keeps retrying. A job printed by someone else is not opened, but
deleted with a warning (see the checks above). On a computer used by one person at
a time this never happens.

## Limits

- The Windows setting **"Let Windows manage my default printer"** makes the last
  used printer the default. After printing to DuplexPrint, other programs may
  preselect it. Turn the setting off, or choose your physical printer as default.
- The PDF comes from Microsoft Print To PDF, so the paper sizes are that driver's
  (A3, A4, A5, B5, Letter, Legal and others). Choose the size in the Print dialog
  of the source program; DuplexPrint then matches it to your physical printer.
- DuplexPrint renders the received PDF at 600 DPI for printing, like any other PDF.
- x64 only. Windows 10 version 1809 or later, or Windows 11.

## Test results

| Test | Where | Result |
| --- | --- | --- |
| Silent install: files, marker, port, printer (driver, port, comment), uninstall entry | Windows Sandbox, Windows 11 24H2 (26100) | Pass |
| Agent started as the installing user with `--background --register-startup`; Run entry `"…\DuplexPrint.exe" --background` | Sandbox | Pass |
| Print to DuplexPrint (GDI StartDoc/EndDoc, 2 pages): `StartDoc` returns at once, a valid 84 KB PDF named after the job arrives in `Inbox` in ~2 s, the window opens with it, the queue is empty | Sandbox | Pass |
| Repair while the agent runs (no open job): agent exits on `--exit`, setup reinstalls, agent restarts | Sandbox | Pass |
| Update while a job window is open, silent: agent asks, setup ends it after 20 s, restarts it, the unhandled job is offered again | Sandbox | Pass |
| Restart Windows: agent starts from the Run entry, the unhandled job is offered again; closing it moves it to `History\Cancelled` | Sandbox | Pass |
| Agent stopped, then print: job waits as *Error – Printing*; agent started: job arrives in 11 s, window opens | Sandbox | Pass |
| Upgrade from the released 1.0.2 setup while 1.0.2 runs with its start-with-Windows entry: 1.0.2 ended and removed, Run entry replaced, new agent running, printer created | Sandbox | Pass (after fixing a hang: the 1.0.2 uninstaller waited invisibly for its running app) |
| Print through WPF/XPS (`XpsDocumentWriter`, the path of many modern programs): PDF arrives | Sandbox | Pass |
| Uninstall: printer, port, agent, Run entry, program folder, Start menu, uninstall entry removed; user data kept | Sandbox | Pass |
| Install on a real PC (Windows 11 25H2, 26200) that already had other virtual printers (Bullzip, PDF-XChange, OneNote) and a network printer: printer and port created, agent running as the user, Run entry written; the other printers untouched | Real PC | Pass |
| Print to DuplexPrint on that PC (GDI, 2 pages): an 84 KB PDF arrives in `Inbox` within 1 s, the window opens, the queue is empty, nothing reaches the default (network) printer | Real PC | Pass |
| Pipe receiver: document naming, empty probe connection, non-PDF and truncated data, non-spooler writer, other user's job, pipe already taken, leftover partial files | Automated regression tests (`DuplexPrint.Tests.exe`) | Pass |

Not tested: printing from Notepad and Word by hand (they use the GDI and XPS paths
tested above), Windows 10 (the components used exist there since Windows 10 version
1809, but no Windows 10 machine was available), and physical paper handling.

## Why not a "real" virtual printer driver or an MSIX virtual printer

An earlier attempt used Windows' newest mechanism, the Print Support App (PSA v4)
virtual printer declared in an MSIX package. Windows created the printer and started
DuplexPrint's tasks, but never delivered the print data, so every source program
waited forever. The same happened with a third-party reference implementation
(CubePDF's PSA preview), on a real Windows 11 25H2 PC and in Windows Sandbox, with or
without Windows Protected Print Mode. That mechanism also required a self-signed
certificate in the computer's trust store and Windows 11 24H2.

The approach used now (built-in PDF driver + pipe port) needs neither, works from
Windows 10, and was verified end to end. A printer driver of DuplexPrint's own was
not considered: Windows installs only signed driver packages, and Microsoft is phasing
out third-party printer drivers in favour of its built-in ones.

## Build

```powershell
./scripts/Package-Setup.ps1 -Version 1.1.0   # needs Inno Setup 6 (winget install JRSoftware.InnoSetup)
```

The script publishes the app without `portable.mode` (through `Package.ps1`), then
compiles `installer/DuplexPrint.iss`, which adds `installer/installed.mode` and
`installer/setup-helper.ps1`. Output: `artifacts/packages/DuplexPrint-vX.Y.Z-win-x64-setup.exe`
and its `.sha256`. No signing key is needed; the optional Authenticode signature of
the setup EXE is described in [GITHUB_HU.md](GITHUB_HU.md).
