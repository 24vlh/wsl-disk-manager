# A second drive, made of a file. It needs administrator rights and is attached again after each start of Windows.
$file = "$base\drive.vhdx"; $new = !(Test-Path $file)
$do = if ($new) { "create vdisk file=$file maximum=60000 type=expandable", "select vdisk file=$file", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=Second', 'assign letter=V' }
      else { "select vdisk file=$file", 'attach vdisk' }
$do | Set-Content -Encoding ascii "$base\part.txt"
& diskpart.exe /s "$base\part.txt" | Select-Object -Last 4
if ($new) { & icacls.exe "$second\" /grant '*S-1-5-32-545:(OI)(CI)F' | Select-Object -Last 1 }
"second drive $(Test-Path "$second\")"
# Disks that an administrator made: one that others may change, one that they may only read and one that they cannot even read.
foreach ($one in @(@('change', '*S-1-5-11:M'), @('read', '*S-1-5-11:RX'), @('secret', ''))) {
    $made = "$base\admin-$($one[0]).vhdx"; if (Test-Path $made) { continue }
    "create vdisk file=$made maximum=100 type=expandable" | Set-Content -Encoding ascii "$base\part.txt"
    & diskpart.exe /s "$base\part.txt" | Out-Null
    & icacls.exe $made /setowner '*S-1-5-32-544' | Out-Null
    $rights = @('*S-1-5-32-544:F', '*S-1-5-18:F') + @($one[1] | Where-Object { $_ })
    & icacls.exe $made /inheritance:r /grant:r @rights | Out-Null
    "$made $(Test-Path $made)"
}
