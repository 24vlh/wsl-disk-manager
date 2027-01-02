# exec: only an administrator takes a drive away
"== the second drive goes away while Linux uses a disk on it, and comes back"
function Drive([string]$To) { "select vdisk file=$base\drive.vhdx", "$To vdisk" | Set-Content -Encoding ascii "$base\part.txt"; & diskpart.exe /s "$base\part.txt" | Select-Object -Last 2; Start-Sleep 3; "second drive there $(Test-Path "$second\")" }
Drive detach
& wsl.exe -d $distro -u root --exec sh -c 'echo unsaved >> /lost/word; timeout 20 sync -f /lost; echo written $?'
Drive attach
