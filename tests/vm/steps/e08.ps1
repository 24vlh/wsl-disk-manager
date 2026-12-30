# exec: as an administrator
$data = "$base\by-administrator"; $adm = "$base\by-administrator-disks\case.vhdx"
"== the file belongs to the administrators, others may only change it"
& icacls.exe $adm /setowner '*S-1-5-32-544' | Out-Null
& icacls.exe $adm /inheritance:r /grant:r '*S-1-5-32-544:F' '*S-1-5-18:F' '*S-1-5-11:M' | Out-Null
"owner $((Get-Acl $adm).Owner)"; & icacls.exe $adm
"== connected by an administrator"; & $lab --data $data connect $adm $distro /by-administrator 2>$null
