$turn = 'm11'
"== two of them when the app opens, one from a shortcut, one from a script"
Start-App; Tell (Wait-Words 'Connected . /blue\b' 60) 'the app connects at its opening'; Start-Sleep 5; Tell ((There) -eq 'red blue') "only the two chosen ones: $(There)"
Pick $disk '^Make a shortcut'; $null = Wait-Words 'Name of the shortcut' 20; Press '^Create the shortcut$'; Tell (Wait-Words 'is on your desktop' 20) 'the shortcut is made'; Close
$link = Join-Path ([Environment]::GetFolderPath('Desktop')) "Connect $disk.lnk"; Tell (Test-Path $link) "it lies on the desktop: $link"
Start-Process $link; Start-Sleep 3; $run = Get-Process | Where-Object { $_.Path -eq "$app\$name" } | Select-Object -First 1; $null = $run.Handle
Tell (Wait-Words "Connected . /$disk\b" 90) 'the shortcut connects its disk'; Tell ((There) -eq "$disk red blue") "Linux has it: $(There)"; Picture 'after the shortcut'
All-Off; Close
$order = Start-Process "$app\$name" -ArgumentList '--connect', 'red', '--no-window' -PassThru; $null = $order.Handle
Tell ($order.WaitForExit(90000) -and $order.ExitCode -eq 0) "the order for a script ends with $($order.ExitCode)"; Tell ((There) -eq 'red') "it connected only this one: $(There)"
