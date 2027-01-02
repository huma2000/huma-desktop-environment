# Runs inside Windows Sandbox (see desktop.sh): the volume widget's mixer, a flyout's place over its
# dock with a Windows taskbar that hides by itself, and new desktop items going to their gardens.
$ErrorActionPreference = 'Continue'
$results = 'C:\Results'; $report = "C:\results.txt"; $shared = 'C:\Users\Public\hdecheck'; $hde = 'C:\HDE'
$data = "$env:APPDATA\HUMA"; $desktop = [Environment]::GetFolderPath('Desktop'); $public = 'C:\Users\Public\Desktop'
$user = New-Object PSCredential('hde', (ConvertTo-SecureString 'Hde-pass-1234' -AsPlainText -Force))
function Say($text) { Add-Content $report $text -Encoding utf8 }
function Check($name, $ok, $detail) { Say "$(if ($ok) { 'PASS' } else { 'FAIL' })  $name$(if ($detail) { " ($detail)" })" }
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices;
public static class T {
  public struct R { public int Left, Top, Right, Bottom; }
  delegate bool P(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(P p, IntPtr l);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
  public static System.Collections.Generic.List<int[]> All(string title) { var f = new System.Collections.Generic.List<int[]>(); EnumWindows((h, l) => { var t = new StringBuilder(100); GetWindowText(h, t, 100); R r; if (t.ToString() == title && IsWindowVisible(h) && GetWindowRect(h, out r) && r.Right > r.Left) f.Add(new[] { r.Left, r.Top, r.Right, r.Bottom }); return true; }, IntPtr.Zero); return f; }
  public static int[] Find(string title) { int[] f = null; EnumWindows((h, l) => { var t = new StringBuilder(100); GetWindowText(h, t, 100); R r; if (t.ToString() == title && IsWindowVisible(h) && GetWindowRect(h, out r) && r.Right > r.Left) { f = new[] { r.Left, r.Top, r.Right, r.Bottom }; return false; } return true; }, IntPtr.Zero); return f; }
}
"@
[T]::SetProcessDPIAware() | Out-Null
function Shot($file) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $bmp.Save("$results\$file.png"); $bmp.Dispose()
}
function AsUser($file, $arguments, $in = 'C:\', [switch]$Wait) {
    $a = @{ FilePath = $file; Credential = $user; LoadUserProfile = $true; WorkingDirectory = $in; Wait = $Wait }
    if ($arguments) { $a.ArgumentList = $arguments }
    Start-Process @a
}
function Click($x, $y, $down = 2, $up = 4) { [T]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 600; [T]::mouse_event($down, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 60; [T]::mouse_event($up, 0, 0, 0, [IntPtr]::Zero) }
function Garden($title) { $c = Get-Content "$data\Gardens\config.json" -Raw | ConvertFrom-Json; @($c.Gardens | Where-Object Title -eq $title | ForEach-Object { $_.Tabs } | ForEach-Object { $_.Items } | Where-Object { $_ } | ForEach-Object { Split-Path $_ -Leaf }) }
function Sound() { Remove-Item "$shared\state.txt" -ErrorAction SilentlyContinue; AsUser 'C:\Probe\Huma.Tests.exe' "state $shared\state.txt" -Wait; Get-Content "$shared\state.txt" -ErrorAction SilentlyContinue }
function Work() { Add-Type -AssemblyName System.Windows.Forms; powershell -NoProfile -Command "Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Bottom" }
function Until($test, $seconds = 120) { for ($i = 0; $i -lt $seconds; $i += 2) { if (& $test) { return $true }; Start-Sleep 2 }; $false }
function Modules($gardens, $docks) { Set-Content "$data\huma.json" "{ `"Modules`": { `"gardens`": $gardens, `"magicstart`": false, `"magicdesktops`": false, `"magicsets`": false, `"magicdocks`": $docks, `"magicwheel`": false, `"quicksettings`": false, `"magicsnap`": false, `"spells`": false } }" -Encoding utf8 }
function Stop-Hde { AsUser "$hde\Huma.exe" '--exit' $hde -Wait; Start-Sleep 3; Get-Process Huma -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1 }
function Stop-Mine { Start-Process "$hde\Huma.exe" '--exit' -WorkingDirectory $hde -Wait; Start-Sleep 3; Get-Process Huma -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1; Copy-Item "$data\huma.log" "$results\gardens.log"; Copy-Item "$data\Gardens\config.json" $results }
try {
    New-Item -ItemType Directory -Force $shared | Out-Null
    icacls $shared /grant 'Everyone:(OI)(CI)M' | Out-Null
    net user hde 'Hde-pass-1234' /add | Out-Null
    robocopy C:\Kit\publish $hde /E /NFL /NDL /NJH /NJS /NP | Out-Null
    robocopy C:\Kit\probe C:\Probe /E /NFL /NDL /NJH /NJS /NP | Out-Null
    # Gardens, as the Sandbox's own user with its own Explorer: both at the same level, as on a real PC.
    New-Item -ItemType Directory -Force "$data\Gardens" | Out-Null
    Modules 'true' 'false'
    Set-Content "$data\Gardens\config.json" '{ "Version": 8, "Desktop": "DrawnByHde", "Gardens": [ { "Id": "11111111-1111-1111-1111-111111111111", "Title": "Apps", "X": 40, "Y": 40, "Width": 300, "Height": 230 }, { "Id": "22222222-2222-2222-2222-222222222222", "Title": "Texts", "X": 360, "Y": 40, "Width": 300, "Height": 230 } ], "Rules": [ { "Id": "33333333-3333-3333-3333-333333333333", "Enabled": true, "Garden": "11111111-1111-1111-1111-111111111111", "Extensions": [ ".lnk" ] }, { "Id": "44444444-4444-4444-4444-444444444444", "Enabled": true, "Garden": "22222222-2222-2222-2222-222222222222", "Extensions": [ ".txt" ] } ] }' -Encoding utf8
    Set-Content "$desktop\loose.txt" 'there before HDE'
    Start-Process "$hde\Huma.exe" -WorkingDirectory $hde
    # It asks to turn Auto arrange off: Yes.
    if (Until { [T]::Find('Gardens') } 40) { $ask = [T]::Find('Gardens'); Start-Sleep 1; Click ($ask[2] - 136) ($ask[3] - 20) }
    Check 'Gardens has looked at the desktop' (Until { (Get-Content "$data\Gardens\config.json" -Raw) -match 'DesktopSeen' } 180)
    Start-Sleep 5; Shot 'started'

    Say "`n== New desktop items"
    Check 'what was there before stays loose' ((Garden 'Texts') -notcontains 'loose.txt') ((Garden 'Texts') -join ', ')
    $shell = New-Object -ComObject WScript.Shell
    $l = $shell.CreateShortcut("$public\Installed.lnk"); $l.TargetPath = "$env:WINDIR\notepad.exe"; $l.Save()
    Set-Content "$desktop\live.txt" 'x'
    Set-Content "$desktop\download.txt.crdownload" 'x'; Start-Sleep 3; Rename-Item "$desktop\download.txt.crdownload" 'download.txt'
    Check 'an installer''s shortcut on the shared desktop goes to its garden' (Until { (Garden 'Apps') -contains 'Installed.lnk' }) ((Garden 'Apps') -join ', ')
    Check 'a new file goes to its garden' (Until { (Garden 'Texts') -contains 'live.txt' } 20) ((Garden 'Texts') -join ', ')
    Check 'a finished download goes to its garden' (Until { (Garden 'Texts') -contains 'download.txt' } 20)
    1..400 | ForEach-Object { [IO.File]::WriteAllText("$desktop\many$_.txt", 'x') }
    Check '400 files at once all do' (Until { @((Garden 'Texts') | Where-Object { $_ -like 'many*' }).Count -eq 400 }) "$(@((Garden 'Texts') | Where-Object { $_ -like 'many*' }).Count)"
    Remove-Item "$desktop\many*.txt"
    $from = Get-Date
    Check 'and go when deleted' (Until { @((Garden 'Texts') | Where-Object { $_ -like 'many*' }).Count -eq 0 }) "$([int]((Get-Date) - $from).TotalSeconds) s"
    Start-Process 'C:\Probe\Huma.Tests.exe' "route $shared\mine.txt" -Wait; Get-Content "$shared\mine.txt" | ForEach-Object { Say "  route, as this user: $_" }

    Say "`n== What comes while HDE isn't running"
    Stop-Mine
    $l = $shell.CreateShortcut("$public\Meanwhile.lnk"); $l.TargetPath = "$env:WINDIR\notepad.exe"; $l.Save()
    Set-Content "$desktop\meanwhile.txt" 'x'; Start-Sleep 4
    Start-Process "$hde\Huma.exe" -WorkingDirectory $hde
    Check 'goes to its gardens when it starts' (Until { (Garden 'Apps') -contains 'Meanwhile.lnk' -and (Garden 'Texts') -contains 'meanwhile.txt' } 180) "$((Garden 'Apps') -join ', ') | $((Garden 'Texts') -join ', ')"
    Check 'what was left loose stays so' ((Garden 'Texts') -notcontains 'loose.txt')
    Start-Sleep 20; Shot 'again'
    Stop-Mine

    # As the Sandbox's own user: Windows' media service runs per signed-in user, and the test user has none.
    Say "`n== Now playing's buttons"
    New-Item -ItemType Directory -Force "$data\MagicDocks" | Out-Null
    Modules 'false' 'true'
    Set-Content "$data\MagicDocks\docks.json" '{ "Docks": [ { "Name": "Dock 1", "Edge": "Bottom", "Align": "Center", "Mode": "Reserve", "IconSize": 24, "HideTaskbar": true, "Tabs": [ { "Items": [ { "Kind": "Widget", "Widget": { "Kind": "NowPlaying" } } ] } ] } ] }' -Encoding utf8
    Start-Process "$hde\Huma.exe" -WorkingDirectory $hde
    Until { [T]::Find('HUMA dock') } | Out-Null; Start-Sleep 10; Shot 'silent'
    $asked = "$shared\asked.txt"; $before = [T]::Find('HUMA dock')
    Start-Process 'C:\Probe\Huma.Tests.exe' "play $asked"
    Until { Test-Path $asked } 30 | Out-Null; Start-Sleep 6; Shot 'playing'
    $dock = [T]::Find('HUMA dock'); $y = [int](($dock[1] + $dock[3]) / 2)
    Check 'the dock grows when something plays' ($dock[2] - $dock[0] -gt $before[2] - $before[0] + 60) "$($before -join ',') then $($dock -join ',')"
    function Asked($name, $what) { Start-Sleep 3; Check $name (@(Get-Content $asked)[-1] -match $what) @(Get-Content $asked)[-1] }
    $right = $dock[2] - 10 # the buttons, 20 wide each, from the dock's end
    Click ($right - 10) $y; Asked 'next' 'button Next'
    Click ($right - 50) $y; Asked 'previous' 'button Previous'
    Click ($right - 30) $y; Asked 'pause' 'button Pause'; Shot 'paused'
    Click ($right - 30) $y; Asked 'play' 'button Play'
    Check 'no flyout from the buttons' (-not [T]::Find('HUMA widget'))
    Click ($dock[0] + 50) $y 0x20 0x40; Asked 'the middle button pauses' 'button Pause'
    Click ($dock[0] + 50) $y; Start-Sleep 2; Shot 'player'
    if ($f = [T]::Find('HUMA widget')) {
        # From the bottom: 14 of room, the link (about 30), the buttons (36), the time and the slider above.
        $mid = [int](($f[0] + $f[2]) / 2); $row = $null
        foreach ($up in 62, 68, 74) { Click ($mid - 70) ($f[3] - $up); Start-Sleep 2; if (@(Get-Content $asked)[-1] -match 'shuffle') { $row = $f[3] - $up; break } }
        Check 'shuffle' ($null -ne $row) @(Get-Content $asked)[-1]
        if ($row) { Click ($mid + 70) $row; Asked 'repeat' 'repeat List' }
        foreach ($up in 100, 108, 116, 124, 132) { Click $mid ($f[3] - $up); Start-Sleep 2; if (@(Get-Content $asked)[-1] -match 'position') { break } }
        Check 'the middle of the slider is the middle of the piece' (@(Get-Content $asked)[-1] -match 'position 1(19|20|21)') @(Get-Content $asked)[-1]
        Shot 'player-after'
    } else { Check 'the flyout opens' $false }
    Get-Process Huma.Tests -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Process "$hde\Huma.exe" '--exit' -WorkingDirectory $hde -Wait; Start-Sleep 3; Get-Process Huma -ErrorAction SilentlyContinue | Stop-Process -Force; Copy-Item "$data\huma.log" "$results\playing.log"

    # The Sandbox's Explorer runs as administrator, unlike a real PC's: the test user's own takes its place.
    Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon' AutoRestartShell 0 -Type DWord
    Get-Process explorer -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 3
    AsUser "$env:WINDIR\explorer.exe"; Start-Sleep 25
    # Its taskbar hides by itself from now on, as Windows' own setting does.
    Set-Content "$shared\autohide.ps1" '$k = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3"; $s = (Get-ItemProperty $k).Settings; $s[8] = 3; Set-ItemProperty $k Settings $s'
    Get-Process explorer | Stop-Process -Force; Start-Sleep 2
    AsUser 'powershell.exe' "-NoProfile -ExecutionPolicy Bypass -File $shared\autohide.ps1" -Wait
    AsUser "$env:WINDIR\explorer.exe"; Start-Sleep 20
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    Say "screen $($screen.Width)x$($screen.Height); work area's bottom with Explorer alone: $(Work)"

    $data = 'C:\Users\hde\AppData\Roaming\HUMA'
    New-Item -ItemType Directory -Force "$data\MagicDocks" | Out-Null
    Set-Content "$data\MagicDocks\docks.json" '{ "Docks": [ { "Name": "Dock 1", "Edge": "Bottom", "Align": "End", "Mode": "Reserve", "IconSize": 24, "HideTaskbar": true, "Tabs": [ { "Items": [ { "Kind": "Widget", "Widget": { "Kind": "Volume" } } ] } ] } ] }' -Encoding utf8
    Say "`n== The dock, its flyout and the space for windows"
    Modules 'false' 'true'
    AsUser "$hde\Huma.exe" $null $hde
    Until { [T]::Find('HUMA dock') } | Out-Null; Start-Sleep 12
    $dock = [T]::Find('HUMA dock'); $work = [int](Work)
    Check 'windows reach the dock' ([Math]::Abs($work - $dock[1]) -le 2) "work area to $work, dock $($dock -join ',')"
    AsUser 'powershell.exe' "-NoProfile -WindowStyle Hidden -Command `"`$p = New-Object Media.SoundPlayer 'C:\Windows\Media\Ring05.wav'; `$p.PlayLooping(); Start-Sleep 120`""; Start-Sleep 6
    $x = [int](($dock[0] + $dock[2]) / 2); $y = [int](($dock[1] + $dock[3]) / 2)
    Say "  sound: $((Sound) -join '; ')"
    Click $x $y; Start-Sleep 3
    $flyout = [T]::Find('HUMA widget'); Shot 'mixer'
    Check 'the mixer opens right above the dock' ($flyout -and ($dock[1] - $flyout[3]) -ge -4 -and ($dock[1] - $flyout[3]) -le 14) "flyout $($flyout -join ',')"
    Click $x $y; Start-Sleep 2
    Check 'and closes' (-not [T]::Find('HUMA widget'))

    Say "`n== The volume widget"
    Click $x $y 0x20 0x40; Start-Sleep 2; $muted = (Sound)[0]
    Click $x $y 0x20 0x40; Start-Sleep 2; $heard = (Sound)[0]
    Check 'the middle button mutes and unmutes' ($muted -match 'muted True' -and $heard -match 'muted False') "$muted; $heard"
    [T]::mouse_event(0x800, 0, 0, -120, [IntPtr]::Zero); Start-Sleep 2; Say "  after a notch down: $((Sound)[0])"
    AsUser 'C:\Probe\Huma.Tests.exe' "route $shared\route.txt" -Wait
    Get-Content "$shared\route.txt" | ForEach-Object { Say "  route: $_" }
    if ((Get-Content "$shared\route.txt" -Raw) -match 'sent: False') { Say 'NOT CHECKED  a program is given a device: Windows refuses it here (0x80070032; the Sandbox only has "Remote Audio")' }
    else { Check 'a program is given a device and it reads back' ((Get-Content "$shared\route.txt" -Raw) -match 'reads back the same: True') }

    Stop-Hde

    Say "`n== A dock that grows, next to one with only a clock"
    Set-Content "$data\MagicDocks\docks.json" '{ "Docks": [ { "Name": "Dock 1", "Edge": "Bottom", "Align": "Center", "Mode": "Reserve", "IconSize": 24, "HideTaskbar": true, "RunningWindows": "ThisScreenAndDesktop", "Tabs": [ { "Items": [] } ] }, { "Name": "Dock 2", "Edge": "Bottom", "Align": "End", "Mode": "Reserve", "IconSize": 24, "Tabs": [ { "Items": [ { "Kind": "Widget", "Widget": { "Kind": "Clock", "Date": true } } ] } ] } ] }' -Encoding utf8
    AsUser "$hde\Huma.exe" $null $hde
    Until { [T]::All('HUMA dock').Count -ge 2 } | Out-Null; Start-Sleep 12
    function Docks($when) {
        $tops = @([T]::All('HUMA dock') | ForEach-Object { $_[1] }); $work = [int](Work)
        Check "windows end exactly at both docks, $when" ($tops.Count -eq 2 -and $tops[0] -eq $tops[1] -and $work -eq $tops[0]) "work area to $work, docks at $($tops -join ' and ')"
    }
    Docks 'with no window open'
    AsUser "$env:WINDIR\System32\charmap.exe"; Start-Sleep 10; Shot 'grown'
    Docks 'with one open'
    Get-Process charmap -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 10
    Docks 'with it closed again'
    Stop-Hde
    Copy-Item "$data\huma.log" $results -ErrorAction SilentlyContinue
}
catch { Say "STOPPED: $_ $($_.ScriptStackTrace)" }
finally { Copy-Item $report $results; Set-Content "$results\done.txt" 'done'; if (-not (Test-Path C:\Kit\keep-open)) { shutdown /s /t 5 } }
