# Gets and installs what the app needs in this Linux, from the package source that this Linux has already. It is written for the plain shell, because Python may be what is missing.
#
#   which              says how this Linux installs programs: apt, dnf or nothing
#   fetch WHAT         downloads it. The end of the input stops this at any moment, and nothing has changed then
#   install WHAT       installs it. This always goes to its end, because half an installation is worse than none
#
# WHAT is python or tools. The last line of the answer is a word after "= ": ok, stopped, or why it did not work. The words of the package manager stand above it.
set +f
unset IFS
# Settings for a proxy stay as WSL gave them. Without them this Linux may not reach the internet.
PATH=/usr/sbin:/usr/bin:/sbin:/bin
LC_ALL=C DEBIAN_FRONTEND=noninteractive APT_LISTCHANGES_FRONTEND=none NEEDRESTART_SUSPEND=1 UCF_FORCE_CONFFOLD=1
export PATH LC_ALL DEBIAN_FRONTEND APT_LISTCHANGES_FRONTEND NEEDRESTART_SUSPEND UCF_FORCE_CONFFOLD
umask 022
cd /

has() { command -v "$1" >/dev/null 2>&1; }

# A Fedora can have apt-get as well. Then only its own list of packages tells the truth.
manager=
if has apt-get && [ -s /var/lib/dpkg/status ]; then manager=apt
elif has dnf; then manager=dnf
fi

end() {
    [ -z "$log" ] || { grep -v '^ *$' "$log" | tail -n 40; rm -f "$log"; }
    echo "= $1"
    exit 0
}

if [ "$1" = which ]; then
    echo "= $manager"
    exit 0
fi

[ -n "$manager" ] || end unknown
# After an error on its disk Linux only reads. Nothing can be installed then, and the words of a package manager would lead somewhere else.
[ -w /usr ] && [ -w /var/lib ] || end readonly
# In memory, so it can still say that the disk is full.
log=$(mktemp /run/wsl-disk-manager.XXXXXX 2>/dev/null || mktemp) || end room

lacks() { has "$1" || case " $wanted " in *" $2 "*) ;; *) wanted="$wanted $2" ;; esac; }
wanted=
if [ "$2" = python ]; then wanted=python3
else
    mount=util-linux
    [ $manager = dnf ] || mount=mount
    for tool in e2fsck mkfs.ext4 dumpe2fs resize2fs tune2fs; do lacks $tool e2fsprogs; done
    for tool in blkid wipefs fstrim nsenter; do lacks $tool util-linux; done
    for tool in mount umount; do lacks $tool $mount; done
    lacks sync coreutils
fi
[ -n "$wanted" ] || end ok

says() { grep -Eiq "$1" "$log"; }

# The words of apt, dpkg and dnf, in English because of LC_ALL. What is worse for the person comes first.
why() {
    if says 'no space left on device|enough free space|more space|disk quota exceeded|fail(ed|ure) writing'; then end room
    elif says 'read-only file ?system'; then end readonly
    elif says 'could not get lock|unable to (acquire|lock)|frontend lock was locked|locked by another|another process|holds the lock|transaction lock|another transaction|is running in the background'; then end busy
    # A line with Hit or Get means that a server did answer.
    elif says 'temporary failure|could ?n.t resolve|could not resolve|network is unreachable|no route to host|name or service not known' && ! says '^(hit|get):'; then end offline
    elif says 'dpkg was interrupted|unmet dependencies|broken packages|sub-process .*dpkg returned an error|not (fully )?configured|scriptlet failed'; then end half
    elif says 'failed to fetch|failed to download|cannot download|unable to (connect|locate|fetch)|connection (timed out|refused|failed)|timeout|no installation candidate|no match for argument|release file|not signed|no_pubkey|repomd|repositor'; then end source
    fi
    end other
}

if [ "$1" = fetch ]; then
    # The app closes the input to stop this. The same happens when the app itself ends.
    exec 3<&0
    main=$$
    (
        while read -r _; do :; done
        kill -TERM $main
    ) <&3 >/dev/null 2>&1 &
    ear=$!
    job=
    trap 'kill $job 2>/dev/null; wait $job; end stopped' TERM
    run() {
        "$@" </dev/null >>"$log" 2>&1 &
        job=$!
        wait $job
    }
else
    trap '' HUP INT PIPE TERM
    run() { "$@" </dev/null >>"$log" 2>&1; }
fi

# No questions, nothing that is not needed, nothing newer in place of what is there, and nothing goes. A lock is waited for only a minute.
apt() {
    run apt-get -q -y -o DPkg::Lock::Timeout=60 -o Acquire::Retries=2 -o Acquire::http::Timeout=30 -o Acquire::https::Timeout=30 \
        -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold --no-install-recommends --no-upgrade --no-remove "$@"
}
dnf() { run command dnf -y --setopt=install_weak_deps=False --setopt=timeout=30 --setopt=retries=3 "$@"; }

# The computers of the package source. Behind a proxy only the proxy may know them, so then there are none here.
names() {
    if [ -n "$http_proxy$https_proxy$all_proxy$HTTP_PROXY$HTTPS_PROXY$ALL_PROXY" ]; then :
    elif [ $manager = apt ]; then apt-config dump | grep -Eiq '^acquire::.*proxy[^ ]* "[^"]' || apt-get -q --print-uris update 2>/dev/null
    else grep -Eiqs '^ *proxy *= *[^ ]' /etc/dnf/dnf.conf /etc/yum.repos.d/*.repo || grep -Ehis '^ *(baseurl|metalink|mirrorlist) *=' /etc/yum.repos.d/*.repo
    fi | sed -n "s|^[' =a-z]*https\{0,1\}://\([^/@]*@\)\{0,1\}\([^/:]*\).*|\2|p" | grep -v '\[' | sort -u | head -n 8
}
# A lost packet is asked again after 1, 2 and 4 seconds, so one or two of them do not look like a missing internet.
look_up() {
    export RES_OPTIONS='timeout:1 attempts:5'
    for name do timeout 12 getent ahosts "$name" >/dev/null && echo "$name is known" & done
    wait
}

if [ "$1" = fetch ]; then
    # Everything may be here already, for example after an installation that was cut off. That needs no internet.
    if [ $manager = dnf ] || ! apt --no-download --fix-broken --download-only install $wanted; then
        ! says 'could not get lock|unable to (acquire|lock)|frontend lock was locked' || why
        : >"$log"
        # Without internet a name gets its answer in WSL only after 20 seconds, and apt and dnf ask again and again. So one short question comes first.
        names=$(names)
        if [ -n "$names" ] && has getent && has timeout; then
            run look_up $names
            says ' is known$' || { echo No answer about $names >>"$log"; end offline; }
        fi
        if [ $manager = apt ]; then
            # One source of several may be gone. That matters only when the packages do not come.
            apt update
            apt --fix-broken --download-only install $wanted || why
        else
            dnf install --downloadonly $wanted || why
        fi
    fi
    trap '' TERM
    kill $ear 2>/dev/null
    end ok
fi

if [ $manager = apt ]; then
    # An installation that was cut off is finished first. Without one this does nothing.
    run dpkg --force-confdef --force-confold --configure -a
    apt --fix-broken install $wanted || why
else
    dnf install $wanted || why
fi
for package in $wanted; do
    case $package in python3) has python3 || end other ;; esac
done
end ok
