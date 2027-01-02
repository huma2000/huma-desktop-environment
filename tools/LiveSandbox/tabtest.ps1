# Runs as the test user: an ordinary window titled "TabTest" (Windows draws its title bar), which hangs
# for 15 s when C:\Users\Public\hdecheck\hang appears, and closes when ...\quit does (or after 5 minutes).
Add-Type -AssemblyName System.Windows.Forms
$f = New-Object Windows.Forms.Form
$f.Text = 'TabTest'; $f.StartPosition = 'Manual'; $f.Left = 300; $f.Top = 250; $f.Width = 640; $f.Height = 420
$dir = 'C:\Users\Public\hdecheck'; $hung = $false; $start = Get-Date
$t = New-Object Windows.Forms.Timer; $t.Interval = 200
$t.Add_Tick({
    if (-not $script:hung -and (Test-Path "$dir\hang")) { $script:hung = $true; Set-Content "$dir\hanging" 'yes'; [Threading.Thread]::Sleep(15000); Set-Content "$dir\hung-done" 'yes' }
    if ((Test-Path "$dir\quit") -or ((Get-Date) - $script:start).TotalMinutes -gt 5) { $f.Close() }
})
$t.Start()
[Windows.Forms.Application]::Run($f)
