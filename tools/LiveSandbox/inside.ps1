# Runs inside Windows Sandbox (see checks.sh): HDE's published build, as a standard user with a fresh
# profile, checked live where unit tests can't reach. C:\Kit is the build and these scripts (read
# only); everything is written to C:\Results. Each check says PASS or FAIL, and why.
$ErrorActionPreference = 'Continue'
$results = 'C:\Results'; $report = "$results\results.txt"
$hde = 'C:\HDE'; $data = 'C:\Users\hde\AppData\Roaming\HUMA'; $shared = 'C:\Users\Public\hdecheck'
$user = New-Object PSCredential('hde', (ConvertTo-SecureString 'Hde-pass-1234' -AsPlainText -Force))
$script:passed = 0; $script:failed = 0
function Say($text) { Add-Content $report $text -Encoding utf8 }
function Check($name, [bool]$ok, $why) {
    if ($ok) { $script:passed++; Say "PASS  $name ($why)" } else { $script:failed++; Say "FAIL  $name ($why)" }
}
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
$ui = [Windows.Automation.AutomationElement]
Add-Type -Namespace '' -Name W -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetProp(IntPtr hwnd, string name);
[DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
[DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
[DllImport("user32.dll")] public static extern long GetWindowLongPtr(IntPtr hwnd, int index);
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr hwnd);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder s, int n);
[DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
public struct RECT { public int Left, Top, Right, Bottom; }
public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
public static string Class(IntPtr h) { var s = new System.Text.StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
'@
function Shot($file) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $bmp.Save("$results\$file.png")
}
function Main {
    Get-CimInstance Win32_Process -Filter "Name = 'Huma.exe'" | Where-Object { $_.CommandLine -notmatch '--' } |
        ForEach-Object { Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue } | Select-Object -First 1
}
function AsUser($file, $arguments, [switch]$Wait, [switch]$Shown) {
    $a = "-NoProfile -ExecutionPolicy Bypass -File C:\Kit\$file $arguments"
    # A hidden start would hide the process's first window too (Windows uses the start's show state).
    if ($Shown) { Start-Process powershell -ArgumentList $a -Credential $user -LoadUserProfile -WorkingDirectory C:\ }
    elseif ($Wait) { Start-Process powershell -ArgumentList $a -Credential $user -LoadUserProfile -WorkingDirectory C:\ -WindowStyle Hidden -Wait }
    else { Start-Process powershell -ArgumentList $a -Credential $user -LoadUserProfile -WorkingDirectory C:\ -WindowStyle Hidden }
}
# One question to a search pipe, asked as the test user; the answer (or FAILED: …) comes back.
function Ask($pipe, $json) {
    $name = [guid]::NewGuid().ToString('N'); $out = "$shared\answer-$name.txt"; $in = "$shared\ask-$name.json"
    Set-Content $in $json -Encoding ascii
    AsUser 'client.ps1' "-Pipe $pipe -JsonFile $in -Out $out" -Wait
    if (Test-Path $out) { (Get-Content $out -Raw).Trim() } else { 'FAILED: no answer written' }
}
function Click($x, $y, [switch]$Double) {
    [W]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 100
    $times = if ($Double) { 2 } else { 1 }
    for ($i = 0; $i -lt $times; $i++) { [W]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [W]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 60 }
}
function HdeWindows($p) {
    $list = @(); $h = [IntPtr]::Zero
    while (($h = [W]::FindWindowEx([IntPtr]::Zero, $h, [NullString]::Value, [NullString]::Value)) -ne [IntPtr]::Zero) {
        if ([W]::Pid($h) -eq $p.Id -and [W]::IsWindowVisible($h)) { $list += $h }
    }
    $list
}
# The nearest shown window above $hwnd in the windows' order (hidden ones in between are named).
function ShownAbove($hwnd) {
    $h = [W]::GetWindow($hwnd, 3)
    while ($h -ne [IntPtr]::Zero -and -not [W]::IsWindowVisible($h)) {
        $r = New-Object W+RECT; [W]::GetWindowRect($h, [ref]$r) | Out-Null
        Say ("  (hidden above it: 0x{0:X} {1} of pid {2}, {3}x{4})" -f $h.ToInt64(), [W]::Class($h), [W]::Pid($h), ($r.Right - $r.Left), ($r.Bottom - $r.Top))
        $h = [W]::GetWindow($h, 3)
    }
    $h
}
# Start's size at least: a tooltip isn't what a click opens.
function Large($hwnd) {
    $r = New-Object W+RECT; [W]::GetWindowRect($hwnd, [ref]$r) | Out-Null
    ($r.Right - $r.Left) -gt 250 -and ($r.Bottom - $r.Top) -gt 250
}
function ById($id) {
    $ui::RootElement.FindFirst([Windows.Automation.TreeScope]::Descendants,
        (New-Object Windows.Automation.PropertyCondition($ui::AutomationIdProperty, $id)))
}
function Toggled($element) {
    if (-not $element) { return $null }
    $element.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
}

function Start-Hde {
    Start-Process "$hde\Huma.exe" -Credential $user -LoadUserProfile -WorkingDirectory $hde
    $w = [Diagnostics.Stopwatch]::StartNew()
    while (-not ($p = Main) -and $w.Elapsed.TotalSeconds -lt 30) { Start-Sleep -Milliseconds 250 }
    if (-not $p) { return $null }
    # A fresh profile on a desktop that arranges its icons: Gardens asks to stop that; answered Yes.
    $w.Restart()
    while ($w.Elapsed.TotalSeconds -lt 15) {
        $asked = $ui::RootElement.FindFirst([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.AndCondition(
            (New-Object Windows.Automation.PropertyCondition($ui::ProcessIdProperty, $p.Id)),
            (New-Object Windows.Automation.PropertyCondition($ui::ClassNameProperty, '#32770')))))
        if ($asked) {
            $yes = [W]::FindWindowEx([IntPtr]$asked.Current.NativeWindowHandle, [IntPtr]::Zero, 'Button', '&Yes')
            [W]::PostMessage($yes, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
            break
        }
        Start-Sleep -Milliseconds 300
    }
    Start-Sleep 8
    $p
}
function Stop-Hde {
    Start-Process "$hde\Huma.exe" -ArgumentList '--exit' -Credential $user -LoadUserProfile -WorkingDirectory $hde -Wait
    Start-Sleep 3
    Get-Process Huma -ErrorAction SilentlyContinue | Stop-Process -Force
}

# ---------------------------------------------------------------- the checks

function Test-Tray($p) {
    Say "`n== Tray window (#8): programs find HDE's Shell_TrayWnd first; it must carry TaskbandHWND"
    $h = [IntPtr]::Zero; $first = $null
    while (($h = [W]::FindWindowEx([IntPtr]::Zero, $h, 'Shell_TrayWnd', [NullString]::Value)) -ne [IntPtr]::Zero) {
        $owner = (Get-Process -Id ([W]::Pid($h)) -ErrorAction SilentlyContinue).ProcessName
        Say ("  Shell_TrayWnd 0x{0:X} of {1}, TaskbandHWND 0x{2:X}" -f $h.ToInt64(), $owner, [W]::GetProp($h, 'TaskbandHWND').ToInt64())
        if (-not $first) { $first = $h; $firstOwner = $owner }
    }
    $found = [W]::FindWindow('Shell_TrayWnd', [NullString]::Value)
    Check 'FindWindow(Shell_TrayWnd) is HDE' ($firstOwner -eq 'Huma' -and $found -eq $first) "first is $firstOwner"
    $prop = [W]::GetProp($found, 'TaskbandHWND')
    Check 'HDE''s tray window has TaskbandHWND' ($prop -ne [IntPtr]::Zero) ("0x{0:X}" -f $prop.ToInt64())
}

function Test-AppTabs($p) {
    Say "`n== App tabs (#4): the tab isn't owned by the app's window, stays just above it, and HDE keeps working while the app hangs"
    Remove-Item "$shared\quit" -ErrorAction SilentlyContinue
    AsUser 'tabtest.ps1' '' -Shown
    $w = [Diagnostics.Stopwatch]::StartNew()
    while (($target = [W]::FindWindow([NullString]::Value, 'TabTest')) -eq [IntPtr]::Zero -and $w.Elapsed.TotalSeconds -lt 90) { Start-Sleep -Milliseconds 250 }
    if ($target -eq [IntPtr]::Zero) { Check 'test window opened' $false 'TabTest never appeared'; return }
    Start-Sleep 3
    Shot 'tabs-1-opened'
    $captionOff = ([W]::GetWindowLongPtr($target, -16) -band 0x00C00000) -ne 0x00C00000
    Check 'the window''s caption is taken off' $captionOff ("style 0x{0:X}" -f [W]::GetWindowLongPtr($target, -16))
    $tab = ShownAbove $target
    $tabIsHde = [W]::Pid($tab) -eq $p.Id
    Check 'the shown window just above it is HDE''s tab' $tabIsHde ("0x{0:X} {1} of pid {2}" -f $tab.ToInt64(), [W]::Class($tab), [W]::Pid($tab))
    if (-not $tabIsHde) { return }
    # WPF gives a window kept off the taskbar a hidden owner of HDE's own; another program's would tie HDE to it.
    $owner = [W]::GetWindow($tab, 4)
    Check 'the tab isn''t owned by another program''s window' ($owner -eq [IntPtr]::Zero -or [W]::Pid($owner) -eq $p.Id) ("owner 0x{0:X} of pid {1}, HDE is {2}" -f $owner.ToInt64(), [W]::Pid($owner), $p.Id)
    $r = New-Object W+RECT; $t = New-Object W+RECT
    [W]::GetWindowRect($target, [ref]$r) | Out-Null; [W]::GetWindowRect($tab, [ref]$t) | Out-Null
    Check 'the tab sits on the window''s top left' ([Math]::Abs($t.Left - $r.Left) -le 12 -and [Math]::Abs($t.Bottom - $r.Top) -le 12) "tab $($t.Left),$($t.Top)-$($t.Right),$($t.Bottom); window $($r.Left),$($r.Top)"

    # Another window in front, then the test window clicked back: the tab comes up with it.
    $script:other = Start-Process cmd.exe -PassThru; Start-Sleep 3
    Shot 'tabs-2-other'
    [W]::GetWindowRect($target, [ref]$r) | Out-Null
    Click ($r.Left + 40) ($r.Bottom - 30); Start-Sleep 2
    Shot 'tabs-3-back'
    $above = ShownAbove $target
    Check 'the tab is above the window again after it came back to the front' ($above -eq $tab) ("above: 0x{0:X} {1}" -f $above.ToInt64(), [W]::Class($above))

    # Moved from outside: the tab follows.
    [W]::SetWindowPos($target, [IntPtr]::Zero, 420, 330, 0, 0, 0x0001 -bor 0x0004 -bor 0x0010) | Out-Null; Start-Sleep 2
    [W]::GetWindowRect($target, [ref]$r) | Out-Null; [W]::GetWindowRect($tab, [ref]$t) | Out-Null
    Check 'the tab follows the window when it moves' ([Math]::Abs($t.Left - $r.Left) -le 12 -and [Math]::Abs($t.Bottom - $r.Top) -le 12) "tab $($t.Left),$($t.Bottom); window $($r.Left),$($r.Top)"

    # HDE's own windows clicked while the app hangs: the dock's leftmost button (Start) opens Start.
    $before = @(HdeWindows $p)
    # The dock: HDE's shown window low on the screen, wider than high; its first button is Start, as far in as half its height.
    $screenH = [Windows.Forms.Screen]::PrimaryScreen.Bounds.Height
    $d = New-Object W+RECT; $dock = $null
    foreach ($h in $before) {
        [W]::GetWindowRect($h, [ref]$d) | Out-Null
        if ($d.Top -gt $screenH - 200 -and ($d.Right - $d.Left) -gt ($d.Bottom - $d.Top) -and ($d.Bottom - $d.Top) -gt 30) { $dock = $h; break }
    }
    if (-not $dock) { Check 'dock found' $false 'no HDE window near the bottom'; return }
    $cx = [int]($d.Left + ($d.Bottom - $d.Top) / 2); $cy = [int](($d.Top + $d.Bottom) / 2)
    Say "  dock at $($d.Left),$($d.Top)-$($d.Right),$($d.Bottom); clicked at $cx,$cy"
    # First, not hung: does the click open something?
    Click $cx $cy; Start-Sleep 2
    $opened = @(HdeWindows $p | Where-Object { $before -notcontains $_ -and (Large $_) })
    Shot 'tabs-4-start'
    Check 'clicking the dock''s first button opens a window (control, app not hung)' ($opened.Count -gt 0) "$($opened.Count) new HDE window(s)"
    [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
    if ($opened.Count -gt 0) { Click $cx $cy; Start-Sleep 1 } # closed by a second click if Esc didn't
    Start-Sleep 1
    $before = @(HdeWindows $p)

    # Now hung: click the app (its input waits), then HDE's button.
    [W]::GetWindowRect($target, [ref]$r) | Out-Null
    Set-Content "$shared\hang" 'yes'
    $w.Restart(); while (-not (Test-Path "$shared\hanging") -and $w.Elapsed.TotalSeconds -lt 5) { Start-Sleep -Milliseconds 100 }
    Start-Sleep 1
    Click ($r.Left + 60) ($r.Bottom - 40); Start-Sleep -Milliseconds 700
    $hungNow = [W]::IsHungAppWindow($target)
    $w.Restart()
    Click $cx $cy
    $opened = @()
    while ($w.Elapsed.TotalSeconds -lt 6 -and $opened.Count -eq 0) { Start-Sleep -Milliseconds 200; $opened = @(HdeWindows $p | Where-Object { $before -notcontains $_ -and (Large $_) }) }
    $took = [int]$w.Elapsed.TotalMilliseconds
    $stillHanging = -not (Test-Path "$shared\hung-done")
    $res = [IntPtr]::Zero; $sw = [Diagnostics.Stopwatch]::StartNew()
    $answered = [W]::SendMessageTimeout($tab, 0, [IntPtr]::Zero, [IntPtr]::Zero, 0x2, 3000, [ref]$res) -ne [IntPtr]::Zero
    Shot 'tabs-5-hung'
    Say "  app hung: $stillHanging (IsHungAppWindow: $hungNow); HDE's tab answered WM_NULL: $answered in $($sw.ElapsedMilliseconds) ms"
    Check 'HDE opens Start while the tabbed app hangs' ($opened.Count -gt 0 -and $stillHanging) "$($opened.Count) new window(s) after $took ms, app still hung: $stillHanging"
    [Windows.Forms.SendKeys]::SendWait('{ESC}')
    $w.Restart(); while (-not (Test-Path "$shared\hung-done") -and $w.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 250 }
    Start-Sleep 2
    Set-Content "$shared\quit" 'yes'; Start-Sleep 2
    $gone = [W]::FindWindow([NullString]::Value, 'TabTest') -eq [IntPtr]::Zero
    Start-Sleep 1
    $shown = [W]::IsWindowVisible($tab)
    Check 'the tab closes with its window' ($gone -and -not $shown) "window gone: $gone, tab still shown: $shown"
}

function Test-Pipes($p) {
    Say "`n== Search pipes (#65): this user is answered; another user is not"
    $hello = '{"op":"hello"}'
    $a = Ask 'Huma.Search' $hello
    Check 'HUMA''s search pipe answers the user' ($a -match '"ok":true') ($a.Substring(0, [Math]::Min(120, $a.Length)))
    $g = Ask 'Gardens.Search' $hello
    Check 'Gardens'' search pipe answers the user' ($g -match '"ok":true') ($g.Substring(0, [Math]::Min(120, $g.Length)))
    $sid = (New-Object Security.Principal.NTAccount('hde')).Translate([Security.Principal.SecurityIdentifier]).Value
    try {
        $c = New-Object IO.Pipes.NamedPipeClientStream('.', "Huma.Search.$sid", [IO.Pipes.PipeDirection]::InOut)
        $c.Connect(2000); $c.Dispose(); $other = 'connected'
    }
    catch { $other = "$($_.Exception.InnerException.GetType().Name) $($_.Exception.InnerException.Message)".Trim() }
    Check 'another user can''t connect' ($other -ne 'connected') $other
}

function Test-SettingsRefill($p) {
    Say "`n== Gardens settings (03ab680): a change made outside the open settings page shows there"
    $list = Ask 'Huma.Search' '{"op":"find","text":"","max":200}'
    $ids = [regex]::Matches($list, '"id":"([^"]+)"') | ForEach-Object { $_.Groups[1].Value }
    $new = $ids | Where-Object { $_ -match 'NewGarden$' } | Select-Object -First 1
    $settings = $ids | Where-Object { $_ -match 'gardens\..*Settings$' } | Select-Object -First 1
    Say "  actions: new garden '$new', settings '$settings' ($(@($ids).Count) ids)"
    if (-not $new -or -not $settings) { Check 'actions found' $false ($ids -join ', '); return }
    Ask 'Huma.Search' "{`"op`":`"run`",`"id`":`"$new`"}" | Out-Null; Start-Sleep 3
    [Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep 1 # in case the new garden's title is being edited
    Shot 'settings-1-garden'
    Ask 'Huma.Search' "{`"op`":`"run`",`"id`":`"$settings`"}" | Out-Null; Start-Sleep 4
    Shot 'settings-2-open'
    $box = ById 'RolledUpBox'
    if (-not $box) {
        # On the Gardens page's own "Gardens" tab, built when it's chosen; then the garden picked in the list.
        $tabItem = $ui::RootElement.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.AndCondition(
            (New-Object Windows.Automation.PropertyCondition($ui::ProcessIdProperty, $p.Id)),
            (New-Object Windows.Automation.PropertyCondition($ui::ControlTypeProperty, [Windows.Automation.ControlType]::TabItem)),
            (New-Object Windows.Automation.PropertyCondition($ui::NameProperty, 'Gardens')))))
        if ($tabItem) { $tabItem.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2 }
        $box = ById 'RolledUpBox'
    }
    if (-not $box) {
        $item = $ui::RootElement.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition($ui::AutomationIdProperty, 'GardenList')))
        if ($item) {
            $first = $item.FindFirst([Windows.Automation.TreeScope]::Children, [Windows.Automation.Condition]::TrueCondition)
            if ($first) { $first.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2 }
        }
        $box = ById 'RolledUpBox'
    }
    if (-not $box) { Check 'the Rolled up box is found on the settings page' $false 'not in the UI tree'; return }
    $was = Toggled $box
    # The garden: HDE's window with the garden's title bar; the settings window moved off it first.
    $top = $box
    $walker = [Windows.Automation.TreeWalker]::ControlViewWalker
    while (($parent = $walker.GetParent($top)) -and $parent -ne $ui::RootElement) { $top = $parent }
    try { $top.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern).Move(900, 60) } catch { }
    Start-Sleep 1
    $gardens = $ui::RootElement.FindAll([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition($ui::ProcessIdProperty, $p.Id))) |
        Where-Object { $_.Current.Name -match 'garden' -and $_ -ne $top -and -not $_.Current.BoundingRectangle.IsEmpty }
    $garden = $gardens | Select-Object -First 1
    if (-not $gardens) { Check 'the new garden is found' $false (($ui::RootElement.FindAll([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition($ui::ProcessIdProperty, $p.Id))) | ForEach-Object { $_.Current.Name }) -join ' | '); return }
    # The page shows one garden: each garden's title double-clicked until the box changes.
    Shot 'settings-3-before'
    foreach ($garden in @($gardens)) {
        $g = $garden.Current.BoundingRectangle
        Say "  garden '$($garden.Current.Name)' at $([int]$g.Left),$([int]$g.Top) $([int]$g.Width)x$([int]$g.Height); rolled up before: $was"
        Click ([int]($g.Left + $g.Width / 2)) ([int]($g.Top + 12)) -Double
        Start-Sleep 2
        $now = Toggled (ById 'RolledUpBox')
        if ($now -ne $was) { break }
    }
    Shot 'settings-4-after'
    Check 'the settings page shows the garden rolled up by its title' ($now -ne $was -and $null -ne $now) "before $was, after $now"
}

function Test-Squatting {
    Say "`n== Search pipes squatted (#65): another user made both names first; HDE must not serve through them"
    Remove-Item "$shared\squatting" -ErrorAction SilentlyContinue
    $sid = (New-Object Security.Principal.NTAccount('hde')).Translate([Security.Principal.SecurityIdentifier]).Value
    Start-Process powershell -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File C:\Kit\squat.ps1 -Sid $sid" -WindowStyle Hidden
    $w = [Diagnostics.Stopwatch]::StartNew(); while (-not (Test-Path "$shared\squatting") -and $w.Elapsed.TotalSeconds -lt 15) { Start-Sleep -Milliseconds 200 }
    if (-not (Test-Path "$shared\squatting")) { Check 'squatter made the pipes' $false 'it did not'; return }
    $logBefore = @(Get-Content "$data\huma.log" -ErrorAction SilentlyContinue).Count
    $p = Start-Hde
    if (-not $p) { Check 'HDE started' $false 'no process'; return }
    Start-Sleep 5
    $new = @(Get-Content "$data\huma.log" -ErrorAction SilentlyContinue | Select-Object -Skip $logBefore)
    $refused = @($new | Where-Object { $_ -match 'made the pipe first' })
    $new | Where-Object { $_ -match 'search|pipe' } | Select-Object -First 6 | ForEach-Object { Say "  log: $_" }
    Check 'HDE refuses to serve pipes another user made' ($refused.Count -ge 2) "$($refused.Count) refusal(s) logged"
    Stop-Hde
}

try {
    New-Item -ItemType Directory -Force $shared | Out-Null
    icacls $shared /grant 'Everyone:(OI)(CI)M' | Out-Null
    $os = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    Say "HDE live checks in Windows Sandbox, $(Get-Date -Format 'yyyy-MM-dd HH:mm'), build $($os.CurrentBuild).$($os.UBR), screen $($screen.Width)x$($screen.Height)"
    net user hde 'Hde-pass-1234' /add | Out-Null
    # Only the test window gets an app tab (nobody else's windows change).
    Start-Process cmd.exe -ArgumentList '/c setx HUMA_TEST_TINT_ONLY TabTest' -Credential $user -LoadUserProfile -WorkingDirectory C:\ -Wait
    robocopy C:\Kit\publish $hde /E /NFL /NDL /NJH /NJS /NP | Out-Null
    Say "Version $((Get-Item "$hde\Huma.exe").VersionInfo.ProductVersion)"
    New-Item -ItemType Directory -Force $data | Out-Null
    Set-Content "$data\huma.json" '{ "Modules": { "gardens": true, "magicstart": true, "magicdocks": true, "quicksettings": true } }' -Encoding utf8
    Set-Content "$data\theme.json" '{ "TintAppTitleBars": true, "AppTabs": true }' -Encoding utf8
    # Not a first start for the modules either: no Gardens setup, and the dock a first start makes.
    New-Item -ItemType Directory -Force "$data\Gardens", "$data\MagicDocks" | Out-Null
    Set-Content "$data\Gardens\config.json" '{ "Desktop": "ExplorerIcons" }' -Encoding utf8
    Set-Content "$data\MagicDocks\docks.json" '{ "Docks": [ { "Name": "Dock 1", "Edge": "Bottom", "Mode": "Reserve", "RunningWindows": "ThisDesktop", "Tabs": [ { "Items": [ { "Kind": "Start" }, { "Kind": "NotificationArea" } ] } ] } ] }' -Encoding utf8
    $p = Start-Hde
    if (-not $p) { Say 'HDE did not start'; throw 'no HDE' }
    Shot 'started'
    foreach ($t in 'Test-Tray', 'Test-Pipes', 'Test-AppTabs', 'Test-SettingsRefill') {
        try { & $t $p } catch { Check $t $false "stopped: $_ $($_.ScriptStackTrace)" }
        # What a check opened mustn't cover the next one's windows.
        Set-Content "$shared\quit" 'yes'
        if ($script:other) { Stop-Process -Id $script:other.Id -Force -ErrorAction SilentlyContinue; $script:other = $null }
        Start-Sleep 2
        if ($p.HasExited) { Say "HDE ended during $t"; $p = Start-Hde }
    }
    Stop-Hde
    try { Test-Squatting } catch { Check 'Test-Squatting' $false "stopped: $_" }
}
catch { Say "STOPPED: $_ $($_.ScriptStackTrace)" }
finally {
    Say "`n$($script:passed) passed, $($script:failed) failed"
    Copy-Item "$data\*.log" $results -ErrorAction SilentlyContinue
    Set-Content "$results\done.txt" 'done'
    if (-not (Test-Path C:\Kit\keep-open)) { shutdown /s /t 5 }
}
