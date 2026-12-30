"== a disk made with the released scripts of wsl, before the app was there"
$older = "$env:USERPROFILE\Older disks\older.vhdx"; New-Item -ItemType Directory -Force (Split-Path $older) | Out-Null
$info = Joined @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$(Split-Path $lab)\script-before\wsl-disk.ps1", 'create', $older, '-Folder', '/older', '-SizeGB', '2', '-AutoMount', 'on', '-Distribution', $distro)
Run-Limited 'powershell.exe' $info 200; "exit $code"
L 'mkdir -p /older/work && head -c 20000000 /dev/urandom > /older/work/file && echo text > /older/work/notes && sync && sha256sum /usr/local/lib/wsl-disk.py'
"== WSL starts again, as after a restart of the PC"
Try-Wsl --shutdown
$turn = 15
Part 14
App-Log
