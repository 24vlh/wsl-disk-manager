$turn = 18
"== a terminal connects a disk while the app is open"
$env:WSL_DISK_SCRIPT = "$(Split-Path $lab)\script\wsl-disk.ps1"; "the script is there: $(Test-Path $env:WSL_DISK_SCRIPT)"
Part 16
App-Log
