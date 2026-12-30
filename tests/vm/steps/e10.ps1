# exec: as an administrator
$data = "$base\by-administrator"; $adm = "$base\by-administrator-disks\case.vhdx"
"== after a restart of WSL the file is whole"
& wsl.exe --shutdown; Start-Sleep 5
& $lab --data $data connect $adm $distro /by-administrator 2>$null
L 'sha256sum -c /root/by-administrator.sum'
& $lab --data $data disconnect $adm 2>$null; "free: $LASTEXITCODE"
