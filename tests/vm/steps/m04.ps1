# The folder that m03 left: in another place on another drive, with a newer version put over it, and moved after a disk was disconnected.
$app = "$base\newer\$one"
if (!(Test-Path $app)) { 'WRONG  m03 left no folder'; return }
'== in another place, on another drive'
$null = New-Item -ItemType Directory "$second\My tools"; Copy-Item $app "$second\My tools\$one" -Recurse; Remove-Item -LiteralPath "$base\newer" -Recurse -Force; $app = "$second\My tools\$one"
$since = Get-Date; Open $app; Tell (Wait-Words "\b$disk\b" 60) "it lists $disk"; Close; Written $since $app

'== a newer version over it: App and the program are exchanged, Data stays'
$sums = (Get-ChildItem "$app\Data" -Recurse -File | Where-Object { $_.Name -notlike 'log*' } | Get-FileHash).Hash -join ' '
$fresh = Unpack $zip "$base\again"; if (Test-Path "$app\App") { Remove-Item "$app\App" -Recurse -Force }; Remove-Item "$app\$name"; Get-ChildItem $fresh -Force | Where-Object { $_.Name -ne 'Data' } | Copy-Item -Destination $app -Recurse -Force
Tell ($sums -eq ((Get-ChildItem "$app\Data" -Recurse -File | Where-Object { $_.Name -notlike 'log*' } | Get-FileHash).Hash -join ' ')) 'Data is unchanged'
Open $app; Tell (Wait-Words "\b$disk\b" 60) "it lists $disk"

'== after a disk is disconnected the folder and its drive are free'
Press '^Disconnect'; Tell (Wait-Words 'Not connected' 90) "$disk is disconnected"; Close
try { Rename-Item "$second\My tools" 'Our tools' -ErrorAction Stop; Rename-Item "$second\Our tools" 'My tools' -ErrorAction Stop; 'ok     the folder can be moved' } catch { "WRONG  the folder cannot be moved: $($_.Exception.Message)" }
"what stays outside: $((Get-ChildItem "$env:LOCALAPPDATA\WslDataDisks" -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name), $($_.Length) bytes" }) -join '; ')"
Open $app; Press '^Connect'; Tell (Wait-Words "Connected . /$disk\b" 90) "$disk is connected again"; Close
