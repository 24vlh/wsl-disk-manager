"== 9 power cut during disconnect, Auto-mount on"
L "$py clean"; Try-Wsl --mount $a --vhd --bare
L "cat > /root/helper/pause.sh <<'X'`nexec $py --pause crash disconnect 0 on '$a' 'write /etc/fstab'`nX`ncat /root/helper/pause.sh"
$text = "$PSScriptRoot\h8-live.txt"
Start-Process wsl.exe -ArgumentList "-d $distro -u root --cd / --exec sh /root/helper/pause.sh" -WindowStyle Hidden -RedirectStandardOutput $text
for ($i = 0; $i -lt 60 -and !(Select-String -Quiet -Pattern '"at"' $text -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 500 }
Get-Content $text
