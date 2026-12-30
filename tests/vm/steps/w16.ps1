"== a Linux as it comes in many cases, without Python"
# On Debian it is really removed, and the app installs it. On CentOS the package manager itself needs it, so there it is only moved.
L 'if command -v apt-get >/dev/null; then export DEBIAN_FRONTEND=noninteractive; apt-get purge -y -qq python3-minimal >/dev/null 2>&1; apt-get autoremove -y -qq --purge >/dev/null 2>&1; apt-get clean; else mv /usr/bin/python3 /usr/bin/python3.away; fi; command -v python3 || echo gone'
Try-Wsl --terminate $distro
$turn = 16
Part 15
# When the part stopped before it brought Python back, the next one needs it.
L '[ ! -e /usr/bin/python3.away ] || mv /usr/bin/python3.away /usr/bin/python3; python3 --version'
App-Log
