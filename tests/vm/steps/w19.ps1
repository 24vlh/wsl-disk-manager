$turn = 19
"== files of another account, and a disk on the drive that will go away"
# An ordinary account, as every Linux has that a person set up. Without it nothing is closed to anybody.
& wsl.exe -d $distro -u root --exec /usr/sbin/useradd -m -u 1000 -s /bin/sh person
& wsl.exe --manage $distro --set-default-user person
"the account of this Linux: $(& wsl.exe -d $distro --exec id -u)"
# Linux would fall asleep while the app is read.
$null = Start-Process wsl.exe "-d $distro -u root --cd / --exec sleep 3333" -WindowStyle Hidden -PassThru
Start-Sleep 5
Part 17
& wsl.exe -d $distro -u root --exec sh -c 'cp /lost/word /root/word; pgrep -f "sleep 333[3]"'
