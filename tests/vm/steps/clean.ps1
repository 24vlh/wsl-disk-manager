# What an earlier turn left in this VM goes: its Linux, its disks and the files of the app. The second drive and the unpacked programs stay.
Get-Process Tests, Lab, 'WSL Disk Manager' -ErrorAction SilentlyContinue | Stop-Process -Force
Try-Wsl --shutdown
# The turn before may have used another Linux.
foreach ($one in Run-Limited 'wsl.exe' '--list --quiet' 60) { if ($one.Trim() -match '^[\w.-]+$') { Try-Wsl --unregister $one.Trim() } }
# The case about rights takes the right to delete away from its own files. The owner of a file can always take it back.
Get-ChildItem $base -Directory -Filter '*-disks' | ForEach-Object { & icacls.exe $_.FullName /reset /T /C /Q | Out-Null }
Get-ChildItem $base | Where-Object { $_.Name -notmatch '^(drive\.vhdx|part\.txt|admin-.*|app-.*|lab-.*)$' } | Remove-Item -Recurse -Force
"$env:USERPROFILE\WSL Disks", "$env:USERPROFILE\WSL Backups", "$env:USERPROFILE\Older disks" | Where-Object { Test-Path $_ } | Remove-Item -Recurse -Force
Get-ChildItem "$second\" | Remove-Item -Recurse -Force
Get-ChildItem $base -Directory -Filter '*-disks' | ForEach-Object { "WRONG  $($_.Name) is still there" }
"left: $((Get-ChildItem $base).Name -join ', '); on the second drive: $((Get-ChildItem "$second\").Name -join ', ')"
