"""The app's own part inside Linux. It runs after wsl-disk.py in the same program and uses its functions.

The app starts this once for an operation and then sends one request per line. Each answer is one line
of JSON. During long work the lines in between report the progress. The line "cancel" or a closed input
stops the work at the next safe point.
"""
import base64
import hashlib
import mmap
import select
import signal
import threading


class Cancelled(Exception):
    pass


# The conversation with the app

INPUT, SAID, ENDED = bytearray(), [0.0], False


def say(value):
    data = memoryview(json.dumps(value).encode() + b'\n')
    while data:
        data = data[os.write(1, data):]
    SAID[0] = time.monotonic()


def heard(wait):
    """Read what the app sent. During work the only line it sends is "cancel"."""
    global ENDED
    if not ENDED and select.select([0], [], [], wait)[0]:
        part = os.read(0, 65536)
        INPUT.extend(part)
        ENDED = not part


def beat(stop=True):
    """Show the app that Linux still works, and stop here after Cancel."""
    heard(0)
    if stop and (ENDED or b'cancel\n' in INPUT):
        raise Cancelled
    if time.monotonic() - SAID[0] > 5:
        say({})


def report(stage, done=0, total=0, often=0.25):
    beat()
    if not often or time.monotonic() - SAID[0] > often:
        say(dict(stage=stage, done=min(done, total), total=total))


HELD = []


def lock(seconds):
    """The lock file of wsl-disk.py. That program holds it until it ends, this one only for one request. Returns whether the request may go on."""
    if HELD:
        return True
    handle = os.open(RUN/'wsl-disk-manager.lock', os.O_WRONLY | os.O_APPEND | os.O_CREAT | os.O_NOFOLLOW, 0o600)
    end = time.monotonic() + seconds
    while True:
        try:
            fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
            HELD.append(handle)
            return True
        except BlockingIOError:
            if time.monotonic() >= end:
                os.close(handle)
                return False
            time.sleep(0.25)


def unlock():
    while HELD:
        os.close(HELD.pop())


PASSES = 0, 70, 90, 92, 95, 100  # How e2fsck itself divides its five steps.


def work(*command, stage='', stop=True):
    """Run a long command. Returns its exit code and output. The argument {} becomes the place where e2fsck reports its progress.

    Without stop the command always finishes, even if the app or this program has gone. Half a change would damage the filesystem.
    Then it also keeps the lock of this request until it ends."""
    quiet = [] if stop else [OSError]  # Nobody listens any more. That is no reason to end the work.
    read, write = os.pipe()
    with tempfile.TemporaryFile() as output:
        child = subprocess.Popen([str(write) if part == '{}' else part for part in command], stdin=subprocess.DEVNULL, stdout=output, stderr=output,
                                 pass_fds=[write] if stop else [write, *HELD], start_new_session=not stop, env={'PATH': '/usr/sbin:/usr/bin:/sbin:/bin', 'LC_ALL': 'C'})
        os.close(write)
        text = b''
        try:
            while child.poll() is None:
                with contextlib.suppress(*quiet):
                    beat(stop)
                if read is None:
                    time.sleep(0.1)
                elif select.select([read], [], [], 0.25)[0]:
                    part = os.read(read, 65536)
                    if not part:
                        os.close(read)
                        read = None
                    *lines, text = (text + part).split(b'\n')
                    step = lines[-1].split() if lines else []
                    if stage and len(step) > 2 and int(step[0]) < len(PASSES):
                        low, high = PASSES[int(step[0]) - 1], PASSES[int(step[0])]
                        with contextlib.suppress(*quiet):
                            say(dict(stage=stage, done=round(low + (high - low) * min(1, int(step[1]) / max(1, int(step[2])))),
                                     total=100, percent=True))
        except BaseException:
            child.terminate()
            try:
                child.wait(20)
            except subprocess.TimeoutExpired:
                child.kill()
                child.wait()
            raise
        finally:
            if read is not None:
                os.close(read)
        output.seek(0)
        return child.returncode, output.read(1 << 20)


def absent(*names):
    return [name for name in names if not shutil.which(name, path='/usr/sbin:/usr/bin:/sbin:/bin')]


def tools(*names):
    names = absent(*names)
    require(not names, 'tools', f'Install {" and ".join(names)} in this distribution first.')


# The default Linux account

def account(fallback):
    """The account that WSL starts programs with. /etc/wsl.conf comes before the setting in Windows."""
    section = name = ''
    for line in (content(CONF) if CONF.exists() else '').splitlines():
        words = line.split('#')[0].strip()
        if words.startswith('['):
            section = words.strip('[] ').lower()
        elif section == 'user' and words.partition('=')[0].strip().lower() == 'default':
            name = name or words.partition('=')[2].strip().strip('"')
    try:
        return pwd.getpwnam(name)
    except KeyError:
        return pwd.getpwuid(fallback)


def as_user(user, function):
    """Run a function with the rights of this account in the main mount view. Yields the bytes that it writes."""
    read, write = os.pipe()
    child = os.fork()
    if not child:
        try:
            os.close(read)
            os.initgroups(user.pw_name, user.pw_gid)
            os.setgid(user.pw_gid)
            os.setuid(user.pw_uid)
            with open(write, 'wb') as out:
                function(out)
            os._exit(0)
        except FileNotFoundError:
            os._exit(2)
        except BaseException:
            os._exit(1)
    os.close(write)
    try:
        while part := os.read(read, 393216):
            beat()
            yield part
    finally:
        os.close(read)
        code = os.waitstatus_to_exitcode(os.waitpid(child, 0)[1])
    require(code != 2, 'gone', 'There is no such file on this disk.')
    require(not code, 'read', 'The Linux account could not read this.')


# What this distribution shows now

def look(images=()):
    """Every data disk that this distribution knows, mounts or was asked about."""
    lock(10)  # The step at the start of Linux may still connect disks.
    table = rows(told(PROC/'1/mountinfo'))
    system = {row[0] for row in table if row[2] == '/' or row[2].startswith(('/mnt/wslg/', '/usr/lib/wsl/'))}
    places = {row[0] for row in table if row[1] == '/' and row[3] == 'ext4'} - system
    known = {disk[3]: disk for disk in devices() if disk[3] and disk[1] not in system}
    answer = status([image for image in dict.fromkeys([*images, *(key for key, disk in known.items() if disk[1] in places)])], strict=False)
    writable = {(row[0], row[2]): row[4] for row in table}
    for item in answer['disks']:
        disk = known.get(item['image'])
        if disk:
            item.update(name='/dev/' + disk[0], capacity=disk[4], errors=0)
            with contextlib.suppress(OSError):
                item['errors'] = superblock(item['name'])['errors']
        if disk and item['state'] == 'connected':
            folder = next((row[2] for row in table if row[:2] == (disk[1], '/')), item['folders'][0])
            item.update(json.loads(b''.join(as_user(USER, lambda out: out.write(json.dumps(
                access(folder, raw(disk[1]), writable.get((disk[1], folder)))).encode())))), folder=folder, partial=unfinished(folder), given=given(folder) is not None)
            item.update(contents(folder, raw(disk[1]), item['name']))
    # All Linux systems run in one small PC, so this is when WSL started, and not only this one.
    began = next((int(line.split()[1]) for line in told(PROC/'stat').splitlines() if line.startswith('btime ')), None)
    return dict(answer, login=USER.pw_name, began=began)


def own_files(name):
    """How many of the counted files belong to ext4 itself. Newer tools add one, in which it notes what was deleted while a program had it open."""
    with contextlib.suppress(OSError), open(name, 'rb') as file:
        file.seek(1024 + 92)
        return 12 if int.from_bytes(file.read(4), 'little') & 0x1000 else 11
    return 11


def contents(folder, device, name=''):
    """How many files and folders are on a disk, and whether there are none. Linux keeps the number, so nothing is counted."""
    with contextlib.suppress(OSError):
        handle = os.open(folder, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            if os.fstat(handle).st_dev == device:
                size, names = os.fstatvfs(handle), os.listdir(handle)
                return dict(files=max(0, size.f_files - size.f_ffree - own_files(name)), empty=not names or names == ['lost+found'] and empty_lost(handle))
        finally:
            os.close(handle)
    return {}


def access(folder, device, writable):
    """Use as the default account sees it. No file is written for this."""
    try:
        if os.stat(folder, follow_symlinks=False).st_dev != device:
            return dict(access='unknown')
        size = os.statvfs(folder)
        return dict(total=size.f_blocks * size.f_frsize, used=(size.f_blocks - size.f_bfree) * size.f_frsize,
                    available=size.f_bavail * size.f_frsize,
                    access='none' if not os.access(folder, os.R_OK | os.X_OK) else
                    'write' if writable and os.access(folder, os.W_OK) else 'read')
    except OSError:
        return dict(access='unknown')


# Work on whole disks, always with mounts that no other program sees

def private():
    """Give this program its own mount view once. Its mounts end with it, whatever happens."""
    if os.readlink('/proc/self/ns/mnt') == os.readlink('/proc/1/ns/mnt'):
        import ctypes
        calls = ctypes.CDLL(None, use_errno=True)
        if calls.unshare(0x20000):
            raise OSError(ctypes.get_errno(), 'unshare')
        require(run('mount', '--make-rprivate', '/').returncode == 0, 'mount', 'Linux could not make a private mount view.')


def find(disk, exclusive=True):
    """The device of this disk after the full identity check. exclusive: no program and no mount uses it."""
    found = attached(disk['image'])
    require(found, 'missing', 'The disk is not attached to WSL.')
    device = check_device(found, disk['capacity'])
    data = ext4(device, disk.get('uuid') or '-')
    require(not exclusive or free(device), 'busy', 'The disk is in use. Disconnect it first.')
    return found, device, data


@contextlib.contextmanager
def mounted_at(disk, write):
    """Mount the disk where only this program sees it. A disk that is connected stays connected."""
    private()
    found, device, _ = find(disk, False)
    folder = Path(tempfile.mkdtemp(prefix='wsl-disk-', dir=RUN))
    options, last = 'nodev,nosuid,noexec,noatime,', None
    try:
        for mode in ['rw'] if write else ['ro', 'rw']:
            last = run('mount', '-i', '-t', 'ext4', '-o', options + mode, '--', device, str(folder))
            if not last.returncode:
                break
        require(last.returncode == 0, 'mount', 'Linux could not mount the disk: ' + said(last))
        try:
            # Linux refuses a second read-only mount of a connected disk, so only this one mount becomes read-only.
            require(write or run('mount', '-o', 'remount,bind,ro,' + options.rstrip(','), str(folder)).returncode == 0, 'mount',
                    'Linux could not mount the disk read-only.')
            row = next((row for row in rows(told(Path('/proc/self/mountinfo'))) if row[2] == str(folder)), None)
            require(row and row[:2] == (found[1], '/') and (row[4] or not write) and folder.stat().st_dev == raw(found[1]), 'readonly',
                    'Linux mounted the disk read-only. Check the filesystem first.')
            yield folder
            require(attached(disk['image']) == found, 'identity', 'The disk changed during the work.')
        finally:
            work('umount', '-i', '--', str(folder), stop=False)
    finally:
        with contextlib.suppress(OSError):
            folder.rmdir()  # Removes only an empty folder.


# Copy files from one disk to another

BLOCK = 4 << 20


def extents(file, size):
    """The parts of a file that hold data."""
    at = 0
    while at < size:
        try:
            start = os.lseek(file, at, os.SEEK_DATA)
        except OSError as error:
            if error.errno == errno.ENXIO:
                return
            raise
        at = os.lseek(file, start, os.SEEK_HOLE)
        yield start, min(at, size)


def together(*lists):
    """Several lists of parts as one list without overlaps."""
    end = 0
    for start, stop in sorted(part for parts in lists for part in parts):
        if stop > end:
            yield max(start, end), stop
            end = stop


UNREADABLE = errno.EIO, errno.EUCLEAN, errno.EBADMSG  # The disk itself fails, not the right to read it.


def shown(name):
    """A name as the app gets it. Linux allows bytes that are no text, and JSON does not."""
    return ''.join(chr(0x10FE00 + ord(letter) - 0xDC00) if '\udc80' <= letter <= '\udcff' else letter for letter in name)


def inner(name):
    """The same name for Linux again."""
    return ''.join(chr(ord(letter) - 0x10FE00 + 0xDC00) if 0x10FE80 <= ord(letter) <= 0x10FEFF else letter for letter in name)


def steps(path):
    """The parts of a path inside a disk. None of them may lead somewhere else."""
    parts = path.split('/') if path else []
    require(all(part not in ('', '.', '..') and '\0' not in part and len(os.fsencode(part)) < 256 for part in parts), 'path', 'Choose a file or folder inside the disk.')
    return parts


class Choice:
    """The files and folders that are meant, as paths inside the disk. A folder stands for everything inside. None means all.

    Into a new folder goes what lies below the folder that all of them share. Otherwise each one keeps its whole path."""

    def __init__(self, picks=None, folder=''):
        self.whole, self.base, self.picks, self.above, self.leave = picks is None, '', set(), set(), set()
        if self.whole:
            return
        picks = [inner(path) for path in picks]
        require(picks and all(steps(path) for path in picks), 'path', 'Choose a file or folder inside the disk.')
        if folder:
            self.base = os.path.commonpath([os.path.dirname(path) for path in picks])
        self.picks = {path[len(self.base) + 1 if self.base else 0:] for path in picks}
        for path in self.picks:
            parts = path.split('/')
            self.above.update('/'.join(parts[:end]) for end in range(1, len(parts)))

    def wants(self, path, whole):
        """Whether everything below this path is meant, or only a part of it. None when it stays out."""
        if path in self.leave:
            return None
        return True if whole or path in self.picks else False if path in self.above else None


class Mirror:
    """Make one folder equal to another: names, content, owners, permissions, times, links and extended attributes.

    Without deep a file with the same size and time counts as equal, which lets an interrupted copy go on. With
    deep the content of both sides is read again and compared. changed counts everything that was not equal.

    choice names the files that are meant. With rescue a file that the disk cannot give back any more is left out and named in unread."""

    def __init__(self, source, dest, stage, total, deep, choice=None, rescue=False):
        self.source, self.dest, self.stage, self.total, self.deep = source, dest, stage, total, deep
        self.choice, self.rescue, self.unread = choice or Choice(), rescue, set()
        self.done = self.files = self.bytes = self.changed = 0
        self.links, self.used, self.names = {}, set(), []

    def run(self):
        self.folder(self.source, self.dest, '', {'lost+found'} if empty_lost(self.source) else (), self.choice.whole)
        return self

    def note(self, path):
        self.changed += 1
        if len(self.names) < 3 and path not in self.names:
            self.names.append(path)

    def step(self, size):
        self.done += size
        report(self.stage, self.done, self.total)

    def folder(self, source, dest, path, skip=(), whole=True):
        names = {name: below for name in sorted(os.listdir(source)) if name not in skip and (below := self.choice.wants(path + name, whole)) is not None}
        for name in set(os.listdir(dest)).difference(names, skip):
            remove(dest, name)
            self.note(path + name)
        for name, below in names.items():
            try:
                self.item(source, dest, name, path + name, below)
            except OSError as error:
                if self.rescue and error.errno in UNREADABLE:
                    self.unread.add(path + name)
                    with contextlib.suppress(FileNotFoundError):
                        remove(dest, name)
                    continue
                if error.errno in (errno.ENOENT, errno.ELOOP, errno.ENOTDIR):
                    self.note(path + name)  # Removed or replaced on the source during the copy. The next round looks again.
                    continue
                require(error.errno not in (errno.ENOSPC, errno.EDQUOT), 'space', 'The destination disk is full.')
                raise Refusal('copy', f'Linux could not copy {path + name}: {error.strerror}') from None

    def item(self, source, dest, name, path, whole=True):
        beat()
        info = os.stat(name, dir_fd=source, follow_symlinks=False)
        kind = stat.S_IFMT(info.st_mode)
        try:
            old = os.stat(name, dir_fd=dest, follow_symlinks=False)
        except FileNotFoundError:
            old = None
        first = self.links.get(info.st_ino) if kind != stat.S_IFDIR and info.st_nlink > 1 else None
        self.files += bool(first)
        if first and old and os.stat(first, dir_fd=self.dest, follow_symlinks=False).st_ino == old.st_ino:
            return
        if old and (first or stat.S_IFMT(old.st_mode) != kind or old.st_ino in self.used or
                    kind != stat.S_IFDIR and old.st_nlink > 1 and info.st_nlink == 1):
            remove(dest, name)
            old = None
        if first:
            os.link(first, name, src_dir_fd=self.dest, dst_dir_fd=dest, follow_symlinks=False)
            return self.note(path)
        if kind == stat.S_IFDIR:
            if not old:
                os.mkdir(name, 0o700, dir_fd=dest)
                self.note(path)
            flags = os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW
            below = os.open(name, flags, dir_fd=source)
            try:
                into = os.open(name, flags, dir_fd=dest)
                try:
                    self.folder(below, into, path + '/', whole=whole)
                finally:
                    os.close(into)
            finally:
                os.close(below)
        elif kind == stat.S_IFREG:
            info = self.data(source, dest, name, old, path)
        elif kind == stat.S_IFLNK:
            target = os.readlink(name, dir_fd=source)
            if old and os.readlink(name, dir_fd=dest) != target:
                remove(dest, name)
                old = None
            if not old:
                os.symlink(target, name, dir_fd=dest)
                self.note(path)
        elif not old or old.st_rdev != info.st_rdev:
            if old:
                remove(dest, name)
            os.mknod(name, kind | 0o600, info.st_rdev, dir_fd=dest)
            self.note(path)
        if attributes(source, dest, name, info):
            self.note(path)
        self.files += kind != stat.S_IFDIR
        if kind != stat.S_IFDIR and info.st_nlink > 1:
            self.links[info.st_ino] = path
            self.used.add(os.stat(name, dir_fd=dest, follow_symlinks=False).st_ino)  # Another file of the source needs its own.

    def data(self, source, dest, name, old, path):
        give = os.open(name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=source)
        try:
            info = os.fstat(give)
            if not stat.S_ISREG(info.st_mode):
                raise FileNotFoundError(errno.ENOENT, 'replaced')
            get = os.open(name, os.O_RDWR | os.O_CREAT | os.O_NOFOLLOW, 0o600, dir_fd=dest)
            try:
                same = old and (old.st_size, old.st_mtime_ns) == (info.st_size, info.st_mtime_ns)
                if not old or old.st_size != info.st_size:
                    os.ftruncate(get, info.st_size)
                if same and not self.deep:
                    self.step(sum(end - start for start, end in extents(give, info.st_size)))
                elif old and old.st_size:
                    if self.compare(give, get, info.st_size) or not same:
                        self.note(path)
                else:
                    for start, end in extents(give, info.st_size):
                        os.lseek(get, start, os.SEEK_SET)
                        while start < end:
                            sent = os.sendfile(get, give, start, min(BLOCK, end - start))
                            if not sent:
                                break  # The file became shorter. The next round corrects the size.
                            start += sent
                            self.step(sent)
                    if not old or info.st_size:
                        self.note(path)
                self.bytes += info.st_size
            finally:
                os.close(get)
        finally:
            os.close(give)
        return info

    def compare(self, give, get, size):
        """Read both files and write only the parts that differ. Returns whether there were any."""
        os.posix_fadvise(get, 0, 0, os.POSIX_FADV_DONTNEED)  # Read what the disk really holds.
        differs = False
        for start, end in together(list(extents(give, size)), list(extents(get, size))):
            while start < end:
                length = min(BLOCK, end - start)
                part = os.pread(give, length, start)
                if not part:
                    break
                if part != os.pread(get, len(part), start):
                    differs = True
                    for at in range(0, len(part), 65536):
                        os.pwrite(get, part[at:at + 65536], start + at)
                start += len(part)
                self.step(len(part))
        return differs


def attributes(source, dest, name, info):
    """Give an item the owner, permissions, extended attributes and time of the original. Returns whether anything differed."""
    link, changed = stat.S_ISLNK(info.st_mode), False
    now = os.stat(name, dir_fd=dest, follow_symlinks=False)
    if (now.st_uid, now.st_gid) != (info.st_uid, info.st_gid):
        os.chown(name, info.st_uid, info.st_gid, dir_fd=dest, follow_symlinks=False)
        changed, now = True, os.stat(name, dir_fd=dest, follow_symlinks=False)
    if not link and stat.S_IMODE(now.st_mode) != stat.S_IMODE(info.st_mode):
        os.chmod(name, stat.S_IMODE(info.st_mode), dir_fd=dest)
        changed = True
    wanted, there = (extras(handle, name) for handle in (source, dest))
    if wanted != there:
        place = f'/proc/self/fd/{dest}/{name}'
        for key in there.keys() - wanted.keys():
            os.removexattr(place, key, follow_symlinks=False)
        for key, value in wanted.items():
            if there.get(key) != value:
                os.setxattr(place, key, value, follow_symlinks=False)
        changed = True
    if now.st_mtime_ns != info.st_mtime_ns:
        os.utime(name, ns=(info.st_atime_ns, info.st_mtime_ns), dir_fd=dest, follow_symlinks=False)
        changed = True
    return changed


def extras(handle, name):
    place = f'/proc/self/fd/{handle}/{name}'
    return {key: os.getxattr(place, key, follow_symlinks=False) for key in os.listxattr(place, follow_symlinks=False)}


def remove(handle, name):
    if stat.S_ISDIR(os.stat(name, dir_fd=handle, follow_symlinks=False).st_mode):
        below = os.open(name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=handle)
        try:
            for item in os.listdir(below):
                beat()
                remove(below, item)
        finally:
            os.close(below)
        os.rmdir(name, dir_fd=handle)
    else:
        os.unlink(name, dir_fd=handle)


def empty_lost(root):
    """Every ext4 disk has this folder of its own. It is copied only if a repair put files there."""
    try:
        handle = os.open('lost+found', os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=root)
    except OSError:
        return False
    try:
        return not os.listdir(handle)
    finally:
        os.close(handle)


def measure(handle, links, choice=None, path='', whole=True):
    """(files, bytes on the disk) below a folder. A file with several names counts its bytes once."""
    files = size = 0
    for name in os.listdir(handle):
        beat()
        inside = True if not choice else choice.wants(path + name, whole)
        if inside is None:
            continue
        try:
            info = os.stat(name, dir_fd=handle, follow_symlinks=False)
            if stat.S_ISDIR(info.st_mode):
                below = os.open(name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=handle)
                try:
                    more = measure(below, links, choice, path + name + '/', inside)
                finally:
                    os.close(below)
                files, size = files + more[0], size + more[1]
            else:
                files += 1
                if info.st_nlink > 1:
                    if info.st_ino in links:
                        continue
                    links.add(info.st_ino)
        except FileNotFoundError:
            continue
        size += info.st_blocks * 512
    return files, size


NOTE = 'trusted.wsl-disk-copy'


def staging(source, folder):
    return '.transfer-' + hashlib.sha256(f'{source}|{folder}'.encode()).hexdigest()[:16]


def note(place):
    """What this program wrote down about a copy, on its folder. Empty for any other folder."""
    try:
        found = json.loads(os.getxattr(place, NOTE, follow_symlinks=False))
        return found if isinstance(found, dict) else {}
    except (OSError, ValueError):
        return {}


def unfinished(root):
    """The copies that were interrupted on this disk, as the app started them."""
    try:
        names = [name for name in os.listdir(root) if re.fullmatch(r'\.transfer-[0-9a-f]{16}(\.done)?', name)]
    except OSError:
        return []
    return [found for found in (note(f'{root}/{name}') for name in names) if found and not found.get('moved')]


def size_text(value):
    return f'{value / (1 << 30):.1f} GiB' if value >= 1 << 30 else f'{value / (1 << 20):.0f} MiB'


def flush(folder):
    code, output = work('sync', '-f', str(folder), stop=False)
    require(not code, 'sync', 'Linux could not write everything to the destination disk.')


class Arrival:
    """The place of a copy on the destination. The files grow in a hidden folder and get their own place only when all of them are compared."""

    def __init__(self, right, source, folder, work):
        self.right, self.source, self.given, self.work = right, source, folder, work
        self.way, name = steps(inner(folder)), staging(source, folder)
        require(not self.way or not self.way[0].startswith('.transfer-') and all(part.isprintable() for part in self.way), 'path', 'Choose another name for the folder.')
        self.path = '/'.join(self.way)
        self.place, self.ready, self.plan = right/name, right/(name + '.done'), right/(name + '.plan')
        self.target = right/self.path if self.path else None
        ours(self.place)
        ours(self.ready)

    def answer(self, done, earlier=None):
        return dict(files=done['files'], bytes=done['bytes'], folder=self.given, earlier=earlier, **said_of(self.plan))

    def known(self):
        """The answer when this work has ended before and nobody heard of it."""
        done = note(self.target) if self.target else {}
        if self.work and done.get('work') == self.work or self.work and (done := note(self.ready)).get('work') == self.work and done.get('moved'):
            flush(self.right)
            return self.answer(done, done['time'])
        if note(self.ready).get('moved'):
            self.ready.rmdir()  # An earlier copy ended completely, only close is missing.
        self.isNew = bool(self.target) and not os.path.lexists(self.target)
        return None

    def begin(self, needed, room):
        present = 0
        if self.place.exists():
            with opened(self.place) as into:
                present = measure(into, set())[1]
        check_space(self.right, max(0, needed - present), room)
        self.place.mkdir(mode=0o700, exist_ok=True)
        os.setxattr(self.place, NOTE, json.dumps(dict(source=self.source, folder=self.given)).encode())

    def compared(self, files, size, unread, finish):
        """Every file is there and right. From here on a new start only has to finish the moves."""
        if unread:
            write_plan(self.plan, dict(read_plan(self.plan), unread=unread))
        done = json.dumps(dict(source=self.source, folder=self.given, files=files, bytes=size, time=int(time.time()), work=self.work)).encode()
        if self.isNew:
            make_way(self.right, self.way[:-1])
            finish()
            if self.work:
                os.setxattr(self.place, NOTE, done)
            rename(self.place, self.target)
        else:
            os.setxattr(self.place, NOTE, done)
            os.rename(self.place, self.ready)

    def settle(self, joins):
        """Every file gets its place. A new folder has it already."""
        done = note(self.ready) if self.ready.exists() else None
        if done:
            with opened(self.ready) as finished, below(self.right, self.path) as into:
                settle_in(finished, into, '', read_plan(self.plan) if joins else None, self.right, self.path)
            if self.work:
                os.setxattr(self.ready, NOTE, json.dumps(dict(note(self.ready), work=self.work, moved=True)).encode())
            else:
                self.ready.rmdir()
        flush(self.right)
        return done


def transfer(source, dest, folder='', room=0, work='', picks=None, names='refuse', answers=None, rescue=False):
    """Copy files of one disk to another one, into a folder or into the disk itself.

    The copy grows in a hidden folder and gets its place only after a comparison without any difference. An
    interrupted copy goes on from there. Both disks may stay connected and in use.

    work is the number that the app gave this copy. A finished copy keeps it until the app has written down the end
    and calls close. So the same request after a crash gets the same answer and no conflict with its own files.

    picks are the files and folders that are meant. names says what happens with a file whose name the destination has already:
    refuse, both, replace or skip. answers says it for single ones. What is the same in both places is not copied again, and
    what is replaced moves aside and is never deleted. rescue leaves out what the source cannot give back any more, and names it."""
    require(source['image'] != dest['image'], 'identity', 'Choose two different disks.')
    choice = Choice(picks, folder)
    with mounted_at(source, False) as left, mounted_at(dest, True) as right:
        with below(left, choice.base) as give, opened(right) as lone:
            alone(lone)
            copied = Arrival(right, source['image'], folder, work)
            if found := copied.known():
                return found
            still_there(give, choice)
            joins = not copied.isNew and (names != 'refuse' or not choice.whole)
            earlier, done = None, None
            if copied.ready.exists():
                earlier = note(copied.ready)['time']
            else:
                if joins:
                    with below(right, copied.path) as into:
                        plan_names(give, into, choice, names, answers or {}, copied.plan)
                else:
                    copied.plan.unlink(missing_ok=True)
                    check_target(give, right, copied.path)
                report('files', often=0)
                files, needed = measure(give, set(), choice, '', choice.whole)
                copied.begin(needed, room)
                files, size, unread = copy(give, copied.place, needed, choice, rescue)
                if not joins:
                    check_target(give, right, copied.path)
                done = dict(files=files, bytes=size)
                copied.compared(files, size, unread, lambda: finish_root(give, copied.place) if choice.whole else finish_as(copied.right.joinpath(*copied.way[:-1]), copied.place))
            done = copied.settle(joins) or done
            answer = copied.answer(done, earlier)
            if not work:
                copied.plan.unlink(missing_ok=True)
    return answer


def refresh(source, dest, moment=0):
    """Bring a finished copy of a whole disk up to date before it takes over. The source is not used any more by now.

    With moment nothing may have been written to the copy since then, because that would be lost here."""
    require(source['image'] != dest['image'], 'identity', 'Choose two different disks.')
    with mounted_at(source, False) as left, mounted_at(dest, True) as right, opened(left) as give, opened(right) as into:
        alone(into)
        if moment:
            written = changed_since(into, moment)
            require(not written['files'], 'used', written['names'][0] if written['names'] else '')
        report('files', often=0)
        files, needed = measure(give, set())
        free = os.statvfs(right)
        present = measure(into, set())[1]
        require(needed - present < free.f_bavail * free.f_frsize, 'space', 'The destination disk is full.')
        Mirror(give, into, 'files', needed, False).run()
        for _ in range(3):
            flush(right)
            result = Mirror(give, into, 'compare', needed, True).run()
            if not result.changed:
                dress(give, into)
                return dict(files=result.files, bytes=result.bytes, folder='')
    raise Refusal('changing', f'{", ".join(result.names)} was still changing. Close the programs that use it and try again.')


# Files that Windows reads from a disk file by itself, for example from a backup

FEED = [False]  # The app still sends lines that belong to a stream.


def coming():
    """The lines that follow the request."""
    while True:
        while b'\n' not in INPUT:
            beat()
            heard(5)
        line, _, rest = bytes(INPUT).partition(b'\n')
        INPUT[:] = rest
        FEED[0] = not ends(line)
        if line == b'cancel':
            raise Cancelled
        yield json.loads(line)


def ends(line):
    return line == b'cancel' or line.startswith(b'{"finish"')


def drain():
    """A stream that ended early, for example because the disk is full. What the app had sent already is no request."""
    while FEED[0] and not ENDED:
        if b'\n' not in INPUT:
            heard(None)
            continue
        line, _, rest = bytes(INPUT).partition(b'\n')
        INPUT[:] = rest
        FEED[0] = not ends(line)


def meets(dest, folder, items):
    """Which of these names the destination has, with the sum of a file that could be the same."""
    path, found = '/'.join(steps(inner(folder))), []
    with mounted_at(dest, False) as right:
        if path and not os.path.lexists(right/path):
            return dict(names=[])
        with below(right, path) as into:
            absent_below = None
            for name, kind, size in items:
                report('names')
                name = inner(name)
                if absent_below and name.startswith(absent_below):
                    continue
                parts = name.split('/')
                try:
                    with below(into, '/'.join(parts[:-1])) as handle:
                        there = exists(handle, parts[-1])
                        if not there:
                            absent_below = name + '/'
                            continue
                        if kind == 'folder' and stat.S_ISDIR(there.st_mode):
                            continue
                        item = dict(path=shown(name), old=about(there))
                        if kind == 'file' == item['old']['kind'] and size == there.st_size:
                            with open(os.open(parts[-1], os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=handle), 'rb', 0) as file:
                                item['sha256'] = digest_of(file)
                        elif kind == 'link' == item['old']['kind']:
                            item['target'] = shown(os.readlink(parts[-1], dir_fd=handle))
                        found.append(item)
                        absent_below = name + '/'  # Something else has the name of this folder, so nothing inside can clash.
                except Refusal:
                    continue
    return dict(names=found)


def digest_of(file):
    digest = hashlib.sha256()
    while part := file.read(BLOCK):
        beat()
        digest.update(part)
    return digest.hexdigest()


def receive(source, dest, folder, work, bytes, room=0, picked=False, plan=None):
    """Put files on a disk that arrive line by line: an entry, its content in parts and its sum. The same places, names and comparisons as in transfer."""
    FEED[0] = True
    with mounted_at(dest, True) as right, opened(right) as lone:
        alone(lone)
        copied = Arrival(right, source, folder, work)
        if found := copied.known():
            return found
        joins, earlier, done = not copied.isNew and plan is not None, None, None
        if copied.ready.exists():
            earlier = note(copied.ready)['time']
        else:
            if copied.place.exists():
                remove(lone, copied.place.name)  # What came before cannot be compared with the source here. So it starts again.
            if joins:
                write_plan(copied.plan, dict(plan, decided={inner(path): answer for path, answer in plan['decided'].items()}))
            else:
                copied.plan.unlink(missing_ok=True)
                require(copied.isNew or not copied.path and list_empty(lone, copied), 'conflict', f'The destination already contains {folder}.')
            copied.begin(bytes, room)
            with opened(copied.place) as into:
                files, size, unread, root = unpack(into, copied.place, bytes)
            done = dict(files=files, bytes=size)

            def finish():
                if root and not picked:
                    put_attributes(copied.place, root)
                else:
                    finish_as(copied.right.joinpath(*copied.way[:-1]), copied.place)
            copied.compared(files, size, unread, finish)
        done = copied.settle(joins) or done
        return copied.answer(done, earlier)


def list_empty(handle, copied):
    return all(name in (copied.place.name, copied.ready.name, copied.plan.name) or name == 'lost+found' and empty_lost(handle) for name in os.listdir(handle))


def unpack(into, place, total):
    """Write what arrives, then read everything again from the disk and compare it with the sums."""
    files = size = 0
    sums, folders, unread, root, file, name = [], [], [], None, None, None
    try:
        for part in coming():
            if 'data' in part:
                data = base64.b64decode(part['data'])
                os.pwrite(file, data, part['at'])
                size += len(data)
                report('files', size, total)
            elif 'end' in part:
                put_attributes(file, entry)
                sums.append((name, part['end']))
                os.close(file)
                file = None
                files += 1
            elif 'unread' in part:
                if file is not None:
                    os.close(file)
                    file = None
                    os.unlink(name, dir_fd=into)
                unread.append(inner(part['unread']))
            elif 'finish' in part:
                break
            else:
                entry, kind, name = part, part['kind'], inner(part['path'])
                if not name:
                    root = entry
                    continue
                require(steps(name), 'path')
                if kind == 'folder':
                    os.mkdir(name, 0o700, dir_fd=into)
                    folders.append((name, entry))
                elif kind == 'file':
                    file = os.open(name, os.O_RDWR | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600, dir_fd=into)
                    os.ftruncate(file, entry['size'])
                elif kind == 'same':
                    os.link(inner(entry['target']), name, src_dir_fd=into, dst_dir_fd=into, follow_symlinks=False)
                    files += 1
                else:
                    if kind == 'link':
                        os.symlink(inner(entry['target']), name, dir_fd=into)
                    else:
                        os.mknod(name, stat.S_IFMT(entry['mode']) | 0o600, os.makedev(*entry.get('device', (0, 0))), dir_fd=into)
                    put_attributes(Path(f'/proc/self/fd/{into}/{name}'), entry)
                    files += 1
    finally:
        if file is not None:
            os.close(file)
    for name, entry in reversed(folders):
        put_attributes(Path(f'/proc/self/fd/{into}/{name}'), entry)
    flush(place)
    seen = 0
    for name, wanted in sums:
        with open(os.open(name, os.O_RDONLY | os.O_NOFOLLOW, dir_fd=into), 'rb', 0) as file:
            os.posix_fadvise(file.fileno(), 0, 0, os.POSIX_FADV_DONTNEED)
            require(digest_of(file) == wanted, 'compare', f'{shown(name)} is not the same after writing. Nothing got its place.')
            seen += min(os.fstat(file.fileno()).st_blocks * 512, os.fstat(file.fileno()).st_size)
        report('compare', seen, total)
    return files, size, unread, root


def put_attributes(place, entry):
    """Owner, extended attributes, rights and time, in this order, because each one can change the next."""
    isLink = isinstance(place, Path) and place.is_symlink()
    follow = {} if isinstance(place, int) else dict(follow_symlinks=False)
    os.chown(place, entry['uid'], entry['gid'], **follow)
    for key, value in entry.get('attributes', {}).items():
        os.setxattr(place, key, base64.b64decode(value), **follow)
    if not isLink:
        os.chmod(place, stat.S_IMODE(entry['mode']))
    os.utime(place, ns=(entry['time'], entry['time']), **follow)


# Files whose name the destination has already

SHOWN = 500  # So many names go to the app. The rest is counted.
ASIDE = '.replaced'


def exists(handle, name):
    try:
        return os.stat(name, dir_fd=handle, follow_symlinks=False)
    except FileNotFoundError:
        return None


def equal(source, dest, name, one, two):
    """The same content in both places. Owner and rights do not count, because the file that is there keeps its own."""
    if stat.S_IFMT(one.st_mode) != stat.S_IFMT(two.st_mode) or one.st_size != two.st_size:
        return False
    if stat.S_ISLNK(one.st_mode):
        return os.readlink(name, dir_fd=source) == os.readlink(name, dir_fd=dest)
    if not stat.S_ISREG(one.st_mode):
        return one.st_rdev == two.st_rdev
    flags = os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK
    with open(os.open(name, flags, dir_fd=source), 'rb') as give, open(os.open(name, flags, dir_fd=dest), 'rb') as get:
        while part := give.read(BLOCK):
            beat()
            if part != get.read(len(part)):
                return False
        return not get.read(1)


def meet(source, dest, choice, path='', whole=True):
    """Every file whose place on the destination is taken, as (path, original, what is there, the same). Folders that both have are looked into."""
    for name in sorted(os.listdir(source)):
        report('names')
        inside = choice.wants(path + name, whole)
        there = None if inside is None else exists(dest, name)
        if not there or not path and name == 'lost+found' and (empty_lost(source) or empty_lost(dest)):
            continue
        info = os.stat(name, dir_fd=source, follow_symlinks=False)
        if stat.S_ISDIR(info.st_mode) and stat.S_ISDIR(there.st_mode):
            with below(source, name) as one, below(dest, name) as two:
                yield from meet(one, two, choice, path + name + '/', inside)
            continue
        try:
            same = equal(source, dest, name, info, there)
        except OSError as error:
            if error.errno not in UNREADABLE:
                raise
            same = False
        yield path + name, info, there, same


def clashes(source, dest, folder='', picks=None):
    """The files that need a decision before a copy, with both sides. What is the same in both places is only counted."""
    path, choice = '/'.join(steps(inner(folder))), Choice(picks, folder)
    found, more, same = [], 0, 0
    with mounted_at(source, False) as left, mounted_at(dest, False) as right:
        if path and not os.path.lexists(right/path):
            return dict(names=[], more=0, same=0)
        with below(left, choice.base) as give, below(right, path) as into:
            for name, info, there, alike in meet(give, into, choice, '', choice.whole):
                if alike:
                    same += 1
                elif len(found) < SHOWN:
                    found.append(dict(path=shown(name), new=about(info), old=about(there)))
                else:
                    more += 1
    return dict(names=found, more=more, same=same)


def about(info):
    return dict(kind=kind_of(info), size=info.st_size, time=int(info.st_mtime))


def kind_of(info):
    return 'folder' if stat.S_ISDIR(info.st_mode) else 'file' if stat.S_ISREG(info.st_mode) else 'link' if stat.S_ISLNK(info.st_mode) else 'other'


def plan_names(give, into, choice, names, answers, plan):
    """Decide once what happens with every name that is taken, and write it down. After a stop the same decisions count."""
    decided, same = {}, 0
    answers = {inner(path): answer for path, answer in answers.items()}
    for path, _, _, alike in meet(give, into, choice, '', choice.whole):
        answer = 'skip' if alike else answers.get(path, names)
        require(answer in ('both', 'skip', 'replace'), 'conflict', f'The destination already contains {path}. Choose a new folder. Nothing is replaced.')
        if answer == 'skip':
            choice.leave.add(path)
        else:
            decided[path] = answer
        same += alike
    stamp = read_plan(plan).get('stamp') or time.strftime('%Y-%m-%d %H.%M.%S')
    write_plan(plan, dict(stamp=stamp, decided=decided, same=same, skipped=len(choice.leave) - same))


def write_plan(plan, value):
    with open(os.open(plan, os.O_WRONLY | os.O_CREAT | os.O_TRUNC | os.O_NOFOLLOW, 0o600), 'w') as file:
        json.dump(value, file)
        file.flush()
        os.fsync(file.fileno())


def read_plan(plan):
    try:
        with open(os.open(plan, os.O_RDONLY | os.O_NOFOLLOW)) as file:
            return json.load(file)
    except (OSError, ValueError):
        return {}


def said_of(plan):
    """What the app tells about the names and about files that could not be read."""
    plan = read_plan(plan)
    decided, unread = plan.get('decided', {}), plan.get('unread', [])
    both, replaced = ([shown(path) for path, answer in decided.items() if answer == wanted] for wanted in ('both', 'replace'))
    return dict(same=plan.get('same', 0), skipped=plan.get('skipped', 0), both=both[:SHOWN], bothCount=len(both), replaced=replaced[:SHOWN], replacedCount=len(replaced),
                aside=f'{ASIDE}/{plan["stamp"]}' if replaced else None, stamp=plan.get('stamp') if both else None,
                unread=[shown(path) for path in unread[:SHOWN]], unreadCount=len(unread))


def dated(name, stamp, number):
    """report.pdf becomes report (2026-12-29 14.05.00).pdf."""
    stem, end = os.path.splitext(name)
    mark = f' ({stamp})' if number < 2 else f' ({stamp} {number})'
    while len(os.fsencode(stem + mark + end)) > 255 and stem:
        stem = stem[:-1]
    return stem + mark + end


def settle_in(give, into, path, plan, right, folder):
    """Move finished files to their place. A file that appeared there in the meantime stays, and the copy stops with a conflict."""
    for item in sorted(os.listdir(give)):
        old, new = Path(f'/proc/self/fd/{give}/{item}'), Path(f'/proc/self/fd/{into}/{item}')
        info, there = os.stat(item, dir_fd=give, follow_symlinks=False), exists(into, item)
        if there and not path and item == 'lost+found' and not os.listdir(new):
            new.rmdir()
            there = None
        answer = plan['decided'].get(path + item) if plan and there else None
        if there and plan and not answer and stat.S_ISDIR(info.st_mode) and stat.S_ISDIR(there.st_mode):
            with below(give, item) as one, below(into, item) as two:
                settle_in(one, two, path + item + '/', plan, right, folder)
            os.rmdir(item, dir_fd=give)
            continue
        if answer == 'replace':
            way = [ASIDE, plan['stamp'], *steps(folder), *path.split('/')[:-1]]
            make_way(right, way)
            with below(right, '/'.join(way)) as aside:
                rename(new, Path(f'/proc/self/fd/{aside}/{item}'))
        elif answer == 'both':
            number = 1
            while exists(into, dated(item, plan['stamp'], number)):
                number += 1
            new = new.with_name(dated(item, plan['stamp'], number))
        elif there:
            raise Refusal('conflict', f'The destination already contains {path + item}.')
        rename(old, new)


def make_way(right, way):
    """Folders that are missing look like the one above them."""
    here = right
    for part in way:
        if not exists_at(here/part):
            info = here.stat()
            (here/part).mkdir(mode=0o700)
            os.chown(here/part, info.st_uid, info.st_gid)
            os.chmod(here/part, stat.S_IMODE(info.st_mode))
        here = here/part
        require(stat.S_ISDIR(here.lstat().st_mode), 'path', f'{part} is no folder on the destination.')


def exists_at(place):
    return os.path.lexists(place)


def finish_as(parent, place):
    """A new folder for chosen files belongs to the one who owns the folder above it."""
    info = parent.stat()
    os.chown(place, info.st_uid, info.st_gid)
    os.chmod(place, stat.S_IMODE(info.st_mode))


def close(source, dest, folder=''):
    """The app has written down the end of a copy. Nothing of this program stays on the disk. The answer is the time in Linux, because what is written later counts as a change."""
    with mounted_at(dest, True) as right:
        target = right/inner(folder)
        if folder and note(target).get('source') == source['image']:
            os.removexattr(target, NOTE, follow_symlinks=False)
        ready = right/(staging(source['image'], folder) + '.done')
        if note(ready).get('moved'):
            ready.rmdir()
        (right/(staging(source['image'], folder) + '.plan')).unlink(missing_ok=True)
        flush(right)
    return dict(time=int(time.time()) + 1)


def parts(disk):
    """The interrupted copies on a disk, also when it is not connected."""
    with mounted_at(disk, False) as folder:
        return dict(parts=unfinished(folder))


def empty(disk):
    """Nothing at all is on the disk. Files that a repair put into lost+found count too."""
    with mounted_at(disk, False) as folder:
        return dict(empty=all(name == 'lost+found' and not os.listdir(folder/name) for name in os.listdir(folder)))


def alone(handle):
    """Two copies to the same disk at the same time could use the same unfinished folder."""
    try:
        fcntl.flock(handle, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except BlockingIOError:
        raise Refusal('busy', 'Another copy to this disk is still running.') from None


def ours(place):
    """A folder with the name of an unfinished copy is used only if this program made it."""
    if os.path.lexists(place):
        info, note = place.lstat(), None
        with contextlib.suppress(OSError):
            note = os.getxattr(place, NOTE, follow_symlinks=False)
        require(stat.S_ISDIR(info.st_mode) and info.st_uid == os.geteuid() and (note or not os.listdir(place)), 'conflict',
                f'The destination contains {place.name}, which another program made. Rename or delete it first.')


def rename(old, new):
    """Move without ever replacing something that appeared in the meantime."""
    import ctypes
    calls = ctypes.CDLL(None, use_errno=True)
    if calls.renameat2(-100, os.fsencode(old), -100, os.fsencode(new), 1):  # AT_FDCWD and RENAME_NOREPLACE
        code = ctypes.get_errno()
        require(code != errno.EEXIST, 'conflict', f'The destination already contains {new.name}.')
        raise OSError(code, os.strerror(code))


@contextlib.contextmanager
def opened(folder):
    handle = os.open(folder, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    try:
        yield handle
    finally:
        os.close(handle)


@contextlib.contextmanager
def below(root, path):
    """A folder inside a disk. No part of the way may be a link, because that could lead out of it. root is a path or an open folder."""
    flags = os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW
    handle = os.dup(root) if isinstance(root, int) else os.open(root, flags)
    try:
        for part in steps(path):
            try:
                inside = os.open(part, flags, dir_fd=handle)
            except OSError as error:
                if error.errno in UNREADABLE:
                    raise
                raise Refusal('gone' if error.errno == errno.ENOENT else 'path', f'{path} is no folder on this disk.') from None
            os.close(handle)
            handle = inside
        yield handle
    finally:
        os.close(handle)


def still_there(give, choice):
    """What was chosen can be deleted before the work begins. Without it the work would end well and hide that."""
    for pick in choice.picks:
        with below(give, os.path.dirname(pick)) as handle:
            require(exists(handle, os.path.basename(pick)), 'gone', f'{shown(pick)} is not on the disk any more.')


def taken(right, name):
    """Nothing is ever replaced. Only the empty lost+found folder of a new disk does not count."""
    return os.path.lexists(right/name) and not (name == 'lost+found' and not any((right/name).iterdir()))


def check_target(give, right, folder):
    skip = {'lost+found'} if empty_lost(give) else ()
    found = next((name for name in ([folder] if folder else sorted(os.listdir(give))) if name not in skip and taken(right, name)), None)
    require(not found, 'conflict', f'The destination already contains {found}. Choose a new folder. Nothing is replaced.')


def check_space(right, needed, room):
    space = os.statvfs(right)
    space = space.f_bfree * space.f_frsize
    require(space >= needed + (16 << 20), 'space', f'The copy needs {size_text(needed)}, but the destination disk has {size_text(space)} free.')
    require(not room or room >= needed + (64 << 20), 'hostspace', f'The copy needs {size_text(needed)}, but the Windows drive with the '
            f'destination file has {size_text(room)} free.')


def copy(give, place, total, choice=None, rescue=False):
    """Copy, then compare everything until a whole round finds no difference."""
    with opened(place) as into:
        Mirror(give, into, 'files', total, False, choice, rescue).run()
        for _ in range(3):
            flush(place)
            result = Mirror(give, into, 'compare', total, True, choice, rescue).run()
            if not result.changed:
                return result.files, result.bytes, sorted(result.unread)
    raise Refusal('changing', f'Programs keep changing files on the source, such as {" and ".join(result.names)}. Close them and start the '
                  'copy again. It continues from here.')


def finish_root(give, place):
    """The new folder looks like the top folder of the source."""
    with opened(place) as handle:
        dress(give, handle)


def dress(give, handle):
    info = os.fstat(give)
    os.fchown(handle, info.st_uid, info.st_gid)
    os.fchmod(handle, stat.S_IMODE(info.st_mode))
    wanted = extras(give, '.')
    for key in extras(handle, '.').keys() - wanted.keys():
        os.removexattr(handle, key)
    for key, value in wanted.items():
        os.setxattr(handle, key, value)
    os.utime(handle, ns=(info.st_atime_ns, info.st_mtime_ns))


def drop(source, dest, folder=''):
    """Remove an interrupted copy. Files that already have their final place stay, and the answer says so. Only the notes of the copy tell it, so they are read first."""
    with mounted_at(dest, True) as right:
        with opened(right) as root:
            alone(root)
            found, name = False, staging(source['image'], folder)
            stays = bool(note(right/(name + '.done'))) or bool(folder) and note(right/inner(folder)).get('source') == source['image']
            for end in ('', '.done', '.plan'):
                with contextlib.suppress(FileNotFoundError):
                    remove(root, name + end)
                    found = True
    return dict(partial=found, stays=stays)


# Check, repair, grow and trim

def guard(disk):
    """The protection against writing to a damaged disk, for a disk that nothing mounts. Connecting does it too."""
    _, device, _ = find(disk, False)
    return dict(notes=protect(device) if free(device) else [])


def check(device, action='-fn', stage='check', stop=True):
    tools('e2fsck')
    # Only -fn leaves the disk as it is. Everything else writes, so it is never stopped.
    code, _ = work('e2fsck', action, '-C', '{}', device, stage=stage, stop=stop and action == '-fn')
    return code


def worker(device):
    """The program that still changes this device, after the app that started it has ended."""
    for place in Path('/proc').glob('[0-9]*/cmdline'):
        with contextlib.suppress(OSError):
            command = place.read_bytes().split(b'\0')
            if device.encode() in command and os.path.basename(command[0]) in (b'e2fsck', b'resize2fs', b'tune2fs'):
                return os.fsdecode(os.path.basename(command[0]))


def settle(image):
    """A repair goes on when the app ends. It ends by itself, so the next one waits for it."""
    found = attached(image)
    while found and worker('/dev/' + found[0]):
        report('wait', often=0)
        time.sleep(1)


def healthy(device, stage='check', stop=True):
    code = check(device, stage=stage, stop=stop)
    require(not code & 4, 'unhealthy', 'The filesystem has errors. Nothing was changed. Repair the disk first.')
    require(not code, 'check', f'The filesystem check did not finish (e2fsck code {code}). Nothing was changed.')
    require(not superblock(device)['errors'], 'unhealthy', 'Linux found errors on this disk while it was used. Nothing was changed. Repair the disk first.')


def sizes(device, capacity):
    code, output = work('dumpe2fs', '-h', device)
    require(not code, 'measure', 'Linux could not read the size of the filesystem.')
    block, total, unused, reserved = (int(re.search(rb'(?m)^' + key + rb':\s+(\d+)\s*$', output)[1])
                                      for key in (b'Block size', b'Block count', b'Free blocks', b'Reserved block count'))
    require(0 < total * block <= capacity, 'measure', 'The filesystem is larger than its disk.')
    return dict(total=total * block, free=unused * block, available=max(0, unused - reserved) * block)


def examine(disk, device):
    """A check that only reads and tells what it found. Damage is an answer here and no refusal."""
    code, output = work('e2fsck', '-fn', '-C', '{}', device, stage='check')
    require(not code & ~4, 'check', f'The filesystem check did not finish (e2fsck code {code}). Nothing was changed.')
    noted, text = superblock(device)['errors'], output.decode(errors='replace')
    answer = dict(total=0, free=0, available=0)
    with contextlib.suppress(Refusal):  # On a damaged disk even the size may be unreadable.
        answer = sizes(device, disk['capacity'])
    # Without a right to change anything e2fsck answers each of its questions with no.
    return dict(answer, outcome='damaged' if code or noted else 'healthy', faults=len(re.findall(r'(?m)\? no$', text)), noted=noted,
                files=touched(device, text) if code else [], report=text[:60000] if code or noted else '')


def touched(device, text):
    """The files that a report means. It names only their numbers."""
    numbers = list(dict.fromkeys(number for number in re.findall(r'[Ii]node (\d+)', text) if int(number) > 11))[:60]
    if not numbers or absent('debugfs'):
        return []
    result = run('debugfs', '-R', 'ncheck ' + ' '.join(numbers), device, timeout=120)
    return [shown(line.split(b'\t', 1)[1].decode(errors='surrogateescape').lstrip('/')) for line in result.stdout.splitlines() if re.match(rb'\d+\t', line)][:SHOWN]


def maintain(disk, action, planned=''):
    """health and examine only read. The other actions check before and after their change. planned names what follows a health check,
    so a missing tool is found before Windows changes the file."""
    tools('e2fsck', 'dumpe2fs', *(['resize2fs'] if 'expand' in (action, planned) else ['fstrim'] if 'compact' in (action, planned) else []))
    settle(identifier(disk['image']))
    _, device, _ = find(disk)
    if action == 'examine':
        answer = examine(disk, device)
        find(disk)
        return answer
    outcome = 'checked'
    if action == 'repair':
        code = check(device)
        require(code in (0, 4), 'check', f'The filesystem check did not finish (e2fsck code {code}). Nothing was changed.')
        outcome = 'clean'
        if code or superblock(device)['errors']:
            # Preen mode corrects only errors that need no decision.
            code = check(device, '-fp', 'repair')
            require(code in (0, 1), 'manual', 'This damage needs a decision at the Linux command line. Safe corrections were made. '
                    'Use the backup if the files matter.')
            outcome = 'repaired'
    else:
        healthy(device)
    if action == 'expand':
        require(sizes(device, disk['capacity'])['total'] < disk['capacity'], 'growth', 'The filesystem already uses the whole disk.')
        # resize2fs wants a check that was written down just before.
        require(check(device, '-fp', 'check') in (0, 1), 'growth', 'The filesystem could not be prepared. It keeps its size.')
        report('grow', often=0)
        code, _ = work('resize2fs', device, stop=False)
        require(not code, 'growth', 'Linux could not grow the filesystem. The larger VHDX file is still valid. Check the disk, then try again.')
        outcome = 'expanded'
    elif action == 'compact':
        with mounted_at(disk, True) as folder:
            report('trim', often=0)
            code, output = work('fstrim', str(folder))
            require(not code or b'not supported' in output, 'trim', 'Linux could not mark the unused space.')
            outcome = 'unsupported' if code else 'trimmed'
    if action != 'health' and outcome != 'clean':
        healthy(device, 'verify', stop=False)
    find(disk)
    found = sizes(device, disk['capacity'])
    require(action != 'expand' or found['total'] > disk['capacity'] - (128 << 20), 'growth', 'The filesystem did not grow to the whole disk.')
    return dict(found, outcome=outcome)


def renew(disk, uuid):
    """Give a new copy its own filesystem UUID."""
    tools('e2fsck', 'tune2fs')
    _, device, _ = find(disk)
    if disk['uuid'] != identifier(uuid):
        healthy(device)
        require(check(device, '-fp', 'identity') in (0, 1), 'check', 'The copy could not be prepared.')
        code, _ = work('tune2fs', '-U', uuid, device, stop=False)
        require(not code, 'uuid', 'Linux could not give the copy its own UUID.')
    healthy(device, 'compare')
    find(dict(disk, uuid=uuid))
    return {}


# A disk whose files belong to another account

# The right of one account more, beside the rights that are there. Owner, group and everybody else keep theirs. Two notes make it possible to take it
# back: one on the top folder with the account, and one on each file with the rights that it had before.
GIVEN, BEFORE, RIGHTS = 'trusted.wsl-disk-given', 'trusted.wsl-disk-before', 'system.posix_acl_access'
OWNER, PERSON, TEAM, OTHERS_TEAM, MOST, REST, NOBODY = 1, 2, 4, 8, 16, 32, 0xffffffff


def attribute(path, name):
    try:
        return os.getxattr(path, name, follow_symlinks=False)
    except OSError as error:
        if error.errno in (errno.ENODATA, errno.EOPNOTSUPP):
            return b''
        raise


def rights_of(data, mode):
    """Every right as tag and number with its bits. Without a list of its own the three groups of the mode are all there is."""
    if not data:
        return {(OWNER, NOBODY): mode >> 6 & 7, (TEAM, NOBODY): mode >> 3 & 7, (REST, NOBODY): mode & 7}
    require(struct.unpack_from('<I', data)[0] == 2 and len(data) % 8 == 4, 'rights')
    return {(tag, number): bits for tag, bits, number in struct.iter_unpack('<HHI', data[4:])}


def packed(rights):
    return struct.pack('<I', 2) + b''.join(struct.pack('<HHI', tag, bits, number) for (tag, number), bits in sorted(rights.items()))


def with_right(rights, person, bits):
    """One person more. What the others could not do because of the limit of the list they cannot do afterwards either."""
    most = rights.get((MOST, NOBODY), 7)
    new = {key: value & most if key[0] in (PERSON, TEAM, OTHERS_TEAM) else value for key, value in rights.items()}
    new[PERSON, person] = new.get((PERSON, person), 0) | bits
    new[MOST, NOBODY] = 0
    for key, value in new.items():
        if key[0] in (PERSON, TEAM, OTHERS_TEAM):
            new[MOST, NOBODY] |= value
    return new


def without_right(rights, person):
    left = {key: value for key, value in rights.items() if key != (PERSON, person)}
    if not any(key[0] in (PERSON, OTHERS_TEAM) for key in left):
        # Nobody else has a right of their own, so the three groups of the mode say everything again.
        left[TEAM, NOBODY] &= left.pop((MOST, NOBODY), 7)
    return left


def give_right(path, info, person):
    """Returns whether something changed."""
    want = 7 if stat.S_ISDIR(info.st_mode) or info.st_mode & 0o111 else 6
    now = attribute(path, RIGHTS)
    rights = rights_of(now, info.st_mode)
    most = rights.get((MOST, NOBODY), 7)
    if info.st_uid == person or rights.get((PERSON, person), 0) & most & want == want:
        return False
    if (PERSON, person) not in rights and all(rights[key] & want == want for key in ((TEAM, NOBODY), (REST, NOBODY))) and most & want == want:
        return False  # Everybody may use it already.
    if not attribute(path, BEFORE):
        os.setxattr(path, BEFORE, struct.pack('<II', person, info.st_mode) + now, follow_symlinks=False)
    os.setxattr(path, RIGHTS, packed(with_right(rights, person, want)), follow_symlinks=False)
    return True


def take_right(path, info):
    """Exactly as it was before, or only without this person when somebody has changed the rights since."""
    note = attribute(path, BEFORE)
    if not note:
        return False
    person, mode = struct.unpack_from('<II', note)
    earlier = rights_of(note[8:], mode)
    want = 7 if stat.S_ISDIR(mode) or mode & 0o111 else 6
    now = rights_of(attribute(path, RIGHTS), info.st_mode)
    os.setxattr(path, RIGHTS, packed(earlier if now == with_right(earlier, person, want) else without_right(now, person)), follow_symlinks=False)
    os.removexattr(path, BEFORE, follow_symlinks=False)
    return True


def everything(root, change, stage):
    """Calls change for every file and folder of this filesystem. Returns how many changed and how many refused."""
    size, device = os.fstatvfs(root), os.fstat(root).st_dev
    total, done, changed, left = size.f_files - size.f_ffree, 0, 0, 0

    def one(path, info):
        nonlocal done, changed, left
        done += 1
        report(stage, done, total)
        try:
            changed += change(path, info)
        except PermissionError:
            left += 1  # A file that Linux protects from every change.

    for _, folders, files, handle in os.fwalk('.', dir_fd=root, follow_symlinks=False):
        for name in files:
            info = os.stat(name, dir_fd=handle, follow_symlinks=False)
            if stat.S_ISREG(info.st_mode) and info.st_dev == device:
                one(f'/proc/self/fd/{handle}/{name}', info)
        info = os.fstat(handle)
        if info.st_dev != device:
            folders.clear()
            continue
        one(f'/proc/self/fd/{handle}/.', info)
    return dict(changed=changed, left=left)


def given(folder):
    """The account that got the right, or None."""
    with contextlib.suppress(OSError, ValueError):
        return int(attribute(folder, GIVEN)) or None


def share(disk, on):
    """Lets the default account read and change every file, or takes that back. A stop leaves a part, and the same call goes on."""
    with mounted_at(disk, True) as folder:
        root = os.open(folder, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
        try:
            if on:
                before = given(folder)
                require(before in (None, USER.pw_uid), 'rights', 'Another account got this right. Take that back first.')
                os.setxattr(folder, GIVEN, str(USER.pw_uid).encode())
                return everything(root, lambda path, info: give_right(path, info, USER.pw_uid), 'give')
            answer = everything(root, take_right, 'ungive')
            if attribute(folder, GIVEN):
                os.removexattr(folder, GIVEN)
            return answer
        finally:
            os.close(root)


# Looking into a disk, and files that leave it for Windows

LISTED = 20000


def listing(disk, path=''):
    """What is in one folder. The person who runs WSL is root there too, so nothing is hidden from them."""
    found = []
    with mounted_at(disk, False) as root, below(root, inner(path)) as handle:
        names = sorted(os.listdir(handle))
        for name in names[:LISTED]:
            if not path and name == 'lost+found' and empty_lost(handle):
                continue
            item = dict(name=shown(name), kind='unread', size=0, time=0)
            with contextlib.suppress(OSError):
                info = os.stat(name, dir_fd=handle, follow_symlinks=False)
                item.update(about(info), kind=kind_of(info))
                if item['kind'] == 'link':
                    item['target'] = shown(os.readlink(name, dir_fd=handle))
            found.append(item)
    return dict(entries=found, limited=len(names) > LISTED)


def count(disk, picks=None):
    """How many files are meant and how much they hold."""
    with mounted_at(disk, False) as root, opened(root) as handle:
        choice = Choice(picks)
        files, size = measure(handle, set(), choice, '', choice.whole)
    return dict(files=files, bytes=size)


def take(disk, picks=None):
    """Send files one after the other, each with its folder, its content and its sum. What Windows cannot hold is named instead, and so is what the disk cannot give back."""
    choice = Choice(picks, 'windows')
    sent = dict(files=0, bytes=0)

    def leave(path, why):
        say(dict(left=shown(path), why=why))

    def walk(handle, path, whole):
        for name in sorted(os.listdir(handle)):
            beat()
            inside, where = choice.wants(path + name, whole), path + name
            if inside is None or not choice.base and where == 'lost+found' and empty_lost(handle):
                continue
            try:
                info = os.stat(name, dir_fd=handle, follow_symlinks=False)
                kind = kind_of(info)
                if kind == 'folder':
                    say(dict(folder=shown(where), time=int(info.st_mtime)))
                    with below(handle, name) as into:
                        walk(into, where + '/', inside)
                elif kind == 'file':
                    with open(os.open(name, os.O_RDONLY | os.O_NONBLOCK | os.O_NOFOLLOW, dir_fd=handle), 'rb', 0) as file:
                        info, digest = os.fstat(file.fileno()), hashlib.sha256()
                        say(dict(file=shown(where), size=info.st_size, time=int(info.st_mtime)))
                        while part := file.read(393216):
                            beat()
                            digest.update(part)
                            sent['bytes'] += len(part)
                            say(dict(data=base64.b64encode(part).decode(), stage='files', done=min(sent['bytes'], total), total=total))
                    say(dict(end=shown(where), sha256=digest.hexdigest()))
                    sent['files'] += 1
                else:
                    leave(where, kind)
            except OSError as error:
                require(error.errno in UNREADABLE or error.errno in (errno.ENOENT, errno.ELOOP, errno.ENXIO), 'read', f'Linux could not read {where}: {error.strerror}')
                leave(where, 'unread' if error.errno in UNREADABLE else 'gone')

    with mounted_at(disk, False) as root, below(root, choice.base) as start:
        still_there(start, choice)
        total = apparent(start, choice, '', choice.whole)
        report('files', 0, total, often=0)
        walk(start, '', choice.whole)
    return sent


def apparent(handle, choice, path, whole):
    """The bytes that the files have on Windows. A hole in a file is no hole there."""
    size = 0
    for name in os.listdir(handle):
        beat()
        inside = choice.wants(path + name, whole)
        with contextlib.suppress(OSError):
            info = None if inside is None else os.stat(name, dir_fd=handle, follow_symlinks=False)
            if info and stat.S_ISDIR(info.st_mode):
                with below(handle, name) as into:
                    size += apparent(into, choice, path + name + '/', inside)
            elif info and stat.S_ISREG(info.st_mode):
                size += info.st_size
    return size


# What changed

def changed_since(handle, moment):
    """The files that were written, renamed or given another owner after a moment. A deleted file is not seen, only that its folder changed."""
    found, counts = [], dict(files=0, folders=0)

    def walk(handle, path):
        for name in sorted(os.listdir(handle)):
            beat()
            info = exists(handle, name)
            if not info or not path and name == 'lost+found' and empty_lost(handle):
                continue
            is_folder = stat.S_ISDIR(info.st_mode)
            if info.st_ctime > moment:
                counts['folders' if is_folder else 'files'] += 1
                if not is_folder and len(found) < SHOWN:
                    found.append(shown(path + name))
            if is_folder:
                with below(handle, name) as inside:
                    walk(inside, path + name + '/')

    walk(handle, '')
    return dict(counts, names=found)


def since(disk, moment):
    with mounted_at(disk, False) as root, opened(root) as handle:
        return changed_since(handle, moment)


def trial(image):
    """Read and write as the default account, where the disk is now. The file for it is removed at once."""
    disk = attached(identifier(image))
    row = next((row for row in rows(told(PROC/'1/mountinfo')) if disk and row[:2] == (disk[1], '/')), None)
    require(row, 'missing', 'The disk is not connected.')
    folder, device = row[2], raw(disk[1])

    def reason(error):
        return {errno.EACCES: 'rights', errno.EPERM: 'rights', errno.EROFS: 'readonly', errno.ENOSPC: 'full', errno.EDQUOT: 'full'}.get(error.errno, 'disk')

    def attempt(out):
        answer = dict(read='', write='')
        try:
            require(os.stat(folder).st_dev == device, 'identity')
            os.listdir(folder)
        except OSError as error:
            answer['read'] = reason(error)
        name, data = f'{folder}/.wsl-disk-trial-{os.getpid()}-{os.urandom(4).hex()}', os.urandom(4096)
        try:
            handle = os.open(name, os.O_RDWR | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600)
            try:
                os.write(handle, data)
                os.fsync(handle)
                os.posix_fadvise(handle, 0, 0, os.POSIX_FADV_DONTNEED)
                if os.pread(handle, 4096, 0) != data:
                    answer['write'] = 'disk'
            finally:
                os.close(handle)
                os.unlink(name)
        except OSError as error:
            answer['write'] = reason(error)
        out.write(json.dumps(answer).encode())

    answer = json.loads(b''.join(as_user(USER, attempt)))
    owner = os.stat(folder).st_uid
    with contextlib.suppress(KeyError):
        owner = pwd.getpwuid(owner).pw_name
    return dict(answer, account=USER.pw_name, owner=str(owner), folder=folder)


# Requests

def wait_for(image, seconds=15):
    """The disk appears a moment after WSL attached it."""
    limit = time.monotonic() + seconds
    while not attached(image):
        require(time.monotonic() < limit, 'missing', 'WSL attached the disk, but Linux does not show it. Restart WSL and try again.')
        time.sleep(0.1)


def disk(args, wait=None, images=()):
    """One request to wsl-disk.py, which the scripts use too, and the state after it."""
    if wait:
        wait_for(identifier(wait))
    answer = main(*map(str, args))
    try:
        return dict(answer, now=look(images))
    except (Refusal, OSError, ValueError, subprocess.TimeoutExpired):
        return answer  # The change is done. The app asks for the state again.


def write_out(image):
    """Write out what Linux still holds in memory for a connected disk. After a large copy this can take minutes."""
    disk = attached(identifier(image))
    for view, row in mounted(disk[1])[:1] if disk else []:
        code, output = work('nsenter', '--mount=' + str(view.path), 'sync', '-f', '--', row[2], stop=False)
        return dict(notes=unwritten(subprocess.CompletedProcess((), code, stderr=output), row[2]))
    return {}


def ready(image):
    """Nothing in this distribution or another one uses the disk, so Windows can detach it."""
    found = attached(identifier(image))
    require(not found or free('/dev/' + found[0]), 'busy', 'The disk is still in use.')
    return {}


GONE = errno.EIO, errno.ENXIO, errno.ENODEV, errno.ENOMEDIUM


def answers(device, size):
    """What the disk gives back at places far apart where ext4 keeps its headers: data, zeros or the number of an error. It is read past the memory of Linux."""
    page, found = mmap.mmap(-1, 4096), []
    for place in (0, *(group << 27 for group in (1, 3, 5, 7, 9)), size // 2 // 4096 * 4096, size - 4096):
        if not 0 <= place <= size - 4096:
            continue
        try:
            handle = os.open(device, os.O_RDONLY | os.O_DIRECT | os.O_CLOEXEC)
            try:
                found.append('data' if os.preadv(handle, [page], place) and any(page[:]) else 'zeros')
            finally:
                os.close(handle)
        except OSError as error:
            found.append(error.errno)
        if found[-1] == 'data':
            break  # Something is there, and nothing else can change that.
    return found


def reach(image, seconds=6):
    """Whether anything is behind a disk that Linux shows. After the drive of its file went away, Linux keeps the disk until WSL lets go of it.

    Zeros prove nothing, because a part that was never written has no place in the file. Reading can also hang, so it gets its own thread and a limit."""
    seen = [found for found in devices() if found[3] == identifier(image)]
    if not seen:
        return dict(state='detached')
    told = {}
    for name, _, _, _, size in seen:
        threading.Thread(target=lambda name=name, size=size: told.update({name: answers('/dev/' + name, size)}), daemon=True).start()
    limit = time.monotonic() + seconds
    while len(told) < len(seen) and not any('data' in found for found in told.values()) and time.monotonic() < limit:
        time.sleep(0.01)
    if any('data' in found for found in told.values()):
        return dict(state='attached')
    gone = len(seen) == 1 and told and all(found[0] in GONE and all(end in GONE or end == 'zeros' for end in found) for found in told.values())
    return dict(state='cut-off' if gone else 'unclear')


def kept_by(image):
    """What keeps the disk from leaving now."""
    disk = attached(identifier(image))
    found = holders(disk[1], mounted(disk[1])) if disk else []
    for item in found:
        if item['kind'] == 'podman':
            with contextlib.suppress(OSError):  # It ended meanwhile, and the next look no longer shows it.
                item['account'] = runs_as(PROC/str(item['id']))
    return dict(programs=found)


def end(image, programs, force=False, seconds=10):
    """Ask programs of the disk to end, and say which ones still run. Only what still holds the disk is touched, never another program with the same number."""
    wanted = {(item['id'], item['start']) for item in programs if item['id'] > 1}
    for item in kept_by(image)['programs']:
        if (item['id'], item['start']) not in wanted or item['kind'] == 'podman':
            continue  # Containers may run in the helper of Podman.
        with contextlib.suppress(ProcessLookupError):
            handle = os.pidfd_open(item['id'])
            try:
                if begun(PROC/str(item['id']))[1] == item['start']:
                    # A shell with a terminal does not listen to the usual request. It leaves when its terminal goes.
                    signal.pidfd_send_signal(handle, signal.SIGKILL if force else signal.SIGHUP if item['kind'] == 'terminal' else signal.SIGTERM)
            finally:
                os.close(handle)
    until = time.monotonic() + seconds
    while True:
        left = [item for item in kept_by(image)['programs'] if (item['id'], item['start']) in wanted]
        if not left or time.monotonic() > until:
            return dict(programs=left)
        beat()
        time.sleep(0.2)


def end_podman(image, program, seconds=120):
    """Let Podman stop its containers and then its helper, which keeps the disk. Only while it is what the person saw: this helper, with these containers.

    Answers with the helper as it is afterwards, or with none, and with what Podman said."""
    def now():
        return next((item for item in kept_by(image)['programs'] if item['kind'] == 'podman' and (item['id'], item['start']) == (program['id'], program['start'])), None)

    found = now()
    if not found or set(found['containers']) != set(program['containers']):
        return dict(program=found, said='')
    place = PROC/str(found['id'])
    person = pwd.getpwnam(found['account'])
    # Podman finds its containers through these. A person can have set them, so they come from the helper that this Podman itself started.
    own = dict(part.split('=', 1) for part in told(place/'environ').split('\0') if '=' in part)
    settings = {name: own[name] for name in ('XDG_RUNTIME_DIR', 'XDG_CONFIG_HOME', 'XDG_DATA_HOME', 'CONTAINERS_CONF', 'CONTAINERS_STORAGE_CONF', 'TMPDIR') if name in own}
    with tempfile.TemporaryFile() as output:
        try:
            child = subprocess.Popen(['podman', 'system', 'migrate'], cwd='/', user=person.pw_uid, group=person.pw_gid, extra_groups=os.getgrouplist(person.pw_name, person.pw_gid),
                                     stdin=subprocess.DEVNULL, stdout=output, stderr=output, start_new_session=True,
                                     env=dict(settings, HOME=person.pw_dir, USER=person.pw_name, LOGNAME=person.pw_name, LC_ALL='C', PATH='/usr/local/bin:/usr/bin:/bin:/usr/local/sbin:/usr/sbin:/sbin'))
        except OSError as error:
            return dict(program=found, said=explain(error))
        until = time.monotonic() + seconds
        while child.poll() is None and time.monotonic() < until:
            beat(False)  # Half of the containers stopped is worse than all or none, so nothing breaks this off.
            time.sleep(0.2)
        if child.poll() is None:
            return dict(program=now(), said='Podman still stops its containers.')
        output.seek(0)
        said = output.read(4000).decode(errors='replace').strip()
    # The helper ends a moment after the command.
    until = time.monotonic() + 5
    while (left := now()) and time.monotonic() < until:
        time.sleep(0.2)
    return dict(program=left, said=said)


def missing():
    """The Linux programs that some operation needs and that are not installed."""
    return dict(names=absent('blkid', 'mount', 'umount', 'sync', 'e2fsck', 'dumpe2fs', 'mkfs.ext4', 'wipefs', 'resize2fs',
                             'fstrim', 'tune2fs'))


def let_go(image, seconds=20):
    """Linux lets go of a disk whose drive went away. What it had not written there is lost since then, and this loses nothing more.

    It asks once more right before, because a disk that can be read belongs to somebody. Another disk that is mounted below it would leave too, so that is a refusal."""
    state = reach(image)['state']
    if state == 'detached':
        return {}
    require(state == 'cut-off', 'cut-off' if state == 'unclear' else 'connected', 'Linux can still read this disk.')
    [(name, number, sequence, _, _)] = [found for found in devices() if found[3] == identifier(image)]
    places = mounted(number)
    for view, row in places:
        require(not any(other[0] != number and other[2].startswith(row[2].rstrip('/') + '/') for other in view.rows()), 'busy', f'Something else is mounted below {row[2]}.')
    for view, row in reversed(places):
        view.run('umount', '-i', '-l', '--', row[2])  # A copy that an account made for itself can refuse. Nothing is behind it any more either.
    require(not any(view.wsl for view, _ in mounted(number)), 'busy', 'Linux could not take the folder away.')
    device = BLOCKS/name
    require((device/'diskseq').read_text().strip() == sequence, 'identity')
    # Linux would first write out the cache of the disk, and wait 40 seconds for a drive that is not there. "temporary" changes only what Linux believes, and sends the disk nothing.
    for cache in (device/'device/scsi_disk').glob('*/cache_type'):
        with contextlib.suppress(OSError):
            cache.write_text('temporary write through')
    (device/'device/delete').write_text('1')
    limit = time.monotonic() + seconds
    while any(found[3] == identifier(image) for found in devices()):
        require(time.monotonic() < limit, 'timeout', 'Linux did not let go of the disk.')
        time.sleep(.1)
    return {}


REQUESTS = dict(let_go=let_go, look=look, missing=missing, disk=disk, reach=reach, wait=lambda image: wait_for(identifier(image)) or {}, ready=ready, guard=guard, holders=kept_by, end=end, podman=end_podman, flush=write_out,
                maintain=maintain, renew=renew, transfer=transfer, drop=drop, close=close, parts=parts, empty=empty, list=listing, count=count, take=take, clashes=clashes,
                since=since, trial=trial, refresh=refresh, meets=meets, receive=receive, share=share)


def serve():
    say(dict(uid=USER.pw_uid, login=USER.pw_name, boot=boot_id(), devices=[disk[3] for disk in devices() if disk[3]]))
    while not ENDED:
        if b'\n' not in INPUT:
            heard(None)
            continue
        line, _, rest = bytes(INPUT).partition(b'\n')
        INPUT[:] = rest
        if line == b'cancel':
            continue  # It arrived after the end of the work.
        try:
            request = json.loads(line)
            answer = dict(result=REQUESTS[request.pop('do')](**request))
        except Cancelled:
            answer = dict(error='cancelled', message='Cancelled.')
        except Refusal as error:
            answer = dict(error=error.code, message=error.message or 'Linux could not confirm which disk this is.')
        except subprocess.TimeoutExpired as error:
            answer = dict(error='timeout', message=f'Linux did not finish {error.cmd[0]} in time.')
        except (OSError, KeyError, ValueError, TypeError, IndexError, RecursionError) as error:
            answer = dict(error='linux', message=f'Linux reported a problem: {error}'[:300])
        finally:
            unlock()
        with contextlib.suppress(BrokenPipeError):  # The app has gone. Its closed input ends this loop.
            say(answer)
        drain()


if __name__ == '__main__' and sys.argv[1:2] == ['serve']:
    USER = account(int(sys.argv[2]))
    signal.signal(signal.SIGHUP, signal.SIG_IGN)  # The app has gone. The closed input says so too, and then the work stops at a safe point.
    sys.setrecursionlimit(4000)
    try:
        import resource
        resource.setrlimit(resource.RLIMIT_NOFILE, (resource.getrlimit(resource.RLIMIT_NOFILE)[1],) * 2)
    except (ImportError, ValueError, OSError):
        pass
    serve()
