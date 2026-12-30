"user $(whoami)  free $([math]::Round((Get-PSDrive C).Free/1GB)) GB"
# The way that Windows itself offers, with the newest WSL of Microsoft and without a Linux.
$clock = [Diagnostics.Stopwatch]::StartNew()
Run-Limited 'wsl.exe' '--install --no-distribution' 280
"install $code, $([int]$clock.Elapsed.TotalSeconds) s"
"wsl there: $(Test-Path "$env:ProgramFiles\WSL\wsl.exe")"
