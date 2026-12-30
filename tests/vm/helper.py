"""Runs inside a disposable distribution of a test machine and kills wsl-disk.py after each single change, for real. The steps h1 to h9 start it.

helper.py disk                                     remember the test disk and print its IDs
helper.py crash connect|disconnect N off|on FILE   do it, and die after change number N
helper.py look                                     what is left after the start of Linux, and after the app looked
helper.py run ...                                  wsl-disk.py with these words
helper.py clean                                    back to a fresh Linux
"""
import importlib.util, json, os, shutil, signal, subprocess, sys, time
from pathlib import Path
HERE = Path(__file__).resolve().parent
if HERE != Path('/root/helper') or not (HERE/'test-machine').exists(): sys.exit('Only for the disposable distribution in the test VM.')
short, pause = '--short' in sys.argv, '--pause' in sys.argv
words = [a for a in sys.argv[1:] if not a.startswith('--')]
FILE = HERE/'wsl-disk.py'
spec = importlib.util.spec_from_file_location('disk', FILE); disk = importlib.util.module_from_spec(spec)
source = FILE.read_bytes(); spec.loader.exec_module(disk); disk.SOURCE = source
SIZE, FOLDER = 1 << 30, '/srv/deep/data'
KNOWN = HERE/'disk.json'

def helper(*args):
    out = subprocess.run([sys.executable, '-I', '-B', str(FILE), *map(str, args)], capture_output=True, text=True)
    try: return json.loads(out.stdout)
    except ValueError: return dict(error='no answer', message=(out.stdout + out.stderr)[-400:])

def locked(path):
    out = subprocess.run(['lsattr', '-d', str(path)], capture_output=True, text=True).stdout
    return 'i' in out.split(' ')[0]

def left():
    out = []
    for name in ('/srv/deep/data', '/srv/deep'):
        if os.path.lexists(name): out.append(('locked ' if locked(name) else '') + 'folder ' + name)
    text = lambda p: Path(p).read_text() if Path(p).exists() else ''
    if 'x-wsl-disk=' in text('/etc/fstab'): out.append('line in fstab')
    for name in ('/etc/wsl-disks.json', '/etc/wsl-disk-names.json', '/usr/local/lib/wsl-disk.py'):
        if os.path.exists(name): out.append(name)
    if 'wsl-disk.py' in text('/etc/wsl.conf'): out.append('command in wsl.conf')
    if os.path.lexists(disk.UNIT) or os.path.lexists(disk.WANTED): out.append('start service')
    return out

def at_folder():
    return subprocess.run(['findmnt', '-rno', 'SOURCE,FSTYPE', FOLDER], capture_output=True, text=True).stdout.strip()

def wait_start():
    """The start step of this start has ended, or there is none."""
    text = Path('/etc/wsl.conf').read_text() if Path('/etc/wsl.conf').exists() else ''
    for turn in range(120):
        state = subprocess.run(['systemctl', 'show', '-p', 'ActiveState', '--value', 'wsl-disks.service'], capture_output=True, text=True).stdout.strip() if shutil.which('systemctl') else 'no systemd'
        ours = os.path.exists(disk.PROGRAM) and ('wsl-disk.py' in text or os.path.lexists(disk.WANTED))
        if state not in ('activating', 'reloading') and (not ours or os.path.exists('/run/wsl-disk-boot.json') or turn > 40): return state
        time.sleep(.5)
    return 'still running'

if words[0] == 'disk':
    for name, number, sequence, image, size in disk.devices():
        if size == SIZE and image:
            if disk.probe('/dev/' + name).get('TYPE') != 'ext4': subprocess.run(['mkfs.ext4', '-q', '/dev/' + name], check=True)
            KNOWN.write_text(json.dumps(dict(image=image, uuid=disk.probe('/dev/' + name)['UUID'])))
    print(KNOWN.read_text())
elif words[0] == 'run':
    print(json.dumps(helper(*words[1:])))
elif words[0] == 'crash':
    known = json.loads(KNOWN.read_text()); what, step, auto, path = words[1], int(words[2]), words[3], words[4]
    connect = ('connect', known['image'], SIZE, FOLDER, known['uuid'], auto, path)
    wait_start()
    if what == 'disconnect':
        answer = helper(*connect)
        if 'error' in answer: print(json.dumps(dict(at='could not connect before', answer=answer))); sys.exit()
    count, draft = 0, getattr(disk, 'DRAFT', '.')
    def wrap(real, name, before=False):
        def call(*a, **k):
            global count
            subject = next((str(x) for x in a if isinstance(x, (str, Path))), '')
            if name == 'command': subject = ' '.join(str(x) for x in a[1:3])
            skip = not before and Path(subject).name.startswith(draft) or name == 'make' and os.path.isdir(subject) or subject.startswith('sync') or name == 'delete' and not os.path.lexists(subject)
            result = None if before else real(*a, **k)
            if not skip:
                count += 1
                at = f'{name} {subject}'
                if at.startswith(sys.argv[-1]) if pause else count == step:
                    print(json.dumps(dict(at=at, left=left() if pause else None)), flush=True)
                    os.kill(os.getpid(), signal.SIGSTOP if pause else signal.SIGKILL)
            return real(*a, **k) if before else result
        return call
    disk.seal = wrap(disk.seal, 'lock or unlock'); disk.View.run = wrap(disk.View.run, 'command')
    if not short: os.replace = wrap(os.replace, 'before moving', True)
    disk.replace = wrap(disk.replace, 'write')
    for name, word in (('mkdir', 'make'), ('rmdir', 'remove'), ('unlink', 'delete'), ('symlink_to', 'link')): setattr(Path, name, wrap(getattr(Path, name), word))
    try: answer = disk.main(*map(str, connect)) if what == 'connect' else disk.main('disconnect', known['image'], str(SIZE))
    except disk.Refusal as error: answer = dict(error=error.code, message=error.message)
    print(json.dumps(dict(at='end', changes=count, answer=answer, left=left())))
elif words[0] == 'look':
    state = wait_start(); mounted = at_folder(); start = left()
    answer = helper('names', FOLDER); same = left() == start; helper('finish'); app = left()
    free = None
    if not at_folder() and not os.path.lexists('/srv/deep'):
        os.makedirs(FOLDER); os.rmdir(FOLDER); os.rmdir('/srv/deep'); free = True  # The name can be used like a new one.
    print(json.dumps(dict(service=state, mounted=mounted, start=start, only_read=same, app=app, names=answer.get('result', answer), reusable=free)))
elif words[0] == 'clean':
    known = json.loads(KNOWN.read_text()); helper('disconnect', known['image'], SIZE); helper('auto', known['image'], 'off')
    for name in ('/srv/deep/data', '/srv/deep', '/projects', '/website', '/gone', '/data', '/other', '/old_data', '/srv/old', '/media/old', '/mine', '/unit', '/byhand'):
        subprocess.run(['umount', name], capture_output=True)
        subprocess.run(['chattr', '-i', name], capture_output=True)
        subprocess.run(['rm', '-rf', '--one-file-system', name])
    for name in ('/etc/fstab', '/etc/wsl-disks.json', '/etc/wsl-disk-names.json', '/usr/local/lib/wsl-disk.py', '/etc/wsl.conf', str(disk.UNIT), str(disk.WANTED)): Path(name).unlink(missing_ok=True)
    for name in ('fstab', 'wsl.conf'):
        if (HERE/('keep-' + name)).exists(): shutil.copyfile(HERE/('keep-' + name), '/etc/' + name)
    print('clean', left())
