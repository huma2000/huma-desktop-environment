# Runs inside Windows Sandbox, from the .wsb that sandbox.sh writes: C:\Kit is the build (read only),
# C:\Results is where everything is written. As the Sandbox's own account (an administrator), it makes
# a standard user (ana) and a second administrator (bea), and shuts the Sandbox down when it's done.
$ErrorActionPreference = 'Continue'
$results = 'C:\Results'
$report = "$results\results.txt"
$tool = 'C:\Dungeon\tool\dungeon.exe'
$home_ = 'C:\ProgramData\Dungeon'
$shared = 'C:\Shared'
$script:passed = 0; $script:failed = 0

function Say($text) { Add-Content $report $text -Encoding utf8 }
function Check($what, $good, $detail = '') {
    if ($good) { $script:passed++ } else { $script:failed++ }
    Say ("  {0} {1}{2}" -f ($(if ($good) { 'ok  ' } else { 'FAIL' })), $what, $(if ($detail) { "  [$detail]" } else { '' }))
}
function Answers([string[]]$lines) { Set-Content "$shared\answers.txt" $lines -Encoding ascii; if (-not $lines) { Clear-Content "$shared\answers.txt" } }
function Log { if (Test-Path "$home_\log.txt") { Get-Content "$home_\log.txt" } else { @() } }
function Users($pass) { New-Object PSCredential($args[0], (ConvertTo-SecureString $pass -AsPlainText -Force)) }

# A command line, through cmd, as someone (or as this account with no credential): its output, its
# integrity level and its exit code, in a file of C:\Shared.
function Run($credential, $line, [switch]$Background) {
    $id = [guid]::NewGuid().ToString('N').Substring(0, 8)
    $out = "$shared\$id.out"
    Set-Content "$shared\$id.cmd" "@echo off`r`n(whoami & whoami /groups | findstr /c:`"Mandatory Label`") > $out`r`n$line >> $out 2>&1`r`n>> $out echo exit=%errorlevel%" -Encoding ascii
    $how = @{ FilePath = 'cmd.exe'; ArgumentList = "/c $shared\$id.cmd"; WorkingDirectory = $shared; PassThru = $true; WindowStyle = 'Hidden' }
    if ($credential) { $how.Credential = $credential }
    $p = Start-Process @how
    if ($Background) { return @{ Process = $p; Out = $out } }
    $p.WaitForExit()
    Result $out
}
function Result($out) {
    $text = Get-Content $out
    $exit = ($text | Where-Object { $_ -like 'exit=*' } | Select-Object -Last 1) -replace 'exit=', ''
    $level = if ($text -match 'High Mandatory') { 'high' } elseif ($text -match 'Medium Mandatory') { 'medium' } else { '?' }
    @{ Who = $text[0]; Level = $level; Exit = [int]$exit; Said = (($text | Select-Object -Skip 2 | Where-Object { $_ -notlike 'exit=*' }) -join ' | ') }
}
function Wait($until, $ms) { $w = [Diagnostics.Stopwatch]::StartNew(); while ($w.ElapsedMilliseconds -lt $ms -and -not (& $until)) { Start-Sleep -Milliseconds 50 } }
function Size($file) { if (Test-Path $file) { (Get-Item $file).Length } else { 0 } }
function State($exe) { (& $tool state $exe) -join '' }

try {
    New-Item -ItemType Directory -Force $results | Out-Null
    Say "Magic dungeons in Windows Sandbox, $(Get-Date -Format 'yyyy-MM-dd HH:mm')"
    $os = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
    Say "Windows $($os.DisplayVersion), build $($os.CurrentBuild).$($os.UBR); this account: $(whoami), $(if ((whoami /groups) -match 'High Mandatory') { 'elevated' } else { 'not elevated' })"
    Say "UAC: EnableLUA=$((Get-ItemProperty HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System).EnableLUA)"

    robocopy C:\Kit\tool C:\Dungeon\tool /e /njh /njs /nfl /ndl | Out-Null
    New-Item -ItemType Directory -Force C:\work, $shared | Out-Null
    icacls $shared /grant 'Everyone:(OI)(CI)F' | Out-Null
    Copy-Item C:\Kit\v1.exe, C:\Kit\v2.exe C:\work

    # ------------------------------------------------------------------ the prototype's own tests
    Say "`nThe prototype's tests, as this account, with a copy of Edge (in suite.txt)"
    $edge = 'C:\Program Files (x86)\Microsoft\Edge\Application'
    if (Test-Path "$edge\msedge.exe") { robocopy $edge C:\work\edge /e /njh /njs /nfl /ndl | Out-Null }
    $suite = & $tool test C:\work $(if (Test-Path C:\work\edge\msedge.exe) { 'C:\work\edge\msedge.exe' }) 2>&1
    $suite | Set-Content "$results\suite.txt" -Encoding utf8
    Check "all pass: $($suite[-1])" ($LASTEXITCODE -eq 0)

    # ------------------------------------------------------------------ one vault for the PC
    Say "`nOne vault for the PC, in $home_"
    [Environment]::SetEnvironmentVariable('DUNGEON_HOME', $home_, 'Machine')
    [Environment]::SetEnvironmentVariable('DUNGEON_ANSWERS', "$shared\answers.txt", 'Machine')
    $env:DUNGEON_HOME = $home_; $env:DUNGEON_ANSWERS = "$shared\answers.txt"
    & $tool setup 'correct horse' 'the master one' | Out-Null
    New-Item -ItemType File -Force "$home_\log.txt" | Out-Null
    icacls "$home_\log.txt" /grant 'Everyone:M' | Out-Null # the prototype's log, written by everyone's launchers
    Answers @()
    net user ana 'Ana-pass-1234' /add | Out-Null
    net user bea 'Bea-pass-1234' /add | Out-Null
    net localgroup Administrators bea /add | Out-Null
    $ana = Users 'Ana-pass-1234' 'ana'; $bea = Users 'Bea-pass-1234' 'bea'

    $apps = 'C:\Apps\T\app.exe'; $pf = 'C:\Program Files\T\app.exe'
    foreach ($exe in $apps, $pf) {
        New-Item -ItemType Directory -Force (Split-Path $exe) | Out-Null
        Copy-Item C:\work\v1.exe $exe
        & $tool lock $exe
    }
    Check 'both locked by this account' ((State $apps) -eq 'Locked' -and (State $pf) -eq 'Locked')
    $vaultAcl = (icacls "$home_\vault.json") -join ' '
    Say "  (the vault's permissions: $vaultAcl)"

    # ------------------------------------------------------------------ other accounts
    Say "`nOther accounts, a program in C:\Apps (where users can write)"
    foreach ($who in @(@{ Name = 'ana (standard)'; Cred = $ana }, @{ Name = 'bea (administrator)'; Cred = $bea }, @{ Name = 'this account (elevated)'; Cred = $null })) {
        Answers @()
        $r = Run $who.Cred "`"$apps`" version"
        Check "$($who.Name), no password: not run" ($r.Exit -eq 1223) "$($r.Who), $($r.Level), exit $($r.Exit)"
        Answers @('wrong')
        $r = Run $who.Cred "`"$apps`" version"
        Check "$($who.Name), a wrong one: not run" ($r.Exit -eq 1223) "exit $($r.Exit)"
        Answers @('correct horse')
        $r = Run $who.Cred "`"$apps`" version"
        Check "$($who.Name), the password: runs" ($r.Exit -eq 7 -and $r.Said -like '*version one*') "exit $($r.Exit), said: $($r.Said)"
        Check "$($who.Name): locked again after" ((State $apps) -eq 'Locked')
    }

    Say "`nA program in Program Files (users can't write there)"
    Answers @('correct horse')
    $r = Run $ana "`"$pf`" version"
    Check "ana, the password: runs" ($r.Exit -eq 7) "exit $($r.Exit), said: $($r.Said)"
    Check "and it's still locked, whole" ((State $pf) -eq 'Locked')
    Answers @('correct horse')
    $r = Run $bea "`"$pf`" version"
    Check "bea (administrator), the password: runs" ($r.Exit -eq 7) "$($r.Level), exit $($r.Exit), said: $($r.Said)"
    Answers @('correct horse')
    $r = Run $null "`"$pf`" version"
    Check "this account (elevated), the password: runs" ($r.Exit -eq 7) "exit $($r.Exit)"
    Check "locked again after" ((State $pf) -eq 'Locked')
    $r = Run $ana "copy /y C:\work\v2.exe `"$pf`""
    Check "ana can't put something else in its place" ($r.Exit -ne 0 -and (State $pf) -eq 'Locked') $r.Said
    $r = Run $ana "del `"$pf.dungeon`""
    Check "nor delete the encrypted file" (Test-Path "$pf.dungeon") $r.Said
    $r = Run $ana "del `"$apps.dungeon`" & if exist `"$apps.dungeon`" (echo still there) else (echo deleted)"
    Say "  (in C:\Apps, ana deleting the encrypted file: $($r.Said))"
    if (-not (Test-Path "$apps.dungeon")) {
        Remove-Item $apps -Force -ErrorAction SilentlyContinue
        Copy-Item C:\work\v1.exe $apps; & $tool lock $apps
    }

    # ------------------------------------------------------------------ while it's open
    function WhileOpen($title) {
        Say "`n$title"
        Remove-Item "$shared\*.txt" -Exclude answers.txt -ErrorAction SilentlyContinue
        Clear-Content "$home_\log.txt"
        Answers @('correct horse')
        $first = Run $ana "`"$apps`" work $shared\first.txt 15000" -Background
        Wait { (Size "$shared\first.txt") -gt 0 } 15000
        Check 'ana has it open' ((Size "$shared\first.txt") -gt 0)
        Answers @()
        foreach ($who in @(@{ Name = 'ana again'; Cred = $ana; File = 'ana2' }, @{ Name = 'bea'; Cred = $bea; File = 'bea' }, @{ Name = 'this account (elevated)'; Cred = $null; File = 'admin' })) {
            $r = Run $who.Cred "`"$apps`" work $shared\$($who.File).txt 2000"
            $wrote = Size "$shared\$($who.File).txt"
            Check "$($who.Name) starts it, no password: stopped" ($wrote -lt 20 -and $r.Exit -ne 0) "exit $($r.Exit), wrote $wrote of some 130 bytes if it ran"
        }
        Copy-Item $apps "$shared\stolen-$($title.Length).exe" -ErrorAction SilentlyContinue
        if (Test-Path "$shared\stolen-$($title.Length).exe") {
            $r = Run $null "`"$shared\stolen-$($title.Length).exe`" version"
            Say "  (this account copied the open program away: the copy says `"$($r.Said)`", exit $($r.Exit))"
        }
        $first.Process.WaitForExit()
        Wait { (State $apps) -eq 'Locked' } 8000
        Check 'ana closes it: locked' ((State $apps) -eq 'Locked')
        Log | Where-Object { $_ -match 'stopped|allowed|guard|asked' } | ForEach-Object { Say "      $_" }
    }
    WhileOpen 'While ana has it open, the guard running as ana (as in the prototype)'

    $task = 'DungeonGuard'
    schtasks /create /tn $task /ru SYSTEM /sc once /st 23:59 /f /tr "cmd /c set DUNGEON_HOME=$home_&& $tool guard $apps 120000" | Out-Null
    schtasks /run /tn $task | Out-Null
    Wait { (Log) -match 'guard as' } 10000
    Check 'a guard as SYSTEM is running' ((Log) -match 'guard as NT AUTHORITY\\SYSTEM') ((Log) -match 'guard as' -join '')
    WhileOpen 'The same, with a guard as SYSTEM too (as the module''s service will be)'
    schtasks /end /tn $task | Out-Null
}
catch { Say "STOPPED: $_ $($_.ScriptStackTrace)" }
finally {
    Say "`n$script:passed passed, $script:failed failed"
    Copy-Item "$home_\log.txt" "$results\log.txt" -ErrorAction SilentlyContinue
    Copy-Item "$shared\*.out" $results -ErrorAction SilentlyContinue
    Set-Content "$results\done.txt" 'done'
    if (-not (Test-Path C:\Kit\keep-open)) { shutdown /s /t 5 }
}
