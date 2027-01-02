# Runs inside Windows Sandbox (see trayicons.sh): do icons of programs already running reach HDE's
# notification area? Each build in C:\Kit\builds is started after FakeTrumpet (and EarTrumpet, if its
# files were given), and the icon is looked for on the dock, and clicked.
$ErrorActionPreference = 'Continue'
$results = 'C:\Results'; $report = "$results\results.txt"; $shared = 'C:\Users\Public\hdecheck'
$data = 'C:\Users\hde\AppData\Roaming\HUMA'
$user = New-Object PSCredential('hde', (ConvertTo-SecureString 'Hde-pass-1234' -AsPlainText -Force))
function Say($text) { Add-Content $report $text -Encoding utf8 }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.Drawing; using System.Runtime.InteropServices;
public static class T {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
  // The middle of the magenta pixels below the given height, or empty.
  public static Point Magenta(Bitmap b, int from) {
    long x = 0, y = 0, n = 0;
    for (int j = from; j < b.Height; j++) for (int i = 0; i < b.Width; i++) { var c = b.GetPixel(i, j); if (c.R > 240 && c.G < 15 && c.B > 240) { x += i; y += j; n++; } }
    return n < 30 ? Point.Empty : new Point((int)(x / n), (int)(y / n));
  }
}
'@
function Shot($file) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $bmp.Save("$results\$file.png"); $bmp
}
function AsUser($file, $arguments, $in = 'C:\') {
    if ($arguments) { Start-Process $file -ArgumentList $arguments -Credential $user -LoadUserProfile -WorkingDirectory $in }
    else { Start-Process $file -Credential $user -LoadUserProfile -WorkingDirectory $in }
}
try {
    New-Item -ItemType Directory -Force $shared, C:\Fake | Out-Null
    icacls $shared /grant 'Everyone:(OI)(CI)M' | Out-Null
    net user hde 'Hde-pass-1234' /add | Out-Null
    Copy-Item C:\Kit\FakeTrumpet.exe C:\Fake
    # The Sandbox's Explorer runs as administrator and takes nothing HDE passes on, unlike a real PC's:
    # the test user's own takes its place.
    Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' AutoRestartShell 0 -Type DWord
    Get-Process explorer -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 3
    AsUser "$env:WINDIR\explorer.exe" $null
    Start-Sleep 25
    Say "Explorer runs as: $((Get-CimInstance Win32_Process -Filter "Name = 'explorer.exe'" | ForEach-Object { (Invoke-CimMethod $_ -MethodName GetOwner).User }) -join ', ')"
    (Shot 'explorer').Dispose()
    if (Test-Path C:\Kit\EarTrumpet) { robocopy C:\Kit\EarTrumpet C:\EarTrumpet /E /NFL /NDL /NJH /NJS /NP | Out-Null }
    foreach ($build in Get-ChildItem C:\Kit\builds -Directory | Sort-Object Name) {
        $name = $build.Name; $hde = "C:\HDE-$name"; $log = "$shared\$name.txt"
        robocopy $build.FullName $hde /E /NFL /NDL /NJH /NJS /NP | Out-Null
        Say "`n== $name ($((Get-Item "$hde\Huma.exe").VersionInfo.ProductVersion))"
        AsUser 'C:\Fake\FakeTrumpet.exe' $log
        if (Test-Path C:\EarTrumpet\EarTrumpet.exe) { AsUser 'C:\EarTrumpet\EarTrumpet.exe' $null 'C:\EarTrumpet' }
        Start-Sleep 12
        Say "  EarTrumpet running: $([bool](Get-Process EarTrumpet -ErrorAction SilentlyContinue))"
        Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force "$data\MagicDocks" | Out-Null
        Set-Content "$data\huma.json" '{ "Modules": { "gardens": false, "magicstart": false, "magicdesktops": false, "magicsets": false, "magicdocks": true, "magicwheel": false, "quicksettings": false, "magicsnap": false, "spells": false } }' -Encoding utf8
        Set-Content "$data\MagicDocks\docks.json" '{ "TrayIcons": [ { "Identity": "c:\\fake\\faketrumpet.exe|0", "Place": "Shown" }, { "Identity": "c:\\eartrumpet\\eartrumpet.exe|0", "Place": "Shown" } ], "Docks": [ { "Name": "Dock 1", "Edge": "Bottom", "Mode": "Reserve", "Tabs": [ { "Items": [ { "Kind": "Start" }, { "Kind": "NotificationArea" } ] } ] } ] }' -Encoding utf8
        $before = @(Get-Content $log -ErrorAction SilentlyContinue).Count
        AsUser "$hde\Huma.exe" $null $hde
        Start-Sleep 25
        $bar = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
        $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
        $bmp = Shot $name
        # The dock is above Explorer's taskbar (48 pixels), which may show the icon as well.
        $dock = $bmp.Clone((New-Object Drawing.Rectangle 0, 0, $screen.Width, ($screen.Height - 50)), $bmp.PixelFormat)
        $at = [T]::Magenta($dock, $screen.Height - 200)
        if ($at.IsEmpty) { Say 'FAIL  the icon is on the dock (no magenta there)' }
        else {
            Say "PASS  the icon is on the dock (at $($at.X),$($at.Y))"
            [T]::SetCursorPos($at.X, $at.Y) | Out-Null; Start-Sleep 1
            [T]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [T]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 2
            $clicks = @(Get-Content $log | Where-Object { $_ -match 'click 0x(400|202)$' })
            if ($clicks.Count -ge 2) { Say "PASS  the program hears the click ($($clicks -join ', '))" } else { Say "FAIL  the program hears the click ($($clicks -join ', '))" }
        }
        Say ("  FakeTrumpet, since HDE started: " + ((Get-Content $log | Select-Object -Skip $before) -join '; '))
        Start-Process "$hde\Huma.exe" -ArgumentList '--exit' -Credential $user -LoadUserProfile -WorkingDirectory $hde -Wait
        Start-Sleep 2
        Copy-Item "$data\huma.log" "$results\$name.log" -ErrorAction SilentlyContinue
        Get-Process Huma, FakeTrumpet, EarTrumpet -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep 3
    }
}
catch { Say "STOPPED: $_ $($_.ScriptStackTrace)" }
finally {
    Set-Content "$results\done.txt" 'done'
    if (-not (Test-Path C:\Kit\keep-open)) { shutdown /s /t 5 }
}
