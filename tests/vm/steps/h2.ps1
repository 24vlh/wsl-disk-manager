Known
"== 1 connect without Auto-mount, idle until WSL stops by itself, then the first command reads the file"
L "$py clean"; Try-Wsl --mount $a --vhd --bare
L "$py run connect $id $size /projects $uuid off '$a'"
L 'echo kept > /projects/file; grep projects /etc/fstab; cat /etc/wsl-disk-names.json'
Wait-Idle 200
$clock = [Diagnostics.Stopwatch]::StartNew(); $out = (L 'cat /projects/file') -join ' '; "first command: $out  after $([math]::Round($clock.Elapsed.TotalSeconds,1)) s"
"== 2 disconnect, proof, and the name used by hand"
L "$py run disconnect $id $size"
L 'ls -d /projects /etc/wsl-disk* /usr/local/lib/wsl-disk.py 2>&1; mkdir /projects && rmdir /projects && echo "name can be used"'
Try-Wsl --unmount $a; Can-Open $a
"== 3 WSL shut down while connected, without Auto-mount: gone, and the name is free"
Try-Wsl --mount $a --vhd --bare; L "$py run connect $id $size /projects $uuid off '$a'"; Try-Wsl --shutdown
L "ls -d /projects 2>&1; grep -c projects /etc/fstab; $py run names"
