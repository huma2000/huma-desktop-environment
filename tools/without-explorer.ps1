# Runs HUMA with Explorer stopped, to see what still works (docs/explorer-inventory.md).
#   powershell -File tools\without-explorer.ps1 [path\to\Huma.exe]
#
# Explorer is closed the clean way, as "Exit Explorer" does from the taskbar's Ctrl+Shift+right-click
# menu, so Windows doesn't start it again by itself. Explorer is always started again at the end,
# also when something fails. Save your work first: the taskbar and desktop are gone meanwhile.
# If anything goes wrong: Ctrl+Shift+Esc, then "Run new task" -> explorer.exe.
param([string]$Huma = (Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Huma\bin\Debug\net10.0-windows\Huma.exe'))
$ErrorActionPreference = 'Stop'

Add-Type -Namespace HumaTools -Name Shell -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string name);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
'@

if (-not (Test-Path $Huma)) { throw "No HUMA at $Huma (build it first, or pass its path)" }
$log = Join-Path $env:APPDATA 'HUMA\huma.log'
$logBefore = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }

$answer = Read-Host 'Explorer (taskbar and desktop) will be closed until you press Enter here. Go on? (y/n)'
if ($answer -ne 'y') { return }

try {
    $tray = [HumaTools.Shell]::FindWindow('Shell_TrayWnd', $null)
    if ($tray -eq [IntPtr]::Zero) { throw "Explorer's taskbar isn't there: is Explorer running?" }
    # WM_USER + 436: the taskbar's own "Exit Explorer".
    [void][HumaTools.Shell]::PostMessage($tray, 0x5B4, [IntPtr]::Zero, [IntPtr]::Zero)
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Process explorer -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
    if (Get-Process explorer -ErrorAction SilentlyContinue) {
        Write-Warning 'Explorer is still running (File Explorer windows run in it too?); HUMA sees it as it is.'
    }

    if (-not (Get-Process Huma -ErrorAction SilentlyContinue)) { Start-Process $Huma }
    Write-Host 'HUMA is running without Explorer. Try it out, then press Enter to bring Explorer back.'
    [void](Read-Host)
}
finally {
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
    Write-Host 'Explorer started again.'
    if ((Test-Path $log) -and (Get-Item $log).Length -gt $logBefore) {
        Write-Host "`nAdded to $log meanwhile:"
        $stream = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite')
        try { [void]$stream.Seek($logBefore, 'Begin'); (New-Object IO.StreamReader $stream).ReadToEnd() }
        finally { $stream.Dispose() }
    }
    else { Write-Host 'Nothing was added to the log.' }
}
