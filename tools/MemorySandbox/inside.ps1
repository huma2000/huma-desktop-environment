# Runs inside Windows Sandbox (see measure.sh): HDE's published build started with a fresh profile, with
# the modules on at first and then with every module on, measured as ROADMAP.md's tables are: memory at
# start and idle (after the trim at 20 s), threads and handles, and the processor time it takes over a
# minute of doing nothing. C:\Kit is the build (read only); everything is written to C:\Results.
$ErrorActionPreference = 'Continue'
$results = 'C:\Results'; $report = "$results\results.txt"
$hde = 'C:\HDE'; $data = 'C:\Users\hde\AppData\Roaming\HUMA'
# HDE doesn't run as administrator, and the Sandbox's own account is one (with Explorer elevated too): it
# runs as a standard user, on this desktop.
$user = New-Object PSCredential('hde', (ConvertTo-SecureString 'Hde-pass-1234' -AsPlainText -Force))
function Say($text) { Add-Content $report $text -Encoding utf8 }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
$ui = [Windows.Automation.AutomationElement]
Add-Type -Namespace '' -Name Win -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
'@
function Shot($file) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object Drawing.Bitmap $b.Width, $b.Height
    [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $bmp.Save("$results\$file.png")
}

# HDE's own process (not its watchdog or helpers): started again unelevated, so found by its command line.
function Main {
    Get-CimInstance Win32_Process -Filter "Name = 'Huma.exe'" | Where-Object { $_.CommandLine -notmatch '--' } |
        ForEach-Object { Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue } | Select-Object -First 1
}
function Others { @(Get-CimInstance Win32_Process -Filter "Name = 'Huma.exe'" | Where-Object { $_.CommandLine -match '--' }) }
function Row($label, $p) {
    $p.Refresh()
    "| {0} | {1:N0} MB | {2:N0} MB | {3} / {4} |" -f $label, ($p.WorkingSet64 / 1MB), ($p.PrivateMemorySize64 / 1MB), $p.Threads.Count, $p.HandleCount
}

function Measure-Hde($name, [string[]]$on) {
    Get-Process Huma -ErrorAction SilentlyContinue | Stop-Process -Force
    Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $data | Out-Null
    # Not a first start (no welcome): which modules are on, said.
    $modules = ($on | ForEach-Object { "`"$_`": true" }) -join ', '
    Set-Content "$data\huma.json" "{ `"Modules`": { $modules } }" -Encoding utf8
    Say "`n$name ($($on -join ', '))`n"
    Say "| | Working set | Private | Threads / handles |"
    Say "|---|---|---|---|"
    $started = [Diagnostics.Stopwatch]::StartNew()
    Start-Process "$hde\Huma.exe" -Credential $user -LoadUserProfile -WorkingDirectory $hde
    while (-not ($p = Main) -and $started.Elapsed.TotalSeconds -lt 20) { Start-Sleep -Milliseconds 200 }
    if (-not $p) { Say "HDE didn't start"; return }
    # A fresh profile on a desktop that arranges its icons: Gardens asks to stop that. Answered Yes, as a
    # person would (the screen kept: the question must be over the splash).
    $asked = $null
    $w = [Diagnostics.Stopwatch]::StartNew()
    while (-not $asked -and $w.Elapsed.TotalSeconds -lt 20) {
        $asked = $ui::RootElement.FindFirst([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.AndCondition(
            (New-Object Windows.Automation.PropertyCondition($ui::ProcessIdProperty, $p.Id)),
            (New-Object Windows.Automation.PropertyCondition($ui::ClassNameProperty, '#32770')))))
        if (-not $asked) { Start-Sleep -Milliseconds 250 }
    }
    if ($asked) {
        Start-Sleep 1; Shot "$($name -replace ' ', '-')-asked"
        Say "  (asked: $($asked.Current.Name); answered Yes)"
        # A message box's buttons are windows of their own: Yes clicked by its message (no focus needed).
        $yes = [Win]::FindWindowEx([IntPtr]$asked.Current.NativeWindowHandle, [IntPtr]::Zero, 'Button', '&Yes')
        [Win]::PostMessage($yes, 0xF5 <# BM_CLICK #>, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    }
    Start-Sleep 8; Say (Row '8 s after start' $p)
    Shot ($name -replace ' ', '-')
    Start-Sleep 22; Say (Row 'idle, after the trim at 20 s' $p)
    $cpu = $p.TotalProcessorTime; $threads = @{}; foreach ($t in $p.Threads) { $threads[$t.Id] = $t.TotalProcessorTime }
    Start-Sleep 60
    $p.Refresh()
    Say (Row 'idle, 90 s in' $p)
    Say ("| peak working set | {0:N0} MB | | |" -f ($p.PeakWorkingSet64 / 1MB))
    Say ("`nProcessor time over a minute idle: {0:N0} ms" -f ($p.TotalProcessorTime - $cpu).TotalMilliseconds)
    $busy = foreach ($t in $p.Threads) { if ($threads.ContainsKey($t.Id)) { $d = ($t.TotalProcessorTime - $threads[$t.Id]).TotalMilliseconds; if ($d -gt 0) { "{0:N0} ms (thread {1}, {2})" -f $d, $t.Id, $t.PriorityLevel } } }
    if ($busy) { Say ("  by thread: " + (($busy | Sort-Object { [double]($_ -split ' ')[0] } -Descending) -join '; ')) }
    foreach ($o in Others) {
        $q = Get-Process -Id $o.ProcessId -ErrorAction SilentlyContinue
        if ($q) { Say ("  also {0}: {1:N0} MB working set, {2:N0} MB private, {3:N0} ms processor time in all" -f ($o.CommandLine -replace '^.*?Huma\.exe"?\s*', ''), ($q.WorkingSet64 / 1MB), ($q.PrivateMemorySize64 / 1MB), $q.TotalProcessorTime.TotalMilliseconds) }
    }
    Say ("`nStarting: " + ((Get-Content "$data\huma.log" -ErrorAction SilentlyContinue | Where-Object { $_ -match 'time: ' } | ForEach-Object { $_ -replace '^.*time: ', '' }) -join '; '))
    Start-Process "$hde\Huma.exe" -ArgumentList '--exit' -Credential $user -LoadUserProfile -WorkingDirectory $hde -Wait
    Start-Sleep 3
    Get-Process Huma -ErrorAction SilentlyContinue | Stop-Process -Force
}

try {
    $os = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    $screen = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    Say "HDE measured in Windows Sandbox, $(Get-Date -Format 'yyyy-MM-dd HH:mm'), build $($os.CurrentBuild).$($os.UBR), one screen $($screen.Width)x$($screen.Height), $((Get-CimInstance Win32_ComputerSystem).NumberOfLogicalProcessors) processors"
    net user hde 'Hde-pass-1234' /add | Out-Null
    # Its profile made once, before the first measure (the first sign-in takes a while).
    Start-Process cmd.exe -ArgumentList '/c setx HUMA_TIMINGS 1' -Credential $user -LoadUserProfile -WorkingDirectory C:\ -Wait # how long each module takes to start, in the log
    robocopy C:\Kit\publish $hde /E /NFL /NDL /NJH /NJS /NP | Out-Null
    Say "Version $((Get-Item "$hde\Huma.exe").VersionInfo.ProductVersion)"
    $default = 'gardens', 'magicstart', 'magicdesktops', 'magicsets', 'magicdocks', 'magicwheel', 'quicksettings', 'magicsnap', 'spells'
    Measure-Hde 'The modules on at first' $default
    Measure-Hde 'Every module' ($default + 'magictabs', 'magicdungeons')
}
catch { Say "STOPPED: $_ $($_.ScriptStackTrace)" }
finally {
    Copy-Item "$data\*.log" $results -ErrorAction SilentlyContinue
    Set-Content "$results\done.txt" 'done'
    if (-not (Test-Path C:\Kit\keep-open)) { shutdown /s /t 5 }
}
