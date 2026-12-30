L 'cat /etc/os-release | head -3; cat /etc/wsl.conf 2>&1; ps -p 1 -o comm=; python3 --version; command -v mkfs.ext4 lsattr nsenter'
"== a disk of 1 GB, made by the engine and taken away again"
& $lab --data "$base\helper" create $a 1 $distro /helper 2>$null
& $lab --data "$base\helper" disconnect $a 2>$null; "free: $LASTEXITCODE"
Try-Wsl --mount $a --vhd --bare
$here = (L "wslpath '$(Split-Path $lab)'") | Select-Object -Last 1
L "mkdir -p /root/helper && touch /root/helper/test-machine && cp '$here/helper/helper.py' '$here/script/wsl-disk.py' /root/helper/ && cd /root/helper && sha256sum *.py && $py disk; for f in wsl.conf fstab; do cp /etc/`$f /root/helper/keep-`$f 2>/dev/null; done; cat /etc/fstab"
"== a fresh Linux has nothing to clean up"
L "$py run names; $py run finish; ls -A /; ls -A /srv /media /opt"
