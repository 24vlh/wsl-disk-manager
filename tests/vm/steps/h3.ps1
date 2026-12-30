Known
"== 4 Auto-mount: WSL shut down, the disk is back before the first command"
L "$py clean"; Try-Wsl --mount $a --vhd --bare; L "$py run connect $id $size /projects $uuid on '$a'"; L 'echo kept > /projects/file'
Try-Wsl --shutdown; L 'cat /projects/file; cat /run/wsl-disk-boot.json'
"== 5 the file is missing"
Try-Wsl --shutdown; Move-Free $a "$disks\away.vhdx"; "file there: $(Test-Path $a)"
L 'ls -d /projects 2>&1; cat /run/wsl-disk-boot.json'
L "$py run names"; L "$py run free /projects"; L "$py run names"; L 'ls -d /projects /etc/wsl-disk* /usr/local/lib/wsl-disk.py 2>&1'
Try-Wsl --shutdown; Move-Free "$disks\away.vhdx" $a
"== 6 leftovers of an earlier version without any note, a line of someone else, a folder with files"
L "$py clean"
L 'mkdir -p /website /data /gone && chattr +i /website /gone && echo one > /data/report.txt && printf "LABEL=other /other ext4 defaults,nofail 0 0\nUUID=11111111-1111-4111-8111-111111111111 /gone ext4 defaults,nofail,x-wsl-disk=22222222-2222-4222-8222-222222222222 0 0\n" >> /etc/fstab'
L "$py run names /data /other"
foreach ($f in '/website','/gone','/data','/other') { L "$py run free $f" }
L "$py run names"; L 'ls -d /website /gone /data /other 2>&1; cat /data/report.txt /etc/fstab; rm -r /data'
"== 7 a file was written into the folder while no disk was there"
L "$py clean"; Try-Wsl --mount $a --vhd --bare; L "$py run connect $id $size /projects $uuid off '$a'"
L 'umount /projects; chattr -i /projects; echo found > /projects/found.txt'
L "$py run disconnect $id $size"; L 'cat /projects/found.txt'; L "$py run free /projects"
Try-Wsl --shutdown; L "cat /projects/found.txt; $py run names"
L 'mv /projects/found.txt /root/'; L "$py run free /projects"; L 'ls -d /projects 2>&1'
