# Runs as the test user: one question to one of HDE's search pipes, the answer written to $Out.
param([string]$Pipe, [string]$JsonFile, [string]$Out)
try {
    $Json = (Get-Content $JsonFile -Raw).Trim()
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $c = New-Object IO.Pipes.NamedPipeClientStream('.', "$Pipe.$sid", [IO.Pipes.PipeDirection]::InOut,
        [IO.Pipes.PipeOptions]::None, [Security.Principal.TokenImpersonationLevel]::Identification)
    $c.Connect(3000)
    $bytes = [Text.Encoding]::UTF8.GetBytes($Json + "`n"); $c.Write($bytes, 0, $bytes.Length); $c.Flush()
    $ms = New-Object IO.MemoryStream; $one = New-Object byte[] 65536
    while (($n = $c.Read($one, 0, $one.Length)) -gt 0) { $ms.Write($one, 0, $n); if ($one[$n - 1] -eq 10) { break } }
    Set-Content $Out ([Text.Encoding]::UTF8.GetString($ms.ToArray())) -Encoding utf8
}
catch { Set-Content $Out "FAILED: $($_.Exception.GetType().Name): $($_.Exception.Message)" -Encoding utf8 }
