# The app as a person carries it: one folder with App, Data and the program. What it writes at its first start as an ordinary account, and whether it takes over the data of an earlier version.
# before.zip is that version. Without it the same version makes the data. m04 goes on with what this part leaves.
"works as administrator: $(([Security.Principal.WindowsPrincipal]$me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))"
foreach ($old in "$base\earlier", "$base\newer", "$base\again", "$second\My tools") { if (Test-Path $old) { Remove-Item -LiteralPath $old -Recurse -Force } }

'== an earlier version makes a disk'
$from = Unpack $(if (Test-Path $before) { $before } else { $zip }) "$base\earlier"; $since = Get-Date; Open $from
Press '^New disk'; Fill '^Name' $disk; Press '^Create and connect'
Tell (Wait-Words "$disk is ready at" 150) "the disk $disk is made"
# WSL turns a Linux off that nobody uses for a minute, and then the app rightly says so. Here it has to stay on until the new version has looked.
$awake = Start-Process wsl.exe -ArgumentList '--exec sleep 270' -WindowStyle Hidden -PassThru
Press '^Close$|^Done$'; Close
"it kept: $((Get-ChildItem "$from\Data" -Recurse -File | ForEach-Object { $_.Name }) -join ', ')"

'== the new version, as it is in the ZIP'
$app = Unpack $zip "$base\newer"
$top = (Get-ChildItem "$base\newer" -Force | ForEach-Object { $_.Name }) -join ', '; $parts = (Get-ChildItem $app -Force | Sort-Object Name | ForEach-Object { $_.Name }) -join ', '
Tell ($top -eq $one) "the ZIP holds one folder: $top"; Tell ($parts -eq "App, Data, $name") "in it: $parts"
Tell (!(Get-ChildItem "$app\Data" -Recurse -Force -ErrorAction SilentlyContinue)) 'its Data is empty'
$since = Get-Date; Open $app; Tell (Wait-Words 'No disk in the list yet' 40) 'the first start shows an empty list'; Start-Sleep 5; Close
Tell (Test-Path "$app\Data\log.txt") "its Data now: $((Get-ChildItem "$app\Data" -Recurse -File | ForEach-Object { $_.Name }) -join ', ')"
Tell (!(Get-ChildItem $app -Recurse -File | Where-Object { $_.LastWriteTime -gt $since -and $_.FullName -notlike "$app\Data\*" })) 'nothing is written beside Data'
Written $since $app

'== with the data of the earlier version'
Remove-Item "$app\Data\*" -Recurse -Force; Copy-Item "$from\Data\*" "$app\Data" -Recurse
Open $app; Tell (Wait-Words "\b$disk\b" 60) "it lists $disk"; Tell (Wait-Words "Connected . /$disk\b" 60) 'and says that it is connected'; Close
"Linux stayed on until here: $(!$awake.HasExited)"; if (!$awake.HasExited) { Stop-Process -Id $awake.Id }
