# Genuine application captures

- `main-window.png`: the real WPF main window with a generated five-page PDF
  selected, before printing.
- `settings-window.png`: the real WPF settings editor with the original HP profile.
- `printer-setup-window.png`: the first step of the real printer setup wizard
  (captured 2026-12-22). Its later steps follow printed test sheets and are not
  captured.
- `profiles-window.png`: the real Profilok window (captured 2026-12-22) with a
  temporary, empty profile folder, so only the built-in HP profile is listed. No
  catalog was downloaded.

All four were recaptured on 2026-12-22; first captured on 2026-10-26 by displaying the actual application window classes and
exporting their rendered **client areas** with WPF RenderTargetBitmap. These are
not mockups and do not show a simulated successful print. The visible Windows
printer came from the real installed-printer list; the capture selects the
built-in "Microsoft Print to PDF" so no machine-specific queue is shown. No print calls were made.
The settings path is shortened by the application's normal display formatting.

To reproduce on Windows after building the regression harness:

```powershell
.\tests\DuplexPrint.Tests\bin\Debug\net10.0-windows\DuplexPrint.Tests.exe --capture-ui "$PWD/assets/screenshots"
```

For an OS-framed screenshot, launch DuplexPrint normally, select a nonsensitive
PDF, and use Windows Snipping Tool. Do not click the print button for a screenshot.
Check that filenames, account paths, printer network addresses and other private
information are not visible before committing.
