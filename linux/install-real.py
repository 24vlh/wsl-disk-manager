"""Runs install.sh against the real package managers, in containers without rights and with the package sources on the internet.

It is not part of the usual tests, because it needs Podman and the internet. Run it after a change of install.sh: python3 -B linux/install-real.py [debian|ubuntu|fedora|centos]"""
import shutil
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

SCRIPT = (Path(__file__).parent/'install.sh').read_text()
LOAD = 'set -f; IFS=; eval $(head -c $0)'  # The same words as in Wsl.cs.
IMAGES = dict(debian='docker.io/library/debian:13', ubuntu='docker.io/library/ubuntu:24.04', fedora='registry.fedoraproject.org/fedora:43', centos='quay.io/centos/centos:stream10')
QUICK = SCRIPT.replace('DPkg::Lock::Timeout=60', 'DPkg::Lock::Timeout=2')
assert QUICK != SCRIPT


class Box:
    def __init__(self, name, *options):
        self.apt = name in ('debian', 'ubuntu')
        self.id = subprocess.run(['podman', 'run', '-d', '--rm', '--memory', '2g', '--memory-swap', '2g', *options, IMAGES[name], 'sleep', '900'],
                                 text=True, stdout=subprocess.PIPE, check=True).stdout.strip()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        subprocess.run(['podman', 'kill', self.id], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def sh(self, words):
        return subprocess.run(['podman', 'exec', self.id, 'sh', '-c', words], text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=300).stdout.strip()

    def start(self, *words, script=SCRIPT):
        run = subprocess.Popen(['podman', 'exec', '-i', self.id, '/bin/sh', '-c', LOAD, str(len(script.encode())), *words], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        run.stdin.write(script.encode())
        run.stdin.flush()
        return run

    def end(self, run, limit=280):
        """The input stays open until the script has ended, as in the app."""
        text = run.stdout.read().decode(errors='replace')
        run.stdin.close()
        run.wait(limit)
        return text

    def ask(self, *words, script=SCRIPT):
        text = self.end(self.start(*words, script=script))
        self.said = text
        return text.rstrip().splitlines()[-1].removeprefix('= ')

    def packages(self):
        return set(self.sh("dpkg-query -W -f '${Package} ${Version}\\n'" if self.apt else "rpm -qa").splitlines())


def same(wanted, got, box):
    if wanted != got:
        raise AssertionError(f'{got!r} in place of {wanted!r}\n{box.said}')


def python_comes_and_nothing_else_changes(name):
    with Box(name) as box:
        if box.sh('command -v python3'):
            return 'has Python already'
        same('apt' if box.apt else 'dnf', box.ask('which'), box)
        before = box.packages()
        same('ok', box.ask('fetch', 'python'), box)
        assert box.packages() == before, 'Fetching changed something.'
        same('ok', box.ask('install', 'python'), box)
        assert before <= box.packages(), before - box.packages()
        assert box.sh('/usr/bin/python3 -I -B -c "import json, hashlib, subprocess, ctypes; print(7)"') == '7'
        same('ok', box.ask('fetch', 'python'), box)
        same('ok', box.ask('install', 'python'), box)
        return f'{len(box.packages() - before)} new'


def tools_come_and_nothing_else_changes(name):
    with Box(name) as box:
        box.sh('dpkg --purge --force-all e2fsprogs' if box.apt else 'rpm -e --nodeps e2fsprogs')
        before = box.packages()
        same('ok', box.ask('fetch', 'tools'), box)
        same('ok', box.ask('install', 'tools'), box)
        assert before <= box.packages(), before - box.packages()
        for tool in 'e2fsck mkfs.ext4 dumpe2fs resize2fs tune2fs blkid wipefs fstrim nsenter mount umount sync'.split():
            assert box.sh('command -v ' + tool), tool
        return f'{len(box.packages() - before)} new'


def without_the_internet_it_says_so(name):
    with Box(name, '--network', 'none') as box:
        same('offline', box.ask('fetch', 'tools' if name == 'centos' else 'python'), box)


def without_an_answer_it_does_not_let_the_person_wait(name):
    """In WSL a name gets no answer for a long time when the computer has no internet. Behind a proxy that is no reason to stop."""
    what = 'tools' if name == 'centos' else 'python'
    with Box(name, '--dns', '10.255.255.1') as box:
        started = time.monotonic()
        same('offline', box.ask('fetch', what), box)
        assert time.monotonic() - started < 17, time.monotonic() - started
        assert 'No answer about ' in box.said and '.org' in box.said + 'ubuntu.org', box.said
        box.sh('echo \'Acquire::http::Proxy "http://127.0.0.1:9"; Acquire::https::Proxy "http://127.0.0.1:9";\' >/etc/apt/apt.conf.d/proxy' if box.apt else 'echo proxy=http://127.0.0.1:9 >>/etc/dnf/dnf.conf')
        said = box.ask('fetch', what)
        assert said in ('source', 'other') and 'No answer' not in box.said, box.said
        return said


def what_is_here_already_needs_no_internet(name):
    with Box(name) as box:
        if not box.apt:
            return 'only for apt'
        same('ok', box.ask('fetch', 'python'), box)
        box.sh('echo nameserver 10.255.255.1 >/etc/resolv.conf')
        started = time.monotonic()
        same('ok', box.ask('fetch', 'python'), box)
        same('ok', box.ask('install', 'python'), box)
        same('offline', box.ask('fetch', 'tools') if box.sh('dpkg --purge --force-all e2fsprogs') else 'offline', box)
        return f'{time.monotonic() - started:.0f} s'


def a_source_that_is_gone_is_named(name):
    with Box(name) as box:
        what = 'tools' if name == 'centos' else 'python'
        if box.apt:
            box.sh("sed -i 's|/debian$|/nowhere|; s|/debian-security$|/nowhere|; s|/ubuntu/$|/nowhere/|' /etc/apt/sources.list.d/*")
        else:
            box.sh("sed -i 's|^metalink=.*|baseurl=https://dl.fedoraproject.org/nowhere/|' /etc/yum.repos.d/*.repo")
        same('source', box.ask('fetch', what), box)


def a_busy_package_manager_is_named(name):
    with Box(name) as box:
        box.sh('dpkg --purge --force-all e2fsprogs' if box.apt else 'rpm -e --nodeps e2fsprogs')
        if box.apt:
            box.sh("""perl -e 'use Fcntl; open(F, ">", "/var/lib/dpkg/lock-frontend"); my $all = pack("s s x4 q q i x4", F_WRLCK, 0, 0, 0, 0); fcntl(F, F_SETLK, $all) or die; sleep 300' >/dev/null 2>&1 &""")
        else:
            if name == 'fedora':
                same('ok', box.ask('fetch', 'python'), box)
                same('ok', box.ask('install', 'python'), box)
            lock = '/run/dnf/rpmtransaction.lock' if name == 'fedora' else '/usr/lib/sysimage/rpm/.rpm.lock'
            box.sh("""python3 -c 'import fcntl, os, time; os.makedirs("/run/dnf", exist_ok=True); file = open("LOCK", "a+"); fcntl.lockf(file, fcntl.LOCK_EX); time.sleep(300)' >/dev/null 2>&1 &""".replace('LOCK"', lock + '"'))
        # Some need the lock already for the download.
        if box.ask('fetch', 'tools', script=QUICK) != 'busy':
            same('busy', box.ask('install', 'tools', script=QUICK), box)


def a_full_disk_is_named(name):
    what = 'tools' if name == 'centos' else 'python'
    cache = dict(fedora='/var/cache/libdnf5', centos='/var/cache/dnf').get(name, '/var/cache/apt')
    with Box(name, '--tmpfs', cache + ':size=1m') as box:
        same('room', box.ask('fetch', what), box)
    if name != 'centos':
        with Box(name, '--tmpfs', f'/usr/lib{"" if box.apt else "64"}/{"python3.13" if name == "debian" else "python3.12" if name == "ubuntu" else "python3.14"}:size=1m') as box:
            same('ok', box.ask('fetch', what), box)
            same('room', box.ask('install', what), box)


def a_disk_that_only_reads_is_named(name):
    with Box(name, '--read-only', '--tmpfs', '/run') as box:
        same('readonly', box.ask('fetch', 'tools'), box)
        same('readonly', box.ask('install', 'tools'), box)


def the_end_of_the_input_stops_the_download(name):
    with Box(name) as box:
        run = box.start('fetch', 'tools' if name == 'centos' else 'python')
        look = ('for p in /proc/[0-9]*; do tr "\\0" " " < $p/cmdline; echo; done | grep -E "^(apt|dnf|/usr/bin/(apt|dnf)|/usr/lib/apt)"; ls /run | grep wsl-disk')
        # On a slow computer the script begins later. Nothing can be stopped before it has begun.
        began = time.monotonic()
        while not box.sh(look) and run.poll() is None and time.monotonic() - began < 30:
            time.sleep(0.2)
        run.stdin.close()
        started = time.monotonic()
        text = run.stdout.read().decode()
        run.wait(20)
        box.said = text
        same('= stopped', text.rstrip().splitlines()[-1], box)
        assert time.monotonic() - started < 10
        # A download of apt can wait for its server for a moment more. It holds nothing.
        while (left := box.sh(look)) and time.monotonic() - started < 40:
            time.sleep(1)
        assert not left, left
        same('ok', box.ask('fetch', 'tools'), box)


def an_installation_that_was_cut_off_is_finished(name):
    with Box(name) as box:
        if name == 'centos':
            return 'has Python already'
        same('ok', box.ask('fetch', 'python'), box)
        cut = 0
        for wait in (0.6, 0.9, 1.3, 1.8):
            run = box.start('install', 'python')
            time.sleep(wait)
            # One that starts while the others are ended is not in the list yet, so this goes on until none is left.
            box.sh('left=1; while [ $left = 1 ]; do left=0; for p in /proc/[0-9]*; do case $(tr "\\0" " " < $p/cmdline) in dpkg*|/usr/bin/dpkg*|*apt-get*|*dnf*|"/bin/sh -c set"*) kill -9 ${p#/proc/} 2>/dev/null && left=1 ;; esac; done; [ $left = 0 ] || sleep 0.1; done')
            run.stdin.close()
            text = run.stdout.read().decode()
            cut += '= ok' not in text
            run.wait(20)
        same('ok', box.ask('install', 'python'), box)
        if box.apt:
            assert not box.sh('dpkg --audit'), box.sh('dpkg --audit')
        assert box.sh('/usr/bin/python3 -I -B -c "import json, ctypes; print(7)"') == '7'
        assert cut, 'Nothing was cut off.'
        return f'cut off {cut} times'



def the_checks_of_the_programs_pass(name):
    """With the Python and the tools that this system has, not with those of the computer that builds the app."""
    with Box(name, '-v', f'{Path(__file__).resolve().parent}:/linux:ro') as box:
        for what in 'python', 'tools':
            same('ok', box.ask('fetch', what), box)
            same('ok', box.ask('install', what), box)
        for check in 'wsl-disk-checks.py', 'wsl-disk-crash.py', 'disk-tasks-checks.py':
            box.said = box.sh(f'python3 -B /linux/{check} 2>&1; echo "ended with $?"')
            assert box.said.endswith('ended with 0'), f'{check}: {box.said[-1500:]}'
        return box.sh('python3 --version')


TESTS = [python_comes_and_nothing_else_changes, tools_come_and_nothing_else_changes, without_the_internet_it_says_so, without_an_answer_it_does_not_let_the_person_wait, what_is_here_already_needs_no_internet, a_source_that_is_gone_is_named, a_busy_package_manager_is_named, a_full_disk_is_named,
         a_disk_that_only_reads_is_named, the_end_of_the_input_stops_the_download, an_installation_that_was_cut_off_is_finished, the_checks_of_the_programs_pass]


def main():
    assert shutil.which('podman'), 'Podman is missing.'
    names = [name for name in sys.argv[1:] if name in IMAGES] or list(IMAGES)
    some = [word for word in sys.argv[1:] if word not in IMAGES]
    bad = 0

    def one(pair):
        test, name = pair
        try:
            return pair, True, test(name) or ''
        except Exception as error:
            return pair, False, f'{type(error).__name__}: {error}'
    with ThreadPoolExecutor(4) as side:
        for (test, name), good, words in side.map(one, [(test, name) for test in TESTS for name in names if not some or any(word in test.__name__ for word in some)]):
            print('OK    ' if good else 'FAILED', name, test.__name__.replace('_', ' '), words, flush=True)
            bad += not good
    raise SystemExit(bad > 0)


if __name__ == '__main__':
    main()
