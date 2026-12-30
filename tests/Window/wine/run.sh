#!/bin/bash
# In the container: a screen in memory, then the program with its words.
# The screen says when it is ready. A window that comes earlier fails, and on a busy PC that happened once in sixteen runs.
exec 3< <(exec Xvfb :9 -screen 0 1600x1000x24 -nolisten tcp -displayfd 4 4>&1 >/dev/null 2>&1)
read -r -t 60 -u 3 _ || { echo 'The screen in memory did not start.'; exit 3; }
# The invented PC has these two drives. The fields for a folder ask the real Windows whether a drive is there.
for drive in d e; do mkdir -p "/work/$drive"; ln -sfn "/work/$drive" "/work/.wine/dosdevices/$drive:"; done
# Its disks and backups lie in these folders.
mkdir -p /work/d/Disks /work/d/Backups /work/e/Disks /work/e/Backups
timeout "${LIMIT:-280}" wine /app/Tests.exe "$@" 2> >(grep -v 'libEGL\|shader cache' >&2)
code=$?
wineserver -k
exit $code
