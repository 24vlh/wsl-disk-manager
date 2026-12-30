Known; $windows = '/mnt'
"== 10 empty folders without any trace, as an early version left them, and folders that belong to someone else"
L "$py clean"
L 'mkdir -p /old_data /srv/old /media/old /mine /data /unit && echo one > /data/file && chown 1000 /mine && printf "[Mount]\nWhat=/dev/none\nWhere=/unit\n" > /etc/systemd/system/unit.mount; ls -A / | sha256sum'
L "$py run names; ls -A / | sha256sum"
"added by hand, with the reasons:"
L 'mkdir -p /deep/er/still'
L "$py run names /deep/er/still /data /srv /etc /mine /unit /none $windows/c"
L "$py run free /deep/er/still; ls -d /deep/er; rmdir /deep/er /deep"
foreach ($f in '/old_data','/srv/old','/media/old','/mine','/data','/unit') { L "$py run free $f" }
L "$py run names; ls -d /old_data /srv/old /media/old /mine /data /unit 2>&1; cat /data/file; rm /etc/systemd/system/unit.mount"
"== 11 a disk that someone mounted by hand, without any record"
foreach ($way in 'take over','only disconnect') {
    L "$py clean"; Try-Wsl --mount $a --vhd --bare
    L (('mkdir -p /byhand && d=$(blkid -U @@) && mount -o nodev,nosuid $d /byhand && echo mine > /byhand/keep && findmnt -rno SOURCE,TARGET /byhand').Replace("@@", $uuid))
    L "$py run names"
    if ($way -eq 'take over') { L "$py run connect $id $size /byhand $uuid keep '$a'"; L "$py run names; grep byhand /etc/fstab; cat /byhand/keep" }
    L "$py run disconnect $id $size"
    L "ls -d /byhand 2>&1; $py run names"
}
