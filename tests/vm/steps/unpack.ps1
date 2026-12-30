# The programs of this turn, once, so no part loses its time with it.
$app = "$base\app-$((Get-FileHash (Join-Path $PSScriptRoot 'app.zip')).Hash.Substring(0, 8))"
if (!(Test-Path "$app\Tests.exe")) { Expand-Archive -LiteralPath (Join-Path $PSScriptRoot 'app.zip') -DestinationPath $app -Force }
"the window is there: $(Test-Path "$app\Tests.exe"), after $([int]([DateTime]::Now - $until.AddSeconds(-280)).TotalSeconds) s"
