$turn = 'm07'
"still there after it: $((L "cat /$disk/one; findmnt -n -o TARGET /$disk" $distro) -join ', ')"
Start-App; Tell (Wait-Words "Connected . /$disk\b" 60) 'the disk is connected again'
Expand "^More for $disk$"; Press '^Backups'; Tell (Wait-Words 'The last one: ' 30) "it names the last backup"; "it says: $said"; Picture 'the first backup'; Close
L "echo second > /$disk/two; sync"
