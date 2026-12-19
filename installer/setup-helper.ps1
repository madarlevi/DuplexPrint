# Machine-wide steps of the DuplexPrint setup. DuplexPrint.iss runs this script elevated,
# hidden, from the install folder. Every action is safe to repeat (repair, update).
#
#   InstallPrinter        Creates the "DuplexPrint" printer: Windows' built-in
#                         "Microsoft Print To PDF" driver on the Local Port \\.\pipe\DuplexPrint.
#   RemovePrinter         Removes that printer and port, only if they are DuplexPrint's.
#   StopApp               Ends every DuplexPrint.exe started from -AppDir (all users).
#   RemoveStartupEntries  Deletes the "start with Windows" entries that point into -AppDir
#                         for every signed-in user.
#
# Exit code 0 = done; 1 = failed (the reason is the last log line).
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('InstallPrinter', 'RemovePrinter', 'StopApp', 'RemoveStartupEntries')][string]$Action,
    [string]$AppDir = $PSScriptRoot,
    [string]$Log = ''
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$PrinterName = 'DuplexPrint'
$PortName = '\\.\pipe\DuplexPrint'
$DriverName = 'Microsoft Print To PDF'
$RunValue = 'VirtualDuplexPrinter'

# Remove-PrinterPort rejects names containing '\' (it reads \\.\pipe\... as a server name),
# so the port is deleted through the Local Port monitor's own "DeletePort" command.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace DuplexPrintSetup {
    public static class LocalPort {
        [StructLayout(LayoutKind.Sequential)]
        private struct PrinterDefaults { public IntPtr Datatype; public IntPtr DevMode; public int DesiredAccess; }
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool OpenPrinterW(string name, out IntPtr handle, ref PrinterDefaults defaults);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool ClosePrinter(IntPtr handle);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool XcvDataW(IntPtr handle, string command, byte[] input, int inputSize, IntPtr output, int outputSize, out int needed, out int status);
        // Returns 0 on success, otherwise a Windows error code.
        public static int Delete(string port) {
            var defaults = new PrinterDefaults { DesiredAccess = 1 }; // SERVER_ACCESS_ADMINISTER
            IntPtr handle;
            if (!OpenPrinterW(",XcvMonitor Local Port", out handle, ref defaults)) return Marshal.GetLastWin32Error();
            try {
                byte[] name = System.Text.Encoding.Unicode.GetBytes(port + "\0");
                int needed, status;
                if (!XcvDataW(handle, "DeletePort", name, name.Length, IntPtr.Zero, 0, out needed, out status)) return Marshal.GetLastWin32Error();
                return status;
            }
            finally { ClosePrinter(handle); }
        }
    }
}
'@

function Write-Log([string]$Message) {
    $line = '{0:yyyy-MM-ddTHH:mm:ss} {1} {2}' -f (Get-Date), $Action, $Message
    if ($Log) { Add-Content -LiteralPath $Log -Value $line -Encoding utf8 }
    Write-Output $line
}

function Install-Printer {
    if (!(Get-PrinterDriver -Name $DriverName -ErrorAction SilentlyContinue)) {
        # Part of Windows 10/11 as the optional feature "Microsoft Print to PDF"; it can be switched off.
        Write-Log "Driver '$DriverName' missing; enabling the Windows feature Printing-PrintToPDFServices-Features."
        try { Enable-WindowsOptionalFeature -Online -FeatureName Printing-PrintToPDFServices-Features -All -NoRestart | Out-Null }
        catch { Write-Log "Enabling the feature failed: $($_.Exception.Message)" }
        if (!(Get-PrinterDriver -Name $DriverName -ErrorAction SilentlyContinue)) {
            try { Add-PrinterDriver -Name $DriverName } catch { Write-Log "Add-PrinterDriver failed: $($_.Exception.Message)" }
        }
        if (!(Get-PrinterDriver -Name $DriverName -ErrorAction SilentlyContinue)) {
            throw "The '$DriverName' driver is not available. Turn on 'Microsoft Print to PDF' in Windows Features (optionalfeatures.exe), then run the setup again."
        }
    }
    $existing = Get-Printer -Name $PrinterName -ErrorAction SilentlyContinue
    if ($existing -and $existing.DriverName -ne $DriverName) {
        # Never take over a printer someone else created under this name.
        throw "A printer named '$PrinterName' already exists with the driver '$($existing.DriverName)'. Rename or remove it, then run the setup again."
    }
    if (!(Get-PrinterPort -Name $PortName -ErrorAction SilentlyContinue)) {
        Add-PrinterPort -Name $PortName
        Write-Log "Added Local Port $PortName."
    }
    if (!$existing) {
        Add-Printer -Name $PrinterName -DriverName $DriverName -PortName $PortName `
            -Comment 'Kézi kétoldalas nyomtatás: a DuplexPrint fogadja és vezeti végig a két menetet.'
        Write-Log "Added printer '$PrinterName'."
    }
    elseif ($existing.PortName -ne $PortName) {
        Set-Printer -Name $PrinterName -PortName $PortName
        Write-Log "Moved printer '$PrinterName' to $PortName."
    }
    $printer = Get-Printer -Name $PrinterName
    if ($printer.DriverName -ne $DriverName -or $printer.PortName -ne $PortName) { throw 'The printer was not created as expected.' }
    Write-Log "Printer ready: '$($printer.Name)', driver '$($printer.DriverName)', port '$($printer.PortName)'."
}

function Remove-DuplexPrinter {
    $printer = Get-Printer -Name $PrinterName -ErrorAction SilentlyContinue
    if ($printer -and $printer.DriverName -eq $DriverName -and $printer.PortName -eq $PortName) {
        # Removing the queue also deletes jobs still waiting in it.
        Remove-Printer -Name $PrinterName
        Write-Log "Removed printer '$PrinterName'."
    }
    elseif ($printer) { Write-Log "Kept printer '$PrinterName': it is not DuplexPrint's (driver '$($printer.DriverName)', port '$($printer.PortName)')." }
    if (Get-PrinterPort -Name $PortName -ErrorAction SilentlyContinue) {
        if (Get-Printer | Where-Object PortName -eq $PortName) { Write-Log "Kept port ${PortName}: another printer uses it."; return }
        # The spooler can hold a just-released port for a moment.
        for ($attempt = 1; ; $attempt++) {
            $status = [DuplexPrintSetup.LocalPort]::Delete($PortName)
            if ($status -eq 0) { Write-Log "Removed port $PortName."; break }
            if ($attempt -ge 5) { Write-Log "Could not remove port ${PortName}: Windows error $status."; break }
            Start-Sleep -Seconds 2
        }
    }
}

function Stop-DuplexPrint {
    $prefix = [IO.Path]::GetFullPath($AppDir).TrimEnd('\') + '\'
    $processes = @(Get-CimInstance Win32_Process -Filter "Name = 'DuplexPrint.exe'" |
        Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) })
    foreach ($process in $processes) {
        Invoke-CimMethod -InputObject $process -MethodName Terminate | Out-Null
        Write-Log "Ended DuplexPrint.exe (process $($process.ProcessId), session $($process.SessionId))."
    }
    if (!$processes) { Write-Log 'DuplexPrint is not running.' }
}

function Remove-StartupEntries {
    $exe = [IO.Path]::GetFullPath((Join-Path $AppDir 'DuplexPrint.exe'))
    # HKEY_USERS holds the registry of every signed-in user (and service accounts).
    foreach ($sid in (Get-ChildItem Registry::HKEY_USERS | Where-Object PSChildName -match '^S-1-5-21-[\d-]+$' | ForEach-Object PSChildName)) {
        $run = "Registry::HKEY_USERS\$sid\Software\Microsoft\Windows\CurrentVersion\Run"
        $command = (Get-ItemProperty -LiteralPath $run -Name $RunValue -ErrorAction SilentlyContinue).$RunValue
        if ($command -and $command.IndexOf($exe, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            Remove-ItemProperty -LiteralPath $run -Name $RunValue
            Remove-ItemProperty -LiteralPath "Registry::HKEY_USERS\$sid\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run" `
                -Name $RunValue -ErrorAction SilentlyContinue
            Write-Log "Removed the start-with-Windows entry of $sid."
        }
    }
}

try {
    switch ($Action) {
        'InstallPrinter' { Install-Printer }
        'RemovePrinter' { Remove-DuplexPrinter }
        'StopApp' { Stop-DuplexPrint }
        'RemoveStartupEntries' { Remove-StartupEntries }
    }
    exit 0
}
catch {
    Write-Log "FAILED: $($_.Exception.Message)"
    exit 1
}
