#!/bin/bash
# One turn in a Hyper-V test machine: turn.sh KIND "what it tests, in plain words"
#   window    every picture, every check, every width and the way with Tab, with the invented PC
#   real      the window with real disks and a real Linux, with restarts of Windows. The program as it ships comes first, when program.zip is there, and with before.zip it takes over the data of an earlier version
#   engine    every job of the engine on real disks, the ends in the middle of the short ones, and a power cut
#   crashes   the ends in the middle of the long jobs
#   helper    wsl-disk.py alone: killed after each single change, two power cuts, and folders that others left. Then judge.py reads what it said
# All together are the complete test. "helper" is needed only when wsl-disk.py has changed. They can run at the same time in several machines.
#
# It needs three things from outside:
#   WORK      a folder outside the project with app.zip and lab.zip from "work.py pack". The results go into WORK/turns
#   CVM       a program of yours that controls the machine. TESTING.md lists what it has to do
#   CVM_VM    the name of the machine. When somebody else has it, the turn waits in line for it, or uses the one that is ours already and off
# LINUX names the distribution that the turn installs, Debian without it. CentOS-Stream-10 is the other one that is tested. FedoraLinux-45 with STEPS=w17 shows only that the app installs Python there.
#
# ON=b goes on in the machine that is ours and runs, with its Linux, and saves the six minutes of a new start. Take another letter each time. The step "clean" takes away what an earlier turn left.
# KEEP=1 leaves the machine on and ours at the end, for the next turn with ON.
#
# A step that fails does not keep the others from running. DRY=1 only writes and checks the scripts. STEPS="w1 R w2" runs only these.
# Everything is in a function, so bash has read all of it before it begins.
say() { echo "$(date +%H:%M:%S) $*"; }
# One order to the program that controls the machine. It is repeated only when that program says that it is busy, never when the answer is not clear.
order() {
  local answer code try
  say "> $*"
  for try in 1 2 3 4 5; do answer=$("$CVM" "$@"); code=$?; [[ "$answer" == *service_busy* ]] || break; sleep 2; done
  echo "$answer" | tail -c 500; [ $code = 0 ] && [[ "$answer" == *'"ok":true'* ]]
}
# What the machine is now, without the line of those who wait for it. Our own place there says "mine" too.
state() { local said; said=$("$CVM" status); echo "${said%%\"waiting\":*}"; }
stop() { say "STOPPED: $*. The VM is still reserved. VM: $CVM_VM. Look at its status first."; exit 1; }
# Every script writes its text first. When there is none after an unclear answer, Windows was too busy to begin, as after a new start, and a second try repeats nothing.
step() {
  local file=${MARK:-}$2 try
  for try in 1 2; do
    rm -f "$file.txt"; order "$1" -FileName "$file.ps1" -Sha256 "$(sha256sum "$file.ps1" | cut -d' ' -f1)" && { order pull -FileName "$file.txt" || say "NO TEXT $2"; return; }
    say "UNCLEAR $2"; order cancel; order pull -FileName "$file.txt" && return
    say "NO TEXT $2"; desktop
  done
}
# Windows sometimes installs an update while it restarts, and that takes longer than an order waits. "reconcile" closes the order as soon as Windows is there.
restart() { local try; order restart && return; for try in $(seq 20); do sleep 15; order reconcile && return; done; stop restart; }
# When Windows takes longer to turn itself off than an order waits, nobody starts it again. That happens here.
desktop() {
  local try
  for try in $(seq 60); do
    order desktop-check && return
    [[ "$(state)" != *'"state":"Off"'*'"mine":true'* ]] || order start
    sleep 5
  done
  stop 'the desktop is not ready'
}
# The same happens while Windows turns itself off. The order is given once. After that only its end is awaited, for at most 20 minutes.
off() {
  local try said
  order shutdown && return
  for try in $(seq 80); do
    said=$(state)
    [[ "$said" != *'"state":"Off"'* ]] || { [[ "$said" != *'"pending":"shutdown"'* ]] || order reconcile; return; }
    [[ "$said" != *'"ok":true'* || "$said" == *'"pending":"shutdown"'* ]] || break
    sleep 15
  done
  stop shutdown
}
give() { [ -z "${KEEP:-}" ] || { say 'done, and the VM stays ours'; exit; }; off; [[ "$(state)" == *'"state":"Off"'* ]] || stop 'the VM is not off'; order release || stop release; order status; say done; exit; }

# Only asking again keeps the place in the line, at least every five minutes. A VM that is ours already is used as it is, but only when it is off.
reserve() {
  local try status
  for try in $(seq 150); do
    status=$(state)
    if [[ "$status" == *'"mine":true'* ]]; then [[ "$status" == *'"state":"Off"'* ]] && return; stop 'it is ours, but it is not off'; fi
    order acquire && return
    sleep 280
  done
  say 'The VM did not get free.'; exit 1
}

main() {
  set -uo pipefail
  local here; here=$(cd "$(dirname "$0")" && pwd)
  local kind=${1:?window, real, engine, crashes or helper} what=${2:?what it tests, in plain words} distro=${LINUX:-Debian} steps
  WORK=$(cd "${WORK:?a folder with app.zip and lab.zip}" && pwd) || exit 1
  # R restarts Windows. X cuts the power. N removes Linux and installs it anew. A step with + runs again until it says ALL DONE.
  case $kind in
    window) local thirds; thirds=$(seq "$(sed -n 's/^\$thirds = //p' "$here/window.ps1")")
      steps="$(seq -s ' ' "$(sed -n 's/^\$parts = //p' "$here/window.ps1")")$(printf ' checks%s' $thirds)$(printf ' widths%s' $thirds)$(printf ' tour%s' $thirds)$(printf ' again%s' $thirds)";;
    real) steps='w1 R w2 w3 w4 w5 w5b w6 R w8 w7 w9 w10 w11 w12 w13 N w14 w15 w16 w18 w19 w20 w21 w22 w23'; [ ! -f "$WORK/program.zip" ] || steps="m01 m02 $steps N m03 m04 m05 m06 m07 m08 m09 m10 m11";;
    engine) steps='e23 e24 e01 e02 e03 e04 e05 e18 e19 e20 e21 e22 e06 e07 e08 e09 e10 e11+ e12+ e13+ e14+ e15+ e16 X e17';;
    crashes) steps='f01+ f02+ f03+ f04+ f05+ f06+ f07+ f08+ f09+ f10+';;
    helper) steps='h1 h2 h3 h4 h5+ h6 X h7 h8 X h9';;
    *) echo 'window, real, engine, crashes or helper'; exit 1;;
  esac
  steps=${STEPS:-$steps}
  local run; run=$WORK/turns/$kind-$(date +%m%d-%H%M); mkdir -p "$run" && cd "$run" || exit 1
  export MARK=${ON:+$ON-}
  python3 -I -B "$here/write.py" "$here" "$kind" "$distro" $steps || exit 1
  local scripts=("$PWD"/*.ps1); timeout 90 pwsh -NoProfile -File "$here/syntax.ps1" "${scripts[@]}" || { say 'A script has a fault, nothing was started.'; exit 1; }
  [ -z "${DRY:-}" ] || { say "$kind: $steps"; exit 0; }
  : "${CVM:?a program that controls the machine}"
  export CVM_VM=${CVM_VM:?the name of the machine}
  say "$what"; [ -n "$MARK" ] || reserve; echo "$CVM_VM" > vm.txt
  # The newest files at the moment when the VM is ours. From here on a new build changes nothing.
  local file files=(app.zip); [ $kind = window ] || files+=(lab.zip); [[ " $steps " != *' m0'* ]] || files+=(program.zip)
  # An earlier version, whose data the new one has to take over.
  [[ " $steps " != *' m03 '* ]] || [ ! -f "$WORK/before.zip" ] || files+=(before.zip)
  for file in "${files[@]}"; do cp "$WORK/$file" "$MARK$file" || stop "copy $file"; done; sha256sum *.zip | tee digests.txt
  if [ -n "$MARK" ]; then [[ "$(state)" == *'"state":"Running"'*'"mine":true'* ]] || stop 'ON needs a VM that is ours and runs'
  else order restore -Discard || stop restore; order start || stop start; fi
  for file in *.ps1 *.zip; do order push -FileName "$file" || stop "push $file"; done
  desktop
  local name way
  if [ $kind = window ]; then
    step exec letters; ! grep -q 'NOT READY' "${MARK}letters.txt" || { say 'The drives of the invented PC are not there, nothing was tested.'; give; }
    for name in $steps; do
      step desktop "p$name"
      case $name in [0-9]*) order pull -FileName "${MARK}pics$name.zip" || say "NO PICTURES $name";; tour*) order pull -FileName "$MARK$name.txt" || say "NO TEXT $name";; esac
    done
    give
  fi
  if [ -z "$MARK" ]; then
    step exec install-wsl; grep -q 'wsl there: True' "${MARK}install-wsl.txt" || { say 'WSL is not installed, nothing was tested.'; give; }
    restart; desktop
  fi
  # The second drive is away since the last start of Windows, and what an earlier turn left there has to go too.
  [[ " $steps " != *' clean '* ]] || { step exec prepare; step desktop clean; steps=${steps/clean/}; }
  for name in 1 2 3 4; do step desktop install-linux; ! grep -q 'linux is there' "${MARK}install-linux.txt" || break; done
  grep -q 'linux is there' "${MARK}install-linux.txt" || { say 'Linux did not come into the VM, nothing was tested.'; give; }
  step exec prepare; grep -q 'second drive True' "${MARK}prepare.txt" || { say 'There is no second drive, nothing was tested.'; give; }
  # The first look of Windows at so many new files takes longer than a part has.
  step desktop unpack
  for name in $steps; do
    case $name in
      R) restart; desktop; step exec prepare; continue;;
      N) step desktop remove-linux; for way in 1 2 3 4; do step desktop install-linux; ! grep -q 'linux is there' "${MARK}install-linux.txt" || break; done; continue;;
      X) order stop -Discard || stop 'power cut'; order reconcile; order start || stop start; desktop; step exec prepare; continue;;
    esac
    if [[ $name == *+ ]]; then
      name=${name%+}
      for way in $(seq 15); do step desktop "$name"; ! tail -1 "$MARK$name.txt" | grep -q 'ALL DONE' || break; done
      tail -1 "$MARK$name.txt" | grep -q 'ALL DONE' || say "NOT DONE $name after $way runs"; continue
    fi
    way=desktop; ! grep -q '^# exec' "$MARK$name.ps1" || way=exec
    step $way "$name"; [[ $name != w* && $name != m0[579] && $name != m1? ]] || order pull -FileName "${MARK}real${name#w}.zip" || say "NO PICTURES $name"
  done
  give
}
main "$@"; exit
