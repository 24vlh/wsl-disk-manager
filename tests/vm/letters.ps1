# The invented PC has the drives D: with 400 of 1000 GB free, E: with 540 of 2000, and F:. The fields for folders ask the real Windows for the free room,
# so drives without it would show a refusal in place of the screen that a picture is for. Each one is a file that takes only what is written in it.
# In a new VM these letters can belong to DVD drives, so they are taken from them first. That needs an administrator.
$text = Join-Path $PSScriptRoot 'letters.txt'
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
foreach ($drive in Get-CimInstance Win32_LogicalDisk -Filter 'DriveType = 5') { "$($drive.DeviceID) was a DVD drive" | Out-File -Encoding utf8 -Append $text; & mountvol.exe $drive.DeviceID /D }
$base = "$env:SystemDrive\t"; [void](New-Item -ItemType Directory -Force $base)
foreach ($one in @(@('D', 1000, 400), @('E', 2000, 540), @('F', 500, 300))) {
    $letter, $size, $free = $one; $file = "$base\letter-$letter.vhdx"; if (Test-Path "${letter}:\") { continue }
    "create vdisk file=$file maximum=$($size * 1024) type=expandable", "select vdisk file=$file", 'attach vdisk', 'create partition primary', 'format fs=ntfs quick label=Test', "assign letter=$letter" | Set-Content -Encoding ascii "$base\letter.txt"
    & diskpart.exe /s "$base\letter.txt" | Select-Object -Last 3 | Out-File -Encoding utf8 -Append $text
    & icacls.exe "${letter}:\" /grant '*S-1-5-32-545:(OI)(CI)M' | Select-Object -Last 1 | Out-File -Encoding utf8 -Append $text
    # It holds the room without writing anything.
    & fsutil.exe file createnew "${letter}:\taken.bin" ((New-Object IO.DriveInfo "${letter}:").AvailableFreeSpace - $free * 1GB) | Out-File -Encoding utf8 -Append $text
    foreach ($name in 'Disks', 'Backups') { [void](New-Item -ItemType Directory -Force "${letter}:\$name") }
}
Get-CimInstance Win32_LogicalDisk | ForEach-Object { "$($_.DeviceID) type $($_.DriveType) free $([Math]::Round($_.FreeSpace / 1GB)) of $([Math]::Round($_.Size / 1GB)) GB" } | Out-File -Encoding utf8 -Append $text
# Without the room the pictures would be of something else, and nobody would see it in the result.
foreach ($one in @(@('D', 400), @('E', 540))) { if ([Math]::Abs((New-Object IO.DriveInfo "$($one[0]):").AvailableFreeSpace / 1GB - $one[1]) -gt 1) { "NOT READY: $($one[0]): has another room" | Out-File -Encoding utf8 -Append $text } }
exit 0
