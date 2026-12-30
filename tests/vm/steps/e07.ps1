Cases 'damaged'
$data = "$base\by-administrator"; $adm = "$base\by-administrator-disks\case.vhdx"; New-Item -ItemType Directory -Force "$base\by-administrator-disks" | Out-Null
"== a disk of an ordinary user"; & $lab --data $data create $adm 2 $distro /by-administrator 2>$null
L 'head -c 20000000 /dev/urandom > /by-administrator/file; sha256sum /by-administrator/file > /root/by-administrator.sum; sync'
$null = & $lab --data $data disconnect $adm 2>$null; "free for the administrator: $LASTEXITCODE"
