# Runs inside Windows Sandbox (see sandbox.sh): Magic dungeons' guard as a real service, used by two
# standard users (ana, cai), a second administrator (bea) and the Sandbox's own administrator. C:\Kit is the
# build (read only); everything is written to C:\Results. Shuts the Sandbox down when it's done.
$ErrorActionPreference = 'Continue'
$results = 'C:\Results'; $report = "$results\results.txt"
$hde = 'C:\Program Files\HUMA'; $guard = "$hde\Dungeons\Huma.DungeonGuard.exe"
$shared = 'C:\Shared'
$store = 'C:\Windows\System32\config\systemprofile\AppData\Local\HUMA\Dungeons'
$pass = 'correct horse'; $master = 'the master one'
$script:passed = 0; $script:failed = 0

function Say($text) { Add-Content $report $text -Encoding utf8 }
function Check($what, $good, $detail = '') {
    if ($good) { $script:passed++ } else { $script:failed++ }
    Say ("  {0} {1}{2}" -f ($(if ($good) { 'ok  ' } else { 'FAIL' })), $what, $(if ($detail) { "  [$detail]" } else { '' }))
}
function Answers([string[]]$lines) { if ($lines) { Set-Content "$shared\answers.txt" $lines -Encoding ascii } else { Set-Content "$shared\answers.txt" @() -Encoding ascii } }
function Credential($name, $password) { New-Object PSCredential($name, (ConvertTo-SecureString $password -AsPlainText -Force)) }

# A command line, through cmd, as someone (no credential: this account): its output and exit code.
function Run($credential, $line, [switch]$Background) {
    $id = [guid]::NewGuid().ToString('N').Substring(0, 8)
    $out = "$shared\$id.out"
    Set-Content "$shared\$id.cmd" "@echo off`r`n(whoami) > $out`r`n$line >> $out 2>&1`r`n>> $out echo exit=%errorlevel%" -Encoding ascii
    $how = @{ FilePath = 'cmd.exe'; ArgumentList = "/c $shared\$id.cmd"; WorkingDirectory = $shared; PassThru = $true; WindowStyle = 'Hidden' }
    if ($credential) { $how.Credential = $credential }
    $p = Start-Process @how
    if ($Background) { return @{ Process = $p; Out = $out } }
    $p.WaitForExit()
    Result $out
}
function Result($out) {
    $text = @(Get-Content $out)
    $exit = ($text | Where-Object { $_ -like 'exit=*' } | Select-Object -Last 1) -replace 'exit=', ''
    @{ Who = $text[0]; Exit = $(if ($exit) { [int]$exit } else { -1 }); Said = (($text | Select-Object -Skip 1 | Where-Object { $_ -notlike 'exit=*' }) -join ' | ') }
}
# The guard's command line, as someone, with lines for its input.
function Ask($credential, $arguments, [string[]]$lines = @()) {
    $in = "$shared\in-$([guid]::NewGuid().ToString('N').Substring(0, 6)).txt"
    Set-Content $in $lines -Encoding ascii
    Run $credential "`"$guard`" $arguments < $in"
}
function State($exe) { (Ask $null "state `"$exe`"").Said }
function Wait($until, $ms) { $w = [Diagnostics.Stopwatch]::StartNew(); while ($w.ElapsedMilliseconds -lt $ms -and -not (& $until)) { Start-Sleep -Milliseconds 50 } }
function Size($file) { if (Test-Path $file) { (Get-Item $file).Length } else { 0 } }
function Service { (Get-Service HumaDungeons).Status.ToString() }
# The administrator helper's job (a program with a window of its own: waited for): its exit code.
function Helper($job) { (Start-Process "$hde\AdminHelper\Huma.AdminHelper.exe" -ArgumentList $job -Wait -PassThru).ExitCode }
function StopGuard { Stop-Service HumaDungeons -Force; Wait { (Service) -eq 'Stopped' } 10000 }

try {
    New-Item -ItemType Directory -Force $results, $shared, "$hde\Dungeons" | Out-Null
    icacls $shared /grant 'Everyone:(OI)(CI)F' | Out-Null
    $os = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    Say "Magic dungeons' guard in Windows Sandbox, $(Get-Date -Format 'yyyy-MM-dd HH:mm'), build $($os.CurrentBuild).$($os.UBR), UAC $((Get-ItemProperty HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System).EnableLUA)"
    Copy-Item C:\Kit\Huma.exe $hde
    Copy-Item C:\Kit\Dungeons\* "$hde\Dungeons"
    New-Item -ItemType Directory -Force "$hde\AdminHelper" | Out-Null
    Copy-Item C:\Kit\AdminHelper\* "$hde\AdminHelper"
    net user ana 'Ana-pass-1234' /add | Out-Null
    net user bea 'Bea-pass-1234' /add | Out-Null
    net localgroup Administrators bea /add | Out-Null
    net user cai 'Cai-pass-1234' /add | Out-Null
    $ana = Credential 'ana' 'Ana-pass-1234'; $bea = Credential 'bea' 'Bea-pass-1234'; $cai = Credential 'cai' 'Cai-pass-1234'

    Say "`nTurning it on (the administrator helper, as the module's page does)"
    $on = Helper 'dungeons-on'
    $image = (Get-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Services\HumaDungeons -ErrorAction SilentlyContinue).ImagePath
    Check 'the helper makes the guard a service' ($on -eq 0 -and $image -eq "`"$guard`"") "exit $on, $image"
    $sd = (sc.exe sdshow HumaDungeons) -join ''
    Check 'every signed-in user may start it, nothing more' ($sd -match '\(A;;CCLCSWRPLOCRRC;;;AU\)') $sd
    Check 'it starts on demand' ((Get-Service HumaDungeons).StartType -eq 'Manual')
    Check 'turning it on again changes nothing' ((Helper 'dungeons-on') -eq 0)

    Say "`nSetting up"
    Check 'the guard runs only once asked for' ((Service) -eq 'Stopped')
    $r = Ask $ana 'setup' @('ana everyday', 'ana master')
    Check 'a standard user can''t set it up first (she''d hold the master password)' ($r.Exit -ne 0 -and $r.Said -match 'administrator') $r.Said
    $r = Ask $null 'setup' @($pass, $master)
    Check 'setup gives the recovery code' ($r.Exit -eq 0 -and $r.Said -match 'Recovery code') $r.Said
    $code = ($r.Said -replace '.*: ', '').Trim()
    Check 'asking started the guard' ((Service) -eq 'Running')
    # Its pipe under Windows' protected names, which no standard user can make first; the old name too, for old launchers.
    $pipes = [IO.Directory]::GetFiles('\\.\pipe\')
    Check 'the guard''s pipe has the protected name' ($pipes -contains '\\.\pipe\ProtectedPrefix\Administrators\HUMA-dungeons') (($pipes -like '*HUMA*') -join ', ')
    Check 'and the old one still' ($pipes -contains '\\.\pipe\HUMA-dungeons')
    $r = Run $ana 'powershell -NoProfile -Command "try { $null = [IO.Pipes.NamedPipeServerStream]::new(''ProtectedPrefix\Administrators\HUMA-squat''); ''made'' } catch { ''refused'' }"'
    Check 'a standard user can''t make a pipe there' ($r.Said -match 'refused') $r.Said
    $r = Ask $ana 'setup' @('mine', 'mine too')
    Check 'a second setup is refused' ($r.Exit -ne 0) $r.Said
    $r = Run $ana "type `"$store\vault.json`""
    Check 'ana can''t read the store' ($r.Exit -ne 0) $r.Said
    $r = Run $null "type `"$store\vault.json`""
    Check 'nor can an administrator, without taking it over' ($r.Exit -ne 0) $r.Said

    Say "`nLocking"
    $apps = 'C:\Apps\T\app.exe'; $pf = 'C:\Program Files\T\app.exe'
    foreach ($exe in $apps, $pf) { New-Item -ItemType Directory -Force (Split-Path $exe) | Out-Null; Copy-Item C:\Kit\v1.exe $exe }
    $r = Ask $ana "lock `"$apps`"" @('wrong')
    Check 'ana, a wrong password: not locked' ($r.Exit -ne 0 -and (State $apps) -eq 'NotLocked') $r.Said
    $r = Ask $ana "lock `"$apps`"" @($pass)
    Check 'ana locks a program she could change herself' ($r.Exit -eq 0 -and (State $apps) -eq 'Locked') $r.Said
    $r = Ask $ana "lock `"$pf`"" @($pass)
    Check 'not one in Program Files' ($r.Exit -ne 0 -and (State $pf) -eq 'NotLocked') $r.Said
    $r = Ask $ana "lock C:\Windows\notepad.exe" @($pass)
    Check 'nor one of Windows''' ($r.Exit -ne 0) $r.Said
    $r = Ask $bea "lock `"$pf`"" @($pass)
    Check 'an administrator locks the one in Program Files' ($r.Exit -eq 0 -and (State $pf) -eq 'Locked') $r.Said
    Check 'only the launcher is left beside it' (((Get-ChildItem (Split-Path $pf)).Name -join ',') -eq 'app.exe') ((Get-ChildItem (Split-Path $pf)).Name -join ',')

    Say "`nOpening"
    StopGuard
    Answers @($pass)
    $r = Run $ana "`"$apps`" version"
    Check 'ana, the password: it runs (the launcher started the guard)' ($r.Exit -eq 7 -and $r.Said -match 'version one') "exit $($r.Exit): $($r.Said)"
    Wait { (State $apps) -eq 'Locked' } 5000
    Check 'locked again after' ((State $apps) -eq 'Locked')
    Answers @()
    $r = Run $ana "`"$apps`" version"
    Check 'no password: not run' ($r.Exit -eq 1223) "exit $($r.Exit)"
    Remove-Item "$shared\asked.txt" -ErrorAction SilentlyContinue
    Answers @('wrong', $pass)
    $r = Run $ana "`"$apps`" version"
    Check 'a wrong one, then the right one: asked again, and it runs' ($r.Exit -eq 7 -and (Get-Content "$shared\asked.txt") -match '--again 0') ((Get-Content "$shared\asked.txt") -join ' / ')
    Answers @($pass)
    $r = Run $ana "echo from outside| `"$apps`" echo `"two words`" x"
    Check 'arguments, input and output arrive as given' ($r.Exit -eq 3 -and $r.Said -match '\[two words\] \| \[x\] \| in:from outside') "exit $($r.Exit): $($r.Said)"
    foreach ($who in @(@{ Name = 'ana (standard)'; Cred = $ana }, @{ Name = 'bea (administrator)'; Cred = $bea }, @{ Name = 'this account (elevated)'; Cred = $null })) {
        Answers @($pass)
        $r = Run $who.Cred "`"$pf`" version"
        Check "$($who.Name), the one in Program Files: runs" ($r.Exit -eq 7 -and $r.Said -match 'version one') "exit $($r.Exit): $($r.Said)"
        Wait { (State $pf) -eq 'Locked' } 5000 # until the prompt comes, a start while it's still open is stopped
    }
    Wait { (State $pf) -eq 'Locked' } 5000
    Check 'locked again after' ((State $pf) -eq 'Locked')
    Copy-Item $apps "$shared\copy.exe"
    Answers @($pass)
    $r = Run $ana "`"$shared\copy.exe`" version"
    Check 'a copy of the launcher elsewhere opens nothing' ($r.Exit -eq 5) "exit $($r.Exit): $($r.Said)"

    Say "`nWhile ana has it open"
    Answers @($pass)
    $first = Run $ana "`"$pf`" work $shared\first.txt 45000" -Background
    Wait { (Size "$shared\first.txt") -gt 0 } 15000
    Check 'ana has it open' ((Size "$shared\first.txt") -gt 0)
    # cai never gave the password, so the open program doesn't let her run it (nor read it): a start she
    # could make, she could hold suspended and read the program out of while she's asked.
    Answers @($pass)
    $r = Run $cai "`"$pf`" work $shared\cai.txt 2000"
    Check 'cai (standard, never gave the password) starts it: refused by Windows' ((Size "$shared\cai.txt") -eq 0 -and $r.Exit -eq 5) "exit $($r.Exit); $($r.Said)"
    foreach ($who in @(@{ Name = 'ana again'; Cred = $ana; File = 'ana2' }, @{ Name = 'bea (administrator)'; Cred = $bea; File = 'bea' }, @{ Name = 'this account (elevated)'; Cred = $null; File = 'admin' })) {
        Remove-Item "$shared\asked.txt" -ErrorAction SilentlyContinue
        Answers @($pass)
        $r = Run $who.Cred "`"$pf`" work $shared\$($who.File).txt 2000"
        $wrote = Size "$shared\$($who.File).txt"
        $asked = (Get-Content "$shared\asked.txt" -ErrorAction SilentlyContinue) -join ' / '
        Check "$($who.Name) starts it: held, asked, and with the password it goes on" ($wrote -ge 20 -and $r.Exit -eq 0 -and $asked -match '--dungeon-ask') "exit $($r.Exit), wrote $wrote bytes; asked: $asked; $($r.Said)"
        Answers @()
        $r = Run $who.Cred "`"$pf`" work $shared\$($who.File)-no.txt 2000"
        $wrote = Size "$shared\$($who.File)-no.txt"
        Check "$($who.Name) starts it without the password: ended before it ran" ($wrote -lt 20 -and $r.Exit -eq 1223) "exit $($r.Exit), wrote $wrote bytes; $($r.Said)"
    }
    $r = Run $cai "copy `"$pf`" $shared\cai-copy.exe"
    Check 'cai can''t copy the open program' ($r.Exit -ne 0) $r.Said
    $r = Run $bea "copy `"$pf`" $shared\bea-copy.exe"
    Say "  (an administrator copying it: exit $($r.Exit); expected to work, administrators can always)"
    $first.Process.WaitForExit()
    Wait { (State $pf) -eq 'Locked' } 8000
    Check 'ana closes it: locked' ((State $pf) -eq 'Locked')
    Answers @()
    $r = Run $bea "`"$pf`" version"
    Check 'and the launcher is everyone''s again (bea is asked, not refused)' ($r.Exit -eq 1223) "exit $($r.Exit): $($r.Said)"

    Say "`nWrong passwords"
    Remove-Item "$shared\asked.txt" -ErrorAction SilentlyContinue
    Answers @('w1', 'w2', 'w3', 'w4')
    $r = Run $ana "`"$apps`" version"
    $asked = (Get-Content "$shared\asked.txt") -join ' / '
    Check 'after the fourth, a wait is asked for' ($r.Exit -eq 1223 -and $asked -match '--again 1') $asked
    Start-Sleep 2

    Say "`nUpdates, crashes, the guard stopped"
    Copy-Item C:\Kit\v2.exe $pf -Force
    $w = [Diagnostics.Stopwatch]::StartNew()
    Wait { (State $pf) -eq 'Locked' } 10000
    Check 'an update over the launcher: locked by the guard within seconds' ((State $pf) -eq 'Locked') "$($w.ElapsedMilliseconds) ms"
    Answers @($pass)
    $r = Run $ana "`"$pf`" version"
    Check 'opened, it''s the new version' ($r.Exit -eq 7 -and $r.Said -match 'version two') $r.Said
    Wait { (State $pf) -eq 'Locked' } 5000
    Check 'and locked' ((State $pf) -eq 'Locked')
    Answers @($pass)
    $open = Run $ana "`"$pf`" work $shared\stopped.txt 6000" -Background
    Wait { (Size "$shared\stopped.txt") -gt 0 } 15000
    StopGuard
    $before = Size "$shared\stopped.txt"; Start-Sleep 1
    Check 'the guard stopped while it''s open: it goes on running' ((Size "$shared\stopped.txt") -gt $before)
    Check '…and it''s locked again (asking starts the guard)' ((State $pf) -eq 'Locked')
    $open.Process.WaitForExit()
    Remove-Item $apps
    Wait { Test-Path $apps } 10000
    Check 'the launcher deleted: put back by the guard within seconds' ((State $apps) -eq 'Locked' -and (Test-Path $apps))
    Remove-Item $apps; StopGuard
    Check 'deleted while the guard was stopped: put back when it starts' ((State $apps) -eq 'Locked' -and (Test-Path $apps))

    Say "`nA junction in the folder's place (the guard is SYSTEM: it must do nothing through it)"
    $victim = 'C:\Victim'
    New-Item -ItemType Directory -Force $victim | Out-Null
    Set-Content "$victim\app.exe.opening" 'keep' -Encoding ascii
    Set-Content "$victim\app.exe.leaving-1" 'keep' -Encoding ascii
    icacls $victim /inheritance:r /grant 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' | Out-Null
    $r = Run $ana "move C:\Apps\T C:\Apps\T-moved && mklink /J C:\Apps\T $victim"
    Check 'ana puts a junction in her program''s folder''s place' ($r.Exit -eq 0) $r.Said
    Check 'told as missing' ((State $apps) -eq 'Missing') (State $apps)
    Start-Sleep 65 # the guard looks at every locked program once a minute
    $left = (Get-ChildItem $victim -Force).Name -join ','
    Check 'a minute later, nothing behind the junction was deleted, written or added' ($left -eq 'app.exe.leaving-1,app.exe.opening' -and (Get-Content "$victim\app.exe.opening") -eq 'keep') $left
    $r = Run $ana "rmdir C:\Apps\T && move C:\Apps\T-moved C:\Apps\T"
    Wait { (State $apps) -eq 'Locked' } 5000
    Check 'the folder back: locked as before' ((State $apps) -eq 'Locked') "$(State $apps): $($r.Said)"

    Say "`nPasswords"
    $r = Ask $ana 'reset' @($pass, 'a new one')
    Check 'the everyday password can''t reset itself' ($r.Exit -ne 0) $r.Said
    $r = Ask $ana 'reset' @($master, 'a new one')
    Check 'the master password resets it' ($r.Exit -eq 0) $r.Said
    Answers @('a new one')
    $r = Run $ana "`"$apps`" version"
    Check 'the new one opens' ($r.Exit -eq 7) "exit $($r.Exit)"
    $r = Ask $ana 'reset' @($code.ToLower().Replace('-', ' '), $pass)
    Check 'so does the recovery code, typed any way' ($r.Exit -eq 0) $r.Said
    $r = Ask $ana "free `"$apps`"" @($pass)
    Check 'ana sets hers free: the original, as it was' ($r.Exit -eq 0 -and (Get-FileHash $apps).Hash -eq (Get-FileHash C:\Kit\v1.exe).Hash) $r.Said
    $r = Ask $null 'list'
    Say "  (what's locked now: $($r.Said))"

    Say "`nTurning it off"
    Check 'refused while something is locked' ((Helper 'dungeons-off') -eq 3 -and (Get-Service HumaDungeons -ErrorAction SilentlyContinue))
    $r = Ask $null "free `"$pf`"" @($pass)
    Check 'the administrator sets the one in Program Files free' ($r.Exit -eq 0) $r.Said
    $off = Helper 'dungeons-off'
    Wait { -not (Get-Service HumaDungeons -ErrorAction SilentlyContinue) } 5000
    Check 'with nothing locked, the service is gone' ($off -eq 0 -and -not (Get-Service HumaDungeons -ErrorAction SilentlyContinue)) "exit $off"
    Check 'and a launcher''s asking finds no guard' (-not (Get-Process Huma.DungeonGuard -ErrorAction SilentlyContinue))
}
catch { Say "STOPPED: $_ $($_.ScriptStackTrace)" }
finally {
    Say "`n$script:passed passed, $script:failed failed"
    # The guard's log is SYSTEM's only: copied out by a task run as SYSTEM.
    schtasks /create /tn CopyLog /ru SYSTEM /sc once /st 23:59 /f /tr "cmd /c copy `"$store\log.txt`" $results\guard-log.txt" | Out-Null
    schtasks /run /tn CopyLog | Out-Null
    Start-Sleep 3
    Copy-Item "$shared\*.out" $results -ErrorAction SilentlyContinue
    Set-Content "$results\done.txt" 'done'
    if (-not (Test-Path C:\Kit\keep-open)) { shutdown /s /t 5 }
}
