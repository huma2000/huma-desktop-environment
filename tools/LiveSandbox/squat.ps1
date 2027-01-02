# Runs as another user (the Sandbox's administrator): makes HDE's search pipes for the test user first,
# open to everyone, and keeps them for 90 s, as someone squatting the names would.
param([string]$Sid)
$sec = New-Object IO.Pipes.PipeSecurity
$everyone = New-Object Security.Principal.SecurityIdentifier('S-1-1-0')
$sec.AddAccessRule((New-Object IO.Pipes.PipeAccessRule($everyone, [IO.Pipes.PipeAccessRights]::FullControl, 'Allow')))
$pipes = foreach ($name in "Huma.Search.$Sid", "Gardens.Search.$Sid") {
    New-Object IO.Pipes.NamedPipeServerStream($name, [IO.Pipes.PipeDirection]::InOut, 4, [IO.Pipes.PipeTransmissionMode]::Byte,
        [IO.Pipes.PipeOptions]::Asynchronous, 0, 0, $sec)
}
Set-Content 'C:\Users\Public\hdecheck\squatting' 'yes'
Start-Sleep 90
$pipes | ForEach-Object { $_.Dispose() }
