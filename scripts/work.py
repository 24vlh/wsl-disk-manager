"""Builds and tests in a copy, so the project folder holds only its source: work.py FOLDER COMMAND

FOLDER lies outside the project and is made when it is missing. It keeps the packages and what a command makes.

  test [NAME]           the tests that need no Windows. A name runs only the engine tests that contain it
  window FEED [WORDS]   the tests of the window with the invented PC, in Wine without a virtual machine. It needs Podman. Nothing appears on a desktop,
                        and nothing outside the container can be reached. WORDS run only the tests that have one of them in their name.
                        "widths" measures every screen at every width. "pictures TO [NAMES [en]]" draws the screens into the folder TO,
                        with names like first,stuck only those, and with a language only the plain picture in it
  pack FEED [SCRIPTS [BEFORE]]
                        the tests for the virtual machine, as app.zip and lab.zip in FOLDER.
                        SCRIPTS is the folder with wsl-disk.ps1 of the project wsl, and BEFORE the same folder of its last release. Two cases use them
  rules [WORD ...]      breaks the rules of the engine one at a time. A word tries only the rules that contain it, 3/8 the third of eight parts
  lock FEED             writes the package locks of the project anew
  candidate FEED        tests, builds twice, compares and puts the ZIP and its digest in FOLDER/program

FEED is the folder with the packages of JSY Desktop, see packages.py.
The .NET SDK is looked for in FOLDER/dotnet, then in .dotnet of the home folder, then among the installed ones.
"""
from base64 import b64encode
from concurrent.futures import ThreadPoolExecutor
import fcntl
from hashlib import sha256, sha512
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile

root = Path(__file__).resolve().parent.parent
made = {'bin', 'obj', 'artifacts', '__pycache__', '.git'}  # No source, so no copy gets them.
projects = 'app', 'tests/Engine', 'tests/Window', 'tests/Lab'


def files(folder):
    return {path.relative_to(folder) for path in folder.rglob('*') if path.is_file() and not made & set(path.relative_to(folder).parts)}


def mirror(to):
    """The copy gets the files of the project and loses those that are gone. What a build made stays, so the next one is quick."""
    to.mkdir(parents=True, exist_ok=True)
    wanted = files(root)
    for name in files(to) - wanted:
        (to/name).unlink()
    for name in wanted:
        if not (to/name).exists() or (to/name).read_bytes() != (root/name).read_bytes():
            (to/name).parent.mkdir(parents=True, exist_ok=True)
            shutil.copy(root/name, to/name)
    return to


class Work:
    def __init__(self, folder):
        self.folder = folder
        for name in 'tmp', 'packages':
            (folder/name).mkdir(parents=True, exist_ok=True)
        self.env = os.environ | {
            'NUGET_PACKAGES': str(folder/'packages'), 'NUGET_HTTP_CACHE_PATH': str(folder/'http'), 'DOTNET_CLI_HOME': str(folder/'cli'), 'TMPDIR': str(folder/'tmp'),
            'DOTNET_NOLOGO': '1', 'DOTNET_CLI_TELEMETRY_OPTOUT': '1', 'DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE': '1', 'DOTNET_CLI_UI_LANGUAGE': 'en'}
        version = json.loads((root/'global.json').read_text())['sdk']['version']
        for dotnet in folder/'dotnet', Path.home()/'.dotnet':
            if (dotnet/'sdk'/version).is_dir():
                self.env |= {'PATH': f'{dotnet}:{os.environ["PATH"]}', 'DOTNET_ROOT': str(dotnet)}
                break

    def run(self, *command, at, quiet=False):
        """Stops here when the program fails, with what it said."""
        done = subprocess.run([str(word) for word in command], cwd=at, env=self.env, text=True, stdout=subprocess.PIPE if quiet else None, stderr=subprocess.STDOUT if quiet else None)
        if done.returncode:
            if quiet:
                (self.folder/'failed.txt').write_text(done.stdout)
                print(*done.stdout.splitlines()[-25:], sep='\n')
            raise SystemExit(f'FAILED: {" ".join(str(word) for word in command[:4])}')
        return done.stdout

    def python(self, *command, at, quiet=False):
        return self.run(sys.executable, '-B', *command, at=at, quiet=quiet)

    def fresh(self, feed):
        """The packages of JSY Desktop keep their number while it is made. An unpacked one that is not the one of the feed goes."""
        for package in feed.glob('JSY.*.nupkg'):
            name, version = re.fullmatch(r'(.+?)\.(\d+\.\d+\.\d+.*)', package.stem.lower()).groups()
            unpacked = self.folder/'packages'/name/version
            known = unpacked/f'{name}.{version}.nupkg.sha512'
            if unpacked.exists() and (not known.exists() or known.read_text().strip() != b64encode(sha512(package.read_bytes()).digest()).decode()):
                shutil.rmtree(unpacked)

    def sources(self, feed):
        return [word for source in (feed, 'https://api.nuget.org/v3/index.json') for word in ('--source', source)]

    def publish(self, project, feed, at, name=None, *more):
        self.run('dotnet', 'restore', project, '--locked-mode', *self.sources(feed), at=at, quiet=True)
        to = at/'artifacts'/(name or project)
        self.run('dotnet', 'publish', project, '-c', 'Release', '--no-restore', '-p:UseSharedCompilation=false', *more, '-o', to, at=at, quiet=True)
        return to

    def test(self, at, name=None):
        self.python('scripts/privacy.py', at=at)
        self.python('tests/reach.py', 'break', at=at, quiet=True)
        self.python('tests/words.py', 'break', at=at, quiet=True)
        checks = [] if name else ['wsl-disk-checks.py', 'wsl-disk-crash.py', 'disk-tasks-checks.py']
        with ThreadPoolExecutor() as side:  # None of them needs another one. A failure of one is told when all have ended.
            running = [(check, side.submit(self.python, 'linux/' + check, at=at, quiet=True)) for check in checks]
            self.run('dotnet', 'build', 'tests/Engine', '-c', 'Release', '-v', 'quiet', '-p:UseSharedCompilation=false', '-p:RestoreLockedMode=true', at=at, quiet=True)
            if not name:  # The program for the VM uses the same contracts. Without this, only a package would tell that it no longer fits.
                build = ('dotnet', 'build', 'tests/Lab', '-c', 'Release', '-v', 'quiet', '-p:UseSharedCompilation=false', '-p:RestoreLockedMode=true')
                running.append(('tests/Lab', side.submit(lambda: (self.run(*build, at=at, quiet=True), 'OK')[1])))
            self.run('dotnet', 'tests/Engine/bin/Release/net10.0-windows/Tests.dll', *[name] if name else [], at=at)
            for check, end in running:
                print(f'{check}: {end.result().splitlines()[-1]}', flush=True)

    def window(self, at, feed, *words):
        """Many small shares, a few at a time: a share that hangs ends alone, and the others still tell what they found."""
        wine, room = at/'tests/Window/wine', []
        # The name says what the image was made from, so a changed one is never mistaken for the one before.
        image = 'localhost/wsl-disk-manager-wine:' + sha256(b''.join((wine/name).read_bytes() for name in ('Containerfile', 'fonts.py', 'run.sh'))).hexdigest()[:12]
        if subprocess.run(['podman', 'image', 'exists', image]).returncode:
            self.run('podman', 'build', '-q', '-t', image, wine, at=at, quiet=True)
        self.fresh(feed)
        app = self.publish('tests/Window', feed, at, 'wine', '-p:InWine=true')
        many = 24
        if words[:1] == ('pictures',):
            many = 96  # Each share has less than five minutes, and there are thousands of pictures.
            to = Path(words[1]).resolve()
            to.mkdir(parents=True, exist_ok=True)
            room, call = ['-v', f'{to}:/out'], lambda share: ['pictures', '/out', share, *words[2:]]
        elif words[:1] == ('widths',):
            many, call = 72, lambda share: ['widths', share]
        else:
            many, call = 1 if words else 24, lambda share: [*words, share]

        def one(number):
            return subprocess.run(['podman', 'run', '--rm', '--network', 'none', '--cap-drop', 'all', '--security-opt', 'no-new-privileges', '--memory', '3g', '--memory-swap', '3g', '--pids-limit', '1000',
                                   '-v', f'{app}:/app:ro', *room, image, '/run.sh', *call(f'{number + 1}/{many}')], text=True, errors='replace', stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        with ThreadPoolExecutor(int(os.environ.get('SIDE', 8))) as side:
            done = list(side.map(one, range(many)))
        if words[:1] == ('pictures',):
            for drawn in to.glob('*.drawn'):
                drawn.rename(drawn.with_suffix('.png'))
        said = [line for share in done for line in share.stdout.splitlines() if line.strip()]
        (self.folder/'window.txt').write_text('\n'.join(said))
        print(*(line for line in said if not line.startswith(('Passed ', 'All ', 'Message ', '0 screens'))), sep='\n')
        for number, share in enumerate(done, 1):
            if share.returncode == 124: print(f'Share {number} of {many} had no time left. What it did not reach is missing.')
        bad = sum(share.returncode != 0 for share in done)
        print(f'{sum(line.startswith("Passed ") for line in said)} passed, {sum(line.startswith("FAILED ") for line in said)} failed, {bad} of {many} shares with a fault. All words: {self.folder/"window.txt"}')
        if bad:
            raise SystemExit(1)

    def pack(self, at, feed, scripts=None, before=None):
        self.fresh(feed)
        window, lab = self.publish('tests/Window', feed, at), self.publish('tests/Lab', feed, at)
        inside = {'app': [(path, path.relative_to(window)) for path in sorted(window.rglob('*')) if path.is_file()],
                  'lab': [(lab/'Lab.exe', 'Lab.exe'), (at/'linux/wsl-disk.py', 'script/wsl-disk.py'), (at/'tests/vm/helper.py', 'helper/helper.py'), *((path, f'linux/{path.name}') for path in sorted((at/'linux').glob('*.py')))]
                         + ([(scripts/'wsl-disk.ps1', 'script/wsl-disk.ps1')] if scripts else []) + ([(before/name, f'script-before/{name}') for name in ('wsl-disk.ps1', 'wsl-disk.py')] if before else [])}
        for name, content in inside.items():
            new = self.folder/f'{name}.zip.new'
            with ZipFile(new, 'w', ZIP_DEFLATED, compresslevel=5) as archive:
                for path, place in content:
                    archive.write(path, place)
            new.rename(self.folder/f'{name}.zip')
        shutil.rmtree(at/'artifacts')
        self.run('sha256sum', 'app.zip', 'lab.zip', at=self.folder)

    def candidate(self, feed):
        to = self.folder/'program'
        if to.exists():
            raise SystemExit(f'{to} is there already.')
        self.fresh(feed)
        sums = []
        for number in range(2):  # A second build of the same files has to give the same archive. Otherwise nobody can check what was published.
            with tempfile.TemporaryDirectory(dir=self.folder/'tmp') as folder:
                at = mirror(Path(folder)/'wsl-disk-manager')
                if number == 0:
                    self.python('scripts/packages.py', feed, at=at)
                    self.test(at)
                self.python('scripts/build.py', feed, at=at, quiet=True)
                sums.append((at/'artifacts/release/SHA256SUMS.txt').read_text())
                if number == 1:
                    if sums[0] != sums[1]:
                        raise SystemExit(f'Two builds of the same files differ:\n{sums[0]}{sums[1]}')
                    shutil.copytree(at/'artifacts/release', to)
        print(f'Two builds are equal.\n{sums[0]}', end='')


def main():
    if len(sys.argv) < 3:
        raise SystemExit(__doc__)
    work, command, words = Work(Path(sys.argv[1]).resolve()), sys.argv[2], sys.argv[3:]
    if root == work.folder or root in work.folder.parents:
        raise SystemExit('FOLDER has to lie outside the project.')
    if command == 'candidate':
        return work.candidate(Path(words[0]).resolve())
    with open(work.folder/'copy.lock', 'w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)  # A second command waits for the copy.
        at = mirror(work.folder/'copy')
        if command == 'test':
            work.test(at, *words)
        elif command == 'pack':
            work.pack(at, *(Path(word).resolve() for word in words))
        elif command == 'window':
            work.window(at, Path(words[0]).resolve(), *words[1:])
        elif command == 'rules':
            work.python('tests/broken-rules.py', *words, at=at)
        elif command == 'lock':
            work.fresh(Path(words[0]).resolve())
            for project in projects:
                work.run('dotnet', 'restore', project, '--force-evaluate', *work.sources(Path(words[0]).resolve()), at=at, quiet=True)
            for lock_file in at.rglob('packages.lock.json'):
                shutil.copy(lock_file, root/lock_file.relative_to(at))
        else:
            raise SystemExit(__doc__)


if __name__ == '__main__':
    main()
