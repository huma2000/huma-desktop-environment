# Runs inside Windows Sandbox (see uninstall.sh): HDE's real installer, Magic dungeons turned on and two
# programs locked, then HDE uninstalled. Huma.exe's own prompt is answered through UI Automation, as a
# person would: cancelled first (the uninstall must stop, saying why, everything still locked), then a wrong password,
# then the master password (everything set free, then HDE and the guard's vault gone). C:\Kit is the build
# (read only); everything is written to C:\Results. Shuts the Sandbox down when it's done.
$ErrorActionPreference = 'Continue'
$results = 'C:\Results'; $report = "$results\results.txt"
$hde = 'C:\Program Files\HUMA'; $guard = "$hde\Dungeons\Huma.DungeonGuard.exe"
$store = 'C:\Windows\System32\config\systemprofile\AppData\Local\HUMA\Dungeons'
$pass = 'correct horse'; $master = 'the master one'
$script:passed = 0; $script:failed = 0
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ui = [Windows.Automation.AutomationElement]

function Say($text) { Add-Content $report $text -Encoding utf8 }
function Check($what, $good, $detail = '') {
    if ($good) { $script:passed++ } else { $script:failed++ }
    Say ("  {0} {1}{2}" -f ($(if ($good) { 'ok  ' } else { 'FAIL' })), $what, $(if ($detail) { "  [$detail]" } else { '' }))
}
function Wait($until, $ms) { $w = [Diagnostics.Stopwatch]::StartNew(); while ($w.ElapsedMilliseconds -lt $ms -and -not (& $until)) { Start-Sleep -Milliseconds 200 } }
# The guard's command line, with lines for its input: what it said, and its exit code.
function Ask($arguments, [string[]]$lines = @()) {
    $in = "$results\in.txt"; Set-Content $in $lines -Encoding ascii
    $out = cmd /c "`"$guard`" $arguments < $in 2>&1"
    @{ Exit = $LASTEXITCODE; Said = ($out -join ' | ') }
}
function State($exe) { (Ask "state `"$exe`"").Said }
function Installed { [bool](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object DisplayName -eq 'HUMA Desktop Environment') }

# Huma.exe's prompt (titled Magic dungeons), once it's up: its window, or null.
function Prompt($ms = 60000) {
    $found = $null
    Wait { $script:found = $ui::RootElement.FindFirst([Windows.Automation.TreeScope]::Children,
        (New-Object Windows.Automation.PropertyCondition($ui::NameProperty, 'Magic dungeons'))); $script:found } $ms
    $script:found
}
function Press($window, $name) {
    $button = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.AndCondition(
        (New-Object Windows.Automation.PropertyCondition($ui::NameProperty, $name)),
        (New-Object Windows.Automation.PropertyCondition($ui::ControlTypeProperty, [Windows.Automation.ControlType]::Button)))))
    $button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Write-Box($window, $text) {
    $box = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition($ui::IsPasswordProperty, $true)))
    $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text)
}
# Everything the prompt says (its text blocks), joined.
function Text($window) {
    ($window.FindAll([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition($ui::ControlTypeProperty, [Windows.Automation.ControlType]::Text))) |
        ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' / '
}
function Uninstall {
    $p = Start-Process msiexec.exe -ArgumentList "/x `"$msi`" /qb /l*v `"$results\uninstall-$([guid]::NewGuid().ToString('N').Substring(0, 4)).log`"" -PassThru
    $null = $p.Handle # kept, or its exit code is lost
    $p
}
# Windows Installer's own message box saying this, once it's up (anywhere: it belongs to the progress window): its window, or null.
function Message($text, $ms = 30000) {
    $found = $null
    Wait { $script:said = $ui::RootElement.FindFirst([Windows.Automation.TreeScope]::Descendants,
        (New-Object Windows.Automation.PropertyCondition($ui::NameProperty, $text))); $script:said } $ms
    $at = $script:said
    while ($at -and $at.Current.ControlType -ne [Windows.Automation.ControlType]::Window) { $at = [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($at) }
    $at
}
$stopped = "HUMA Desktop Environment wasn't uninstalled: Magic dungeons still has programs locked, and without HDE they couldn't be opened again. Uninstall it again and set them free with the master password, the recovery code or Windows Hello (or set them free in Settings, Magic dungeons, first)."

try {
    $os = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    Say "HDE's uninstall with Magic dungeons on, in Windows Sandbox, $(Get-Date -Format 'yyyy-MM-dd HH:mm'), build $($os.CurrentBuild).$($os.UBR)"
    $msi = (Get-ChildItem C:\Kit\HUMA-*.msi | Select-Object -First 1).FullName

    Say "`nInstalling"
    $p = Start-Process msiexec.exe -ArgumentList "/i `"$msi`" /qn /l*v `"$results\install.log`"" -Wait -PassThru
    Check 'HDE installs' ($p.ExitCode -eq 0 -and (Test-Path $guard)) "exit $($p.ExitCode)"
    $on = (Start-Process "$hde\AdminHelper\Huma.AdminHelper.exe" -ArgumentList 'dungeons-on' -Wait -PassThru).ExitCode
    Check 'Magic dungeons turned on' ($on -eq 0 -and (Get-Service HumaDungeons -ErrorAction SilentlyContinue)) "exit $on"
    $r = Ask 'setup' @($pass, $master)
    Check 'its passwords set' ($r.Exit -eq 0) $r.Said
    $apps = 'C:\Apps\T\app.exe'; $pf = 'C:\Program Files\T\tool.exe'
    foreach ($exe in $apps, $pf) {
        New-Item -ItemType Directory -Force (Split-Path $exe) | Out-Null
        Copy-Item C:\Kit\v1.exe $exe
        $r = Ask "lock `"$exe`"" @($pass)
        Check "locked: $exe" ($r.Exit -eq 0 -and (State $exe) -eq 'Locked') $r.Said
    }
    $original = (Get-FileHash C:\Kit\v1.exe).Hash

    Say "`nUninstalling, and giving up at the prompt"
    $u = Uninstall
    $w = Prompt
    Check 'Huma.exe asks, during the uninstall' ($null -ne $w)
    if ($w) {
        $said = Text $w
        Check 'it names what''s locked' ($said -match 'app' -and $said -match 'tool') $said
        Press $w 'Cancel'
        $m = Message $stopped
        Check 'giving up: Windows Installer says why HDE stays' ($null -ne $m)
        # Windows Installer draws its own buttons (panes to UI Automation): its window closed, which with only OK is OK.
        if ($m) { $m.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close() }
    }
    $u.WaitForExit(120000) | Out-Null
    Check 'the uninstall stopped' ($u.HasExited -and $u.ExitCode -eq 1603 -and (Installed) -and (Test-Path $guard)) "exit $($u.ExitCode)"
    Check 'everything still locked' ((State $apps) -eq 'Locked' -and (State $pf) -eq 'Locked')

    New-Item -ItemType Directory -Force C:\Spare | Out-Null; Copy-Item "$hde\AdminHelper\Huma.AdminHelper.exe" C:\Spare
    Say "`nUninstalling, with the everyday password, then the master password"
    $u = Uninstall
    $w = Prompt
    if ($w) {
        Write-Box $w $pass
        Press $w 'Set free'
        Start-Sleep 2
        $said = Text $w
        Check 'the everyday password isn''t enough' ($said -match 'isn''t the master password') $said
        Check 'and nothing was set free by it' ((State $apps) -eq 'Locked')
        Write-Box $w $master
        Press $w 'Set free'
    } else { Check 'Huma.exe asks again' $false }
    $u.WaitForExit(180000) | Out-Null
    Check 'the uninstall went on' ($u.HasExited -and $u.ExitCode -eq 0 -and -not (Installed)) "exit $($u.ExitCode)"
    Check 'both programs as they were' ((Get-FileHash $apps).Hash -eq $original -and (Get-FileHash $pf).Hash -eq $original)
    Check 'nothing left beside them' (((Get-ChildItem C:\Apps\T).Name -join ',') -eq 'app.exe' -and ((Get-ChildItem 'C:\Program Files\T').Name -join ',') -eq 'tool.exe') `
        "$((Get-ChildItem C:\Apps\T).Name -join ',') / $((Get-ChildItem 'C:\Program Files\T').Name -join ',')"
    if ((Get-FileHash $apps).Hash -eq $original) { # not while it's still a launcher: its prompt would wait for a person
        $out = & $apps version 2>&1; $code = $LASTEXITCODE
        Check 'they run with no prompt' ($code -eq 7 -and "$out" -match 'version one') "exit ${code}: $out"
    }
    Check 'the service is gone' (-not (Get-Service HumaDungeons -ErrorAction SilentlyContinue))
    Check 'so is HDE' (-not (Test-Path $hde)) ((Get-ChildItem $hde -Recurse -ErrorAction SilentlyContinue).FullName -join ', ')
    # SYSTEM's profile is SYSTEM's own: what's left there is listed by a task run as SYSTEM.
    schtasks /create /tn ListStore /ru SYSTEM /sc once /st 23:59 /f /tr "cmd /c dir /s /b /a `"$(Split-Path $store)`" > $results\left.txt 2>&1" | Out-Null
    schtasks /run /tn ListStore | Out-Null
    Wait { Test-Path "$results\left.txt" } 10000; Start-Sleep 1
    $left = (Get-Content "$results\left.txt" -ErrorAction SilentlyContinue) -join ', '
    Check 'and the guard''s vault, in SYSTEM''s profile' ($left -match 'File Not Found|cannot find') $left
    if ($left -notmatch 'File Not Found|cannot find') { # the helper's clean-up again, alone, as SYSTEM: does it work outside the installer?
        schtasks /create /tn Forget /ru SYSTEM /sc once /st 23:59 /f /tr "cmd /c C:\Spare\Huma.AdminHelper.exe forget & echo exit=%errorlevel% > $results\forget.txt & dir /s /b /a `"$(Split-Path $store)`" >> $results\forget.txt 2>&1" | Out-Null
        schtasks /run /tn Forget | Out-Null
        Wait { Test-Path "$results\forget.txt" } 10000; Start-Sleep 2
        Say "  (the clean-up alone, as SYSTEM: $((Get-Content "$results\forget.txt" -ErrorAction SilentlyContinue) -join ', '))"
    }
}
catch { Say "STOPPED: $_ $($_.ScriptStackTrace)" }
finally {
    Say "`n$script:passed passed, $script:failed failed"
    Set-Content "$results\done.txt" 'done'
    if (-not (Test-Path C:\Kit\keep-open)) { shutdown /s /t 5 }
}
