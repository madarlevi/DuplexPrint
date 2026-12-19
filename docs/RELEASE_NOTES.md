Guided manual duplex printing with a square-edged interface, editable
settings.json, printer profile import/export and the original HP LaserJet 4250tn
page order. No separate PDF reader is needed.

- **New: print from any program.** The setup adds a **DuplexPrint** printer. Print
  to it from Word, a browser or any other program: Windows turns the job into a PDF
  and DuplexPrint opens it for the guided two-pass printing. The printer uses the
  *Microsoft Print To PDF* driver that comes with Windows; DuplexPrint installs no
  driver, service or certificate of its own.
- **New: tray icon and start with Windows.** DuplexPrint waits in the notification
  area for print jobs. The tray menu switches starting with Windows and opens the
  folder of received documents. Jobs printed while DuplexPrint is not running wait
  in the print queue and arrive when it starts.
- **Setup (`*-setup.exe`, Windows 10 1809+ / Windows 11, x64):** asks for
  administrator approval once (adding a printer affects the whole computer) and
  installs into `C:\Program Files\DuplexPrint`. Uninstall from Settings → Apps →
  *DuplexPrint* removes the app, the printer and the startup entry; your settings
  and documents in `%LOCALAPPDATA%\DuplexPrint` are kept. The 1.0.2 per-user
  installation is replaced automatically. If SmartScreen warns about an
  unrecognized app, choose More info → Run anyway. Exact list of changes:
  docs/INSTALLED_EDITION.md.
- **Portable ZIP:** extract the complete folder and launch DuplexPrint.exe.
- **Validation:** install, printing into DuplexPrint, restart, update with an open
  job, offline queueing and uninstall tested in Windows Sandbox (Windows 11 24H2).
  Physical HP paper reloading still requires supervised printer testing; no print
  jobs reached a physical printer in testing.

Wait for all first-pass sheets to leave the printer before reloading the stack
and clicking the second-pass button. See the README and docs/INSTALLED_EDITION.md.
