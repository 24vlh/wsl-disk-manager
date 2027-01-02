"""Checks for the app's own Linux part. They need no root, no WSL and no real disk."""
import ast
import contextlib
import ctypes
import errno
import fcntl
import json
import os
import pwd
from pathlib import Path
import shutil
import signal
import stat
import subprocess
import sys
import tempfile
import threading
import time
from types import SimpleNamespace
import unittest
from unittest import mock

HERE = Path(__file__).resolve().parent
PARTS = [(HERE/name).read_bytes() for name in ('wsl-disk.py', 'disk-tasks.py')]
LOAD = ("f=__import__('sys').stdin.buffer;SOURCE=f.read(int(f.readline()));exec(compile(SOURCE,'wsl-disk.py','exec'));"
        "exec(compile(f.read(int(f.readline())),'disk-tasks.py','exec'))")
IMAGE, OTHER = '11111111-2222-4333-8444-555555555555', '21111111-2222-4333-8444-555555555555'


def fresh():
    """Both parts in one namespace, as the app runs them. Notes use a kind of attribute that needs no root."""
    space = {'__name__': 'checks'}
    for part in PARTS:
        exec(compile(part, 'linux', 'exec'), space)
    space.update(NOTE='user.wsl-disk-copy', heard=lambda wait: None, say=lambda value: None, SAID=[time.monotonic()])
    return space


def tree(root):
    """Everything about a folder that a copy must keep."""
    found, inodes = {}, {}
    for folder, folders, files in os.walk(os.fsencode(root)):
        for name in [b'.', *folders, *files]:
            path = os.path.join(folder, name)
            info = os.lstat(path)
            if name == b'.' and folder == os.fsencode(root):
                continue
            key = os.path.normpath(os.path.relpath(path, os.fsencode(root)))
            value = [info.st_mode, info.st_uid, info.st_gid, info.st_mtime_ns, info.st_rdev,
                     {name: os.getxattr(path, name, follow_symlinks=False) for name in os.listxattr(path, follow_symlinks=False)}]
            if stat.S_ISREG(info.st_mode):
                value += [Path(os.fsdecode(path)).read_bytes(), info.st_nlink, inodes.setdefault(info.st_ino, key)]
            elif stat.S_ISLNK(info.st_mode):
                value.append(os.readlink(path))
            found[key] = value
    return found


def soon(true):
    """Waits for what has to become true. A fixed time would be too short on a busy PC."""
    until = time.monotonic() + 60
    while not true():
        if time.monotonic() > until:
            raise AssertionError('It did not happen within a minute.')
        time.sleep(.02)


class Folders(unittest.TestCase):
    def setUp(self):
        self.space = fresh()
        base = tempfile.TemporaryDirectory()
        self.addCleanup(base.cleanup)
        self.left, self.right = Path(base.name)/'left', Path(base.name)/'right'
        for folder in (self.left, self.right):
            folder.mkdir()
            (folder/'lost+found').mkdir()

    def fill(self):
        left = self.left
        (left/'a/b/c').mkdir(parents=True)
        (left/'a/one').write_bytes(b'one' * 5000)
        (left/'a/empty').touch()
        (left/'a/b/run').write_text('#!/bin/sh\n')
        (left/'a/b/run').chmod(0o4751)
        os.link(left/'a/one', left/'a/b/same')
        os.link(left/'a/one', left/'z')
        os.symlink('../missing', left/'a/link')
        os.symlink('/etc', left/'folder-link')
        os.mkfifo(left/'pipe', 0o640)
        (left/os.fsdecode(b'bad\xff\nname')).write_text('odd name')
        with open(left/'sparse', 'wb') as file:
            file.seek(40 << 20)
            file.write(b'end')
            file.truncate(50 << 20)
        os.setxattr(left/'a/one', 'user.kept', b'value')
        os.setxattr(left/'a/b', 'user.kept', b'folder')
        for path, when in (('a/one', 1_111_111_111_123_456_789), ('a/link', 5), ('a/b/c', 77), ('a/b', 78), ('a', 79)):
            os.utime(left/path, ns=(when, when), follow_symlinks=False)
        (left/'a/b/c').chmod(0o555)

    def mirror(self, deep=False):
        with self.space['opened'](self.left) as a, self.space['opened'](self.right) as b:
            return self.space['Mirror'](a, b, 'files', 1 << 40, deep).run()

    def same(self, where=None):
        wanted = tree(self.left)
        del wanted[b'lost+found']
        found = tree(where or self.right)
        found.pop(b'lost+found', None)
        self.assertEqual(wanted.keys(), found.keys())
        for key in wanted:
            self.assertEqual(wanted[key], found[key], key)

    def disks(self):
        """Let transfer use the two folders as if they were mounted disks."""
        @contextlib.contextmanager
        def place(disk, write):
            yield self.left if disk['image'] == IMAGE else self.right
        self.space['mounted_at'] = place

    def transfer(self, folder='', **more):
        return self.space['transfer'](dict(image=IMAGE), dict(image=OTHER), folder, **more)

    def refused(self, code, action):
        with self.assertRaises(self.space['Refusal']) as caught:
            action()
        self.assertEqual(code, caught.exception.code)
        return caught.exception.message


class Copies(Folders):
    def test_everything_is_kept(self):
        self.fill()
        first = self.mirror()
        self.assertGreater(first.changed, 10)
        self.same()
        self.assertLess(os.stat(self.right/'sparse').st_blocks * 512, 1 << 20)
        self.assertEqual((0, 0), (self.mirror().changed, self.mirror(True).changed))

    def test_the_comparison_finds_and_corrects_every_difference(self):
        self.fill()
        self.mirror()
        there = self.right/'a/one'
        info = there.stat()
        with open(there, 'r+b') as file:
            file.seek(7000)
            file.write(b'!')
        os.utime(there, ns=(info.st_atime_ns, info.st_mtime_ns))
        self.assertEqual(0, self.mirror().changed)  # Same size and time. Only the comparison of the content sees it.
        self.assertEqual(['a/b/same'], self.mirror(True).names)
        self.same()
        (self.right/'extra/more').mkdir(parents=True)
        (self.right/'extra/more/file').touch()
        (self.right/'pipe').unlink()
        (self.right/'pipe').write_text('not a pipe')
        os.unlink(self.right/'z')
        shutil.copy2(self.right/'a/one', self.right/'z')
        os.removexattr(self.right/'a/b', 'user.kept')
        os.setxattr(self.right/'a', 'user.added', b'')
        (self.right/'a/b/run').chmod(0o777)
        with open(self.right/'sparse', 'r+b') as file:
            file.seek(10 << 20)
            file.write(b'where the original has a hole')
        self.assertTrue(self.mirror(True).changed)
        self.same()

    def test_a_name_that_is_no_longer_linked_becomes_its_own_file(self):
        (self.left/'one').write_text('one')
        os.link(self.left/'one', self.left/'two')
        self.mirror()
        os.unlink(self.left/'two')
        (self.left/'two').write_text('two')
        self.mirror()
        self.same()

    def test_an_interrupted_copy_continues(self):
        for number in range(20):
            (self.left/f'{number:02}').write_bytes(os.urandom(100_000))
        self.disks()
        steps, cancelled = [], self.space['Cancelled']

        def beat(stop=True):
            steps.append(1)
            if len(steps) == 60:
                raise cancelled
        with mock.patch.dict(self.space, beat=beat):
            with self.assertRaises(cancelled):
                self.transfer('new')
        partial = next(self.right.glob('.transfer-*'))
        before = {path.name: path.stat().st_ino for path in partial.iterdir()}
        self.assertTrue(3 < len(before) < 20, len(before))
        self.assertFalse((self.right/'new').exists())
        self.assertEqual([dict(source=IMAGE, folder='new')], self.space['unfinished'](self.right))
        self.assertLessEqual(dict(files=20, bytes=2_000_000, folder='new', earlier=None, unread=[], both=[]).items(), self.transfer('new').items())
        self.same(self.right/'new')
        self.assertEqual([], self.space['unfinished'](self.right))
        self.assertLessEqual(before.items(), {path.name: path.stat().st_ino for path in (self.right/'new').iterdir()}.items())

    def test_a_half_written_file_is_completed(self):
        data = os.urandom(9_000_000)
        (self.left/'big').write_bytes(data)
        (self.right/'big').write_bytes(data[:5_000_000] + bytes(4_000_000))
        self.mirror()
        self.same()

    def test_the_contents_of_a_disk_are_counted_by_linux_and_seen_as_empty(self):
        contents, device = self.space['contents'], os.stat(self.right).st_dev
        for name in os.listdir(self.right):
            self.assertEqual('lost+found', name)
        with mock.patch.object(os, 'fstatvfs', return_value=mock.Mock(f_files=1000, f_ffree=989)):
            self.assertEqual(dict(files=0, empty=True), contents(self.right, device))
        with mock.patch.object(os, 'fstatvfs', return_value=mock.Mock(f_files=1000, f_ffree=900)):
            (self.right/'lost+found').mkdir(exist_ok=True)
            (self.right/'lost+found/saved by a repair').write_text('text')
            self.assertEqual(dict(files=89, empty=False), contents(self.right, device))
            (self.right/'lost+found/saved by a repair').unlink()
            (self.right/'mine').touch()
            self.assertEqual(dict(files=89, empty=False), contents(self.right, device))
        self.assertEqual({}, contents(self.right, device + 1))  # Another disk is mounted over it.
        self.assertEqual({}, contents(self.right/'mine', device))
        # Newer tools give ext4 one more file of its own. It is none of the person's.
        image = self.right.parent/'features'
        for features, files in (0x103c, 88), (0x3c, 89):
            image.write_bytes(bytes(1024 + 92) + features.to_bytes(4, 'little') + bytes(928))
            with mock.patch.object(os, 'fstatvfs', return_value=mock.Mock(f_files=1000, f_ffree=900)):
                self.assertEqual(files, contents(self.right, device, image)['files'])

    def test_a_new_folder_looks_like_the_top_folder_of_the_source(self):
        self.fill()
        self.disks()
        os.setxattr(self.left, 'user.top', b'1')
        self.left.chmod(0o751)
        os.utime(self.left, ns=(5, 6))
        self.assertEqual(10, self.transfer('new')['files'])
        self.same(self.right/'new')
        info = os.stat(self.right/'new')
        self.assertEqual((0o751, 6, ['user.top']), (stat.S_IMODE(info.st_mode), info.st_mtime_ns, os.listxattr(self.right/'new')))
        self.assertEqual({'lost+found', 'new'}, set(os.listdir(self.right)))

    def test_a_copy_into_the_disk_itself_can_stop_while_it_moves_the_files(self):
        self.fill()
        (self.left/'lost+found/saved by a repair').write_text('text')
        self.disks()
        rename, moved = self.space['rename'], []

        def stop(a, b):
            moved.append(b)
            if len(moved) == 4:
                raise KeyboardInterrupt
            rename(a, b)
        with mock.patch.dict(self.space, rename=stop), self.assertRaises(KeyboardInterrupt):
            self.transfer()
        self.assertEqual(10, self.space['unfinished'](self.right)[0]['files'] - 1)
        again = self.transfer()
        self.assertEqual(11, again['files'])
        # The moves only finish what was compared before, and the answer says when that was.
        self.assertLess(abs(time.time() - again['earlier']), 60)
        self.assertEqual(tree(self.left), tree(self.right))

    def test_a_finished_copy_is_known_until_the_app_has_written_it_down(self):
        self.fill()
        self.disks()
        for folder in ('new', ''):
            with self.subTest(folder):
                flush, calls = self.space['flush'], []

                def stop(place):
                    """The PC or the app stops after the last change, before anybody heard of the end."""
                    calls.append(place)
                    if place == self.right:
                        raise KeyboardInterrupt
                    flush(place)
                with mock.patch.dict(self.space, flush=stop), self.assertRaises(KeyboardInterrupt):
                    self.transfer(folder, work='one')
                self.assertEqual([], self.space['parts'](dict(image=OTHER))['parts'])
                with mock.patch.dict(self.space, copy=mock.Mock(side_effect=AssertionError('It was copied again.'))):
                    again = self.transfer(folder, work='one')
                self.assertEqual((10, folder), (again['files'], again['folder']))
                self.assertLess(abs(time.time() - again['earlier']), 60)
                # Another copy with the same choice is a new one, and nothing is replaced.
                self.refused('conflict', lambda: self.transfer(folder, work='two'))
                self.assertEqual(10, self.transfer(folder, work='one')['files'] if folder else 10)
                for _ in range(2):
                    self.space['close'](dict(image=IMAGE), dict(image=OTHER), folder)
                self.refused('conflict', lambda: self.transfer(folder, work='one'))
                self.assertEqual([], [name for name in os.listdir(self.right) if name.startswith('.')])
                self.assertEqual([], os.listxattr(self.right/folder))
                if folder:
                    self.same(self.right/folder)
                    shutil.rmtree(self.right/folder)
        self.same()

    def test_interrupted_copies_are_found_on_a_disk_that_is_not_connected(self):
        self.fill()
        self.disks()
        with mock.patch.dict(self.space, flush=mock.Mock(side_effect=self.space['Cancelled'])), self.assertRaises(self.space['Cancelled']):
            self.transfer('new', work='one')
        self.assertEqual([dict(source=IMAGE, folder='new')], self.space['parts'](dict(image=OTHER))['parts'])
        self.assertEqual(10, self.transfer('new', work='two')['files'])
        self.assertEqual([], self.space['parts'](dict(image=OTHER))['parts'])

    def test_only_a_disk_with_nothing_at_all_is_empty(self):
        self.disks()
        def empty():
            return self.space['empty'](dict(image=OTHER))['empty']
        self.assertTrue(empty())
        for name in 'folder', '.hidden', 'lost+found/#12':
            (self.right/name).mkdir()
            self.assertFalse(empty(), name)
            (self.right/name).rmdir()
        os.symlink('nowhere', self.right/'link')
        self.assertFalse(empty())

    def test_links_that_changed_before_the_copy_went_on(self):
        for names in ('ab', 'cd'):
            (self.left/names[0]).write_text('same')
            os.link(self.left/names[0], self.left/names[1])
            for name in names:
                os.utime(self.left/name, ns=(1, 1))
        (self.right/'a').write_text('same')
        os.utime(self.right/'a', ns=(1, 1))
        for name in 'bcd':
            os.link(self.right/'a', self.right/name)
        self.mirror()
        self.assertEqual(0, self.mirror(True).changed)
        inodes = [(self.right/name).stat().st_ino for name in 'abcd']
        self.assertEqual((inodes[0], inodes[2]), (inodes[1], inodes[3]))
        self.assertNotEqual(inodes[0], inodes[2])

    def test_moving_a_file_works_on_every_processor(self):
        # The numbers of system calls differ between processors. The C library knows the right one.
        library = ctypes.CDLL(None, use_errno=True)
        named = SimpleNamespace(renameat2=library.renameat2)
        for name in ('one', 'two'):
            (self.left/name).write_text(name)
        with mock.patch.object(ctypes, 'CDLL', return_value=named):
            self.space['rename'](self.left/'one', self.right/'one')
            with self.assertRaises(self.space['Refusal']) as refused:
                self.space['rename'](self.left/'two', self.right/'one')
        self.assertEqual('conflict', refused.exception.code)
        self.assertEqual(('one', 'two'), ((self.right/'one').read_text(), (self.left/'two').read_text()))

    def test_a_file_that_appears_at_the_last_moment_stays(self):
        (self.left/'one').write_text('new')
        self.disks()
        finish = self.space['finish_root']

        def late(give, place):
            finish(give, place)
            (self.right/'new').write_text('old')
        with mock.patch.dict(self.space, finish_root=late):
            self.assertIn('new', self.refused('conflict', lambda: self.transfer('new')))
        self.assertEqual('old', (self.right/'new').read_text())

    def test_only_one_copy_to_a_disk_and_only_its_own_folder(self):
        self.disks()
        with self.space['opened'](self.right) as other:
            self.space['alone'](other)
            self.refused('busy', lambda: self.transfer('new'))
        place = self.right/self.space['staging'](IMAGE, 'new')
        place.mkdir()
        (place/'of somebody else').touch()
        self.refused('conflict', lambda: self.transfer('new'))
        shutil.rmtree(place)
        os.symlink('/etc', place)
        self.refused('conflict', lambda: self.transfer('new'))

    def test_nothing_is_replaced(self):
        (self.left/'new').write_text('new')
        self.disks()
        (self.right/'new').write_text('old')
        self.assertIn('new', self.refused('conflict', self.transfer))
        self.refused('conflict', lambda: self.transfer('new'))
        self.refused('path', lambda: self.transfer('../new'))
        self.refused('path', lambda: self.transfer('.transfer-mine'))
        self.refused('path', lambda: self.transfer('new//one'))
        self.refused('identity', lambda: self.space['transfer'](dict(image=IMAGE), dict(image=IMAGE)))
        self.assertEqual({'lost+found', 'new'}, set(os.listdir(self.right)))

    def test_too_little_room_leaves_nothing_behind(self):
        (self.left/'big').write_bytes(os.urandom(3_000_000))
        self.disks()
        message = self.refused('hostspace', lambda: self.transfer(room=1 << 20))
        self.assertIn('needs 3 MiB', message)
        self.assertEqual(['lost+found'], os.listdir(self.right))

    def test_files_that_keep_changing_are_named(self):
        (self.left/'log').write_text('start')
        self.disks()
        flush = self.space['flush']

        def write(folder):
            with open(self.left/'log', 'a') as file:
                file.write('more')
            flush(folder)
        with mock.patch.dict(self.space, flush=write):
            self.assertIn('log', self.refused('changing', lambda: self.transfer('new')))
        self.assertFalse((self.right/'new').exists())
        self.transfer('new')
        self.same(self.right/'new')

    def test_an_unfinished_copy_can_be_removed(self):
        self.fill()
        self.disks()
        with mock.patch.dict(self.space, flush=mock.Mock(side_effect=self.space['Cancelled'])):
            with self.assertRaises(self.space['Cancelled']):
                self.transfer('new')
        self.assertEqual(2, len(os.listdir(self.right)))
        self.assertEqual(dict(partial=True, stays=False), self.space['drop'](dict(image=IMAGE), dict(image=OTHER), 'new'))
        self.assertEqual(dict(partial=False, stays=False), self.space['drop'](dict(image=IMAGE), dict(image=OTHER), 'new'))
        self.assertEqual(['lost+found'], os.listdir(self.right))

    def finished(self, folder):
        self.fill()
        self.disks()
        self.transfer(folder, work='11111111-1111-1111-1111-111111111111')
        self.assertTrue(self.space['drop'](dict(image=IMAGE), dict(image=OTHER), folder)['stays'])
        self.assertTrue((self.right/folder/'a/one').exists())

    def test_a_finished_copy_in_a_folder_stays_and_the_answer_says_so(self):
        self.finished('new')

    def test_a_finished_copy_of_everything_stays_and_the_answer_says_so(self):
        self.finished('')

    def test_an_unreadable_file_is_named(self):
        (self.left/'locked').write_text('x')
        (self.left/'locked').chmod(0)
        if os.access(self.left/'locked', os.R_OK):
            self.skipTest('root can read everything')
        self.assertIn('locked', self.refused('copy', self.mirror))


class Files(Folders):
    def setUp(self):
        super().setUp()
        self.disks()
        self.space['USER'] = self.space['pwd'].getpwuid(os.getuid())
        for name in ('initgroups', 'setgid', 'setuid'):
            patch = mock.patch('os.' + name)
            patch.start()
            self.addCleanup(patch.stop)
        self.sent = []
        self.space['say'] = self.sent.append

    def received(self):
        """What the app would have on Windows: the files, the folders and what was left out."""
        import base64
        import hashlib
        files, folders, left, name = {}, [], {}, None
        for part in self.sent:
            if 'folder' in part:
                folders.append(part['folder'])
            elif 'file' in part:
                name, files[part['file']] = part['file'], b''
            elif 'data' in part:
                files[name] += base64.b64decode(part['data'])
            elif 'end' in part:
                self.assertEqual((name, hashlib.sha256(files[name]).hexdigest()), (part['end'], part['sha256']))
            elif 'left' in part:
                left[part['left']] = part['why']
                files.pop(part['left'], None)
        return files, folders, left

    def test_a_folder_is_listed_with_everything_in_it(self):
        self.fill()
        names = self.space['listing'](dict(image=IMAGE))
        self.assertFalse(names['limited'])
        kinds = {item['name']: item['kind'] for item in names['entries']}
        self.assertEqual(dict(a='folder', z='file', pipe='other', sparse='file') | {'folder-link': 'link'}, {name: kind for name, kind in kinds.items() if name.isascii()})
        odd = next(name for name in kinds if not name.isascii())
        json.dumps(odd).encode()
        self.assertEqual(os.fsdecode(b'bad\xff\nname'), self.space['inner'](odd))
        self.assertEqual(['b', 'empty', 'link', 'one'], [item['name'] for item in self.space['listing'](dict(image=IMAGE), 'a')['entries']])
        self.assertEqual('../missing', self.space['listing'](dict(image=IMAGE), 'a')['entries'][2]['target'])
        for path in 'folder-link', 'a/one', 'missing', '../left', '/etc', 'a/../a':
            self.refused('gone' if path == 'missing' else 'path', lambda: self.space['listing'](dict(image=IMAGE), path))
        with mock.patch.dict(self.space, LISTED=2):
            self.assertTrue(self.space['listing'](dict(image=IMAGE))['limited'])

    def test_files_leave_for_windows_with_their_sum(self):
        self.fill()
        answer = self.space['take'](dict(image=IMAGE), ['a/b', 'a/one'])
        files, folders, left = self.received()
        self.assertEqual({'b/run': b'#!/bin/sh\n', 'b/same': b'one' * 5000, 'one': b'one' * 5000}, files)
        self.assertEqual((['b', 'b/c'], {}, 3), (folders, left, answer['files']))
        self.sent.clear()
        self.space['take'](dict(image=IMAGE))
        files, folders, left = self.received()
        self.assertEqual({'pipe': 'other', 'a/link': 'link', 'folder-link': 'link'}, left)
        self.assertEqual(50 << 20, len(files['sparse']))
        self.assertNotIn('lost+found', folders)
        self.refused('path', lambda: self.space['take'](dict(image=IMAGE), []))
        # What somebody deleted since it was chosen. An empty folder that is called complete would hide that.
        for gone in 'a/none', 'none/file', 'a/one/file':
            self.sent.clear()
            self.refused('path' if gone == 'a/one/file' else 'gone', lambda: self.space['take'](dict(image=IMAGE), ['a/b', gone]))
            self.assertFalse([line for line in self.sent if 'file' in line or 'folder' in line])

    def failing(self, *names):
        """The disk cannot give these files back any more."""
        real = os.open

        def broken(path, flags, *more, **words):
            if os.path.basename(path) in names and words.get('dir_fd') is not None and not flags & os.O_CREAT:
                raise OSError(5, 'Input/output error')
            return real(path, flags, *more, **words)
        return mock.patch('os.open', broken)

    def test_a_file_that_the_disk_cannot_give_back_is_named_and_the_others_leave(self):
        self.fill()
        with self.failing('run'):
            self.space['take'](dict(image=IMAGE), ['a'])
            self.assertEqual({'a/b/run': 'unread', 'a/link': 'link'}, self.received()[2])
            self.refused('copy', lambda: self.transfer('new'))
            self.space['drop'](dict(image=IMAGE), dict(image=OTHER), 'new')
            answer = self.transfer('new', rescue=True, picks=['a/one', 'a/empty', 'a/b/run'])
        self.assertEqual((['b/run'], 1, 2), (answer['unread'], answer['unreadCount'], answer['files']))
        self.assertEqual({'empty', 'one', 'b'}, set(os.listdir(self.right/'new')))
        self.assertEqual(set(), {name for name in os.listdir(self.right) if name.startswith('.')})

    def test_counting_what_is_chosen(self):
        self.fill()
        self.assertEqual(10, self.space['count'](dict(image=IMAGE))['files'])
        self.assertEqual(3, self.space['count'](dict(image=IMAGE), ['a/b', 'a/one'])['files'])

    def test_a_copy_is_brought_up_to_date_before_it_takes_over(self):
        self.fill()
        self.transfer()
        time.sleep(0.05)
        moment = time.time()
        time.sleep(0.05)
        (self.left/'a/one').write_bytes(b'two' * 5000)
        (self.left/'z').unlink()
        (self.left/'later').write_text('later')
        ask = lambda moment: self.space['refresh'](dict(image=IMAGE), dict(image=OTHER), moment)
        self.assertEqual(sum(not path.is_dir() or path.is_symlink() for path in self.left.rglob('*')), ask(moment)['files'])
        self.same()
        self.assertTrue((self.right/'lost+found').is_dir())
        # Somebody wrote to the copy. That would be lost, so nothing changes.
        time.sleep(0.05)
        moment = time.time()
        time.sleep(0.05)
        (self.right/'mine').write_text('mine')
        self.assertIn('mine', self.refused('used', lambda: ask(moment)))
        self.assertEqual('mine', (self.right/'mine').read_text())
        self.assertEqual(sum(not path.is_dir() or path.is_symlink() for path in self.left.rglob('*')), ask(0)['files'])  # An interrupted one goes on, and what it wrote itself is no reason against it.
        self.same()

    def test_what_was_written_since_a_moment(self):
        self.fill()
        self.transfer()
        time.sleep(0.05)  # The clock of the filesystem goes in steps.
        moment = time.time()
        time.sleep(0.05)
        (self.right/'a/one').write_bytes(b'two' * 5000)
        (self.right/'a/b/run').chmod(0o700)
        (self.right/'new').mkdir()
        (self.right/'new/file').touch()
        (self.right/'pipe').unlink()
        # Three names of one file are three places where a person looks for it.
        later = self.space['since'](dict(image=OTHER), moment)
        self.assertEqual(['a/b/run', 'a/b/same', 'a/one', 'new/file', 'z'], later['names'])
        self.assertEqual(0, self.space['since'](dict(image=OTHER), time.time() + 5)['files'])


class Arrivals(Folders):
    """Files that Windows reads from a disk file and sends."""

    def setUp(self):
        super().setUp()
        self.fill()
        self.disks()

    def lines(self, picks=None, folder='x', broken=None):
        """The same as the app sends for the left folder."""
        import base64
        import hashlib
        choice, sent, first = self.space['Choice'](picks, folder), [], {}
        start = self.left/choice.base

        def entry(path, name, kind):
            info = path.lstat()
            sent.append(dict(path=self.space['shown'](name), kind=kind, mode=info.st_mode, uid=info.st_uid, gid=info.st_gid, time=info.st_mtime_ns, size=info.st_size,
                             attributes={key: base64.b64encode(os.getxattr(path, key, follow_symlinks=False)).decode() for key in os.listxattr(path, follow_symlinks=False)}))
            return info
        if not picks:
            entry(self.left, '', 'folder')
        for path in sorted(start.rglob('*')):
            name, whole = str(path.relative_to(start)), choice.whole
            for part in range(1, name.count('/') + 2):
                whole = choice.wants('/'.join(name.split('/')[:part]), whole)
                if whole is None:
                    break
            if whole is None or name == 'lost+found':
                continue
            if path.is_symlink():
                entry(path, name, 'link')
                sent[-1]['target'] = os.readlink(path)
            elif path.is_dir():
                entry(path, name, 'folder')
            elif not path.is_file():
                entry(path, name, 'other')
            elif path.stat().st_ino in first:
                sent.append(dict(path=self.space['shown'](name), kind='same', target=first[path.stat().st_ino]))
            else:
                if path.stat().st_nlink > 1:
                    first[path.stat().st_ino] = self.space['shown'](name)
                entry(path, name, 'file')
                data = path.read_bytes()
                for at in range(0, len(data), 1 << 20):
                    if any(data[at:at + (1 << 20)]):
                        sent.append(dict(data=base64.b64encode(data[at:at + (1 << 20)]).decode(), at=at))
                sent.append(dict(unread=name) if broken == name else dict(end=hashlib.sha256(data).hexdigest()))
        return [*sent, dict(finish=True)]

    def receive(self, lines, folder='', **more):
        self.space['INPUT'][:] = b''.join(json.dumps(line).encode() + b'\n' for line in lines)
        with mock.patch.dict(self.space, heard=lambda wait: None):
            return self.space['receive'](IMAGE, dict(image=OTHER), folder, 'one', **dict(dict(bytes=1 << 20), **more))

    def test_a_whole_disk_arrives_with_everything(self):
        os.setxattr(self.left, 'user.top', b'1')
        for folder in 'new', '':
            answer = self.receive(self.lines(), folder)
            self.assertEqual((10, folder, []), (answer['files'], answer['folder'], answer['unread']))
            self.assertEqual(answer | dict(earlier=mock.ANY), self.receive([], folder))
            self.space['close'](dict(image=IMAGE), dict(image=OTHER), folder)
            self.same(self.right/folder)
            if folder:
                self.assertEqual(['user.top'], os.listxattr(self.right/folder))
                shutil.rmtree(self.right/folder)
        self.assertLess((self.right/'sparse').stat().st_blocks, 5000)
        self.refused('conflict', lambda: self.receive(self.lines(), ''))

    def test_a_file_that_arrives_wrong_never_gets_a_place(self):
        lines = self.lines()
        next(line for line in lines if 'end' in line)['end'] = '0' * 64
        self.refused('compare', lambda: self.receive(lines, 'new'))
        self.assertFalse((self.right/'new').exists())
        self.assertEqual(1, len(self.space['parts'](dict(image=OTHER))['parts']))
        # What is left of it is thrown away when it begins again.
        self.receive(self.lines(), 'new')
        self.same(self.right/'new')

    def test_a_stop_leaves_only_the_hidden_part(self):
        with self.assertRaises(self.space['Cancelled']):
            self.stop()
        self.space['INPUT'].clear()  # As the loop does with a line that ends the work.
        self.assertEqual(['lost+found'], [name for name in os.listdir(self.right) if not name.startswith('.transfer-')])
        self.space['drop'](dict(image=IMAGE), dict(image=OTHER), 'new')
        self.assertEqual(['lost+found'], os.listdir(self.right))

    def stop(self):
        self.space['INPUT'][:] = b''.join(json.dumps(line).encode() + b'\n' for line in self.lines()[:6]) + b'cancel\n'
        with mock.patch.dict(self.space, heard=lambda wait: None):
            self.space['receive'](IMAGE, dict(image=OTHER), 'new', 'one', bytes=1)

    def test_names_that_are_taken_follow_the_decisions(self):
        (self.right/'a').mkdir()
        (self.right/'a/one').write_text('old')
        (self.right/'a/empty').write_text('old')
        (self.right/'sparse').write_bytes((self.left/'sparse').read_bytes())
        items = [[line['path'], line['kind'], line.get('size', 0)] for line in self.lines() if line.get('path')]
        found = {item['path']: item for item in self.space['meets'](dict(image=OTHER), '', items)['names']}
        self.assertEqual({'a/one', 'a/empty', 'sparse'}, set(found))
        self.assertEqual((64, 3), (len(found['sparse']['sha256']), found['a/one']['old']['size']))
        self.assertEqual([], self.space['meets'](dict(image=OTHER), 'fresh', items)['names'])
        self.refused('conflict', lambda: self.receive(self.lines(['a/one', 'a/empty'], ''), ''))
        plan = dict(stamp='2026-12-29 14.05.00', decided={'a/one': 'both', 'a/empty': 'replace'}, same=0, skipped=1)
        answer = self.receive(self.lines(['a/one', 'a/empty'], ''), '', picked=True, plan=plan)
        self.assertEqual((['a/one'], ['a/empty'], 1), (answer['both'], answer['replaced'], answer['skipped']))
        self.assertEqual(('old', b'one' * 5000), ((self.right/'a/one').read_text(), (self.right/'a/one (2026-12-29 14.05.00)').read_bytes()))
        self.assertEqual(('', 'old'), ((self.right/'a/empty').read_text(), (self.right/answer['aside']/'a/empty').read_text()))

    def test_a_file_that_could_not_be_read_is_named(self):
        answer = self.receive(self.lines(broken='a/b/run'), 'new')
        self.assertEqual((['a/b/run'], 9), (answer['unread'], answer['files']))
        self.assertFalse((self.right/'new/a/b/run').exists())


class Names(Folders):
    """Copies to a disk that has files with the same names."""

    def setUp(self):
        super().setUp()
        self.fill_both()

    def read(self, folder=''):
        return {str(path.relative_to(self.right/folder)): path.read_text() for path in sorted((self.right/folder).rglob('*')) if path.is_file()}

    OLD = {'work/report.txt': 'old', 'work/deep/plan': 'old', 'work/same': 'same', 'work/right': 'right'}

    def test_the_names_that_need_a_decision_are_told_before(self):
        found = self.space['clashes'](dict(image=IMAGE), dict(image=OTHER))
        self.assertEqual((['work/deep/plan', 'work/report.txt'], 0, 1), ([item['path'] for item in found['names']], found['more'], found['same']))
        self.assertEqual(('file', 3), (found['names'][0]['new']['kind'], found['names'][0]['old']['size']))
        self.assertEqual(self.OLD, self.read())
        self.assertEqual([], self.space['clashes'](dict(image=IMAGE), dict(image=OTHER), 'fresh')['names'])
        self.assertEqual(['report.txt'], [item['path'] for item in self.space['clashes'](dict(image=IMAGE), dict(image=OTHER), 'work', ['work/report.txt'])['names']])

    def test_without_a_decision_nothing_begins(self):
        self.assertIn('work', self.refused('conflict', self.transfer))
        self.refused('conflict', lambda: self.transfer(picks=['work/report.txt']))
        self.refused('conflict', lambda: self.transfer(names='ask', answers={'work/report.txt': 'both'}))
        self.assertEqual(self.OLD, self.read())
        self.assertEqual({'lost+found', 'work'}, set(os.listdir(self.right)))

    def test_both_files_stay_and_the_new_one_gets_the_date(self):
        answer = self.transfer(names='both')
        stamp = answer['stamp']
        self.assertEqual(self.OLD | {'work/left': 'left', f'work/report ({stamp}).txt': 'new', f'work/deep/plan ({stamp})': 'new'}, self.read())
        self.assertEqual((3, 1, ['work/deep/plan', 'work/report.txt'], 2), (answer['files'], answer['same'], answer['both'], answer['bothCount']))
        self.assertEqual({'lost+found', 'work'}, set(os.listdir(self.right)))

    def test_what_is_replaced_moves_aside(self):
        answer = self.transfer(names='replace')
        now = self.read()
        self.assertEqual({'work/report.txt': 'new', 'work/deep/plan': 'new'}, {key: now[key] for key in ('work/report.txt', 'work/deep/plan')})
        self.assertEqual({'work/report.txt': 'old', 'work/deep/plan': 'old'}, self.read(answer['aside']))

    def test_single_answers_count_before_the_one_for_all(self):
        answer = self.transfer(names='skip', answers={'work/report.txt': 'both'})
        self.assertEqual((1, 1, ['work/report.txt']), (answer['same'], answer['skipped'], answer['both']))
        self.assertEqual('old', self.read()['work/deep/plan'])

    def test_a_folder_and_a_file_with_the_same_name(self):
        (self.left/'thing').mkdir()
        (self.left/'thing/inside').write_text('new')
        (self.right/'thing').write_text('old')
        answer = self.transfer(names='both', picks=['thing'])
        self.assertEqual(('old', 'new'), ((self.right/'thing').read_text(), (self.right/f'thing ({answer["stamp"]})/inside').read_text()))

    def test_chosen_files_go_to_their_old_places_or_below_a_new_folder(self):
        (self.right/'work/report.txt').unlink()
        self.assertEqual(1, self.transfer(picks=['work/report.txt'])['files'])
        self.assertEqual('new', self.read()['work/report.txt'])
        (self.right/'work').chmod(0o750)
        self.transfer('work/found again/today', picks=['work/report.txt', 'work/deep'])
        self.assertEqual({'report.txt': 'new', 'deep/plan': 'new'}, self.read('work/found again/today'))
        self.assertEqual(0o750, stat.S_IMODE((self.right/'work/found again/today').stat().st_mode))
        self.refused('gone', lambda: self.transfer('fresh', picks=['work/gone']))
        self.assertFalse((self.right/'fresh').exists())

    def test_a_copy_that_stops_between_the_files_keeps_every_decision(self):
        """Stops before each single move, then goes on. Nothing is lost and nothing is there twice."""
        rename = self.space['rename']
        for names in 'both', 'replace':
            for limit in range(12):
                with self.subTest(names=names, limit=limit):
                    for root in self.left, self.right:
                        shutil.rmtree(root)
                        (root/'lost+found').mkdir(parents=True)
                    self.fill_both()
                    moves = []

                    def stop(old, new):
                        if len(moves) == limit:
                            raise KeyboardInterrupt
                        moves.append(new)
                        rename(old, new)
                    with mock.patch.dict(self.space, rename=stop), contextlib.suppress(KeyboardInterrupt):
                        self.transfer(names=names, work='one')
                    answer = self.transfer(names=names, work='one')
                    self.assertEqual(answer, self.transfer(names=names, work='one') | dict(earlier=answer['earlier']))
                    self.space['close'](dict(image=IMAGE), dict(image=OTHER), '')
                    now = self.read()
                    self.assertEqual(sorted(['left', 'right', 'same', 'new', 'new', 'old', 'old']), sorted(now.values()), now)
                    self.assertEqual(2, answer['bothCount' if names == 'both' else 'replacedCount'])
                    self.assertLessEqual(set(os.listdir(self.right)), {'lost+found', 'work', '.replaced'})

    def fill_both(self):
        self.disks()
        for root, one, kept in (self.left, 'new', 'left'), (self.right, 'old', 'right'):
            (root/'work/deep').mkdir(parents=True)
            (root/'work/report.txt').write_text(one)
            (root/'work/deep/plan').write_text(one)
            (root/'work/same').write_text('same')
            (root/'work'/kept).write_text(kept)


@unittest.skipUnless(all(map(shutil.which, ('mkfs.ext4', 'e2fsck', 'dumpe2fs', 'resize2fs', 'tune2fs', 'debugfs'))), 'needs e2fsprogs')
class Filesystems(Folders):
    def setUp(self):
        super().setUp()
        self.image = str(self.left/'disk')
        with open(self.image, 'wb') as file:
            file.truncate(64 << 20)
        subprocess.run(['mkfs.ext4', '-q', '-U', IMAGE, self.image], check=True)
        self.disk = dict(image=OTHER, uuid=IMAGE, capacity=64 << 20)
        self.space['find'] = lambda disk, exclusive=True: ((), self.image, {})
        self.sent = []
        self.space['say'] = self.sent.append

    def damage(self):
        subprocess.run(['debugfs', '-w', '-R', 'set_super_value free_blocks_count 5', self.image], check=True, capture_output=True)
        subprocess.run(['debugfs', '-w', '-R', 'set_inode_field <2> links_count 9', self.image], check=True, capture_output=True)

    def test_health_measures_and_changes_nothing(self):
        before = Path(self.image).read_bytes()
        answer = self.space['maintain'](self.disk, 'health')
        self.assertEqual(('checked', 64 << 20), (answer['outcome'], answer['total']))
        self.assertTrue(0 < answer['available'] < answer['free'] < 64 << 20)
        self.assertEqual(before, Path(self.image).read_bytes())
        percent = [part['done'] for part in self.sent if part.get('percent')]
        self.assertEqual((percent, True), (sorted(percent), 0 < len(percent) and percent[-1] <= 100))

    def test_a_check_tells_the_damage_and_changes_nothing(self):
        healthy = self.space['maintain'](self.disk, 'examine')
        self.assertEqual(('healthy', 0, 0, '', []), tuple(healthy[key] for key in ('outcome', 'faults', 'noted', 'report', 'files')))
        self.assertGreater(healthy['available'], 0)
        for command in 'write /etc/hostname named', 'set_inode_field named links_count 7':
            subprocess.run(['debugfs', '-w', '-R', command, self.image], check=True, capture_output=True)
        before = Path(self.image).read_bytes()
        found = self.space['maintain'](self.disk, 'examine')
        self.assertEqual('damaged', found['outcome'])
        self.assertGreater(found['faults'], 0)
        self.assertEqual(['named'], found['files'])
        self.assertIn('named' if 'named' in found['report'] else 'ount', found['report'])
        self.assertEqual(before, Path(self.image).read_bytes())

    def test_repair(self):
        self.assertEqual('clean', self.space['maintain'](self.disk, 'repair')['outcome'])
        self.damage()
        self.refused('unhealthy', lambda: self.space['maintain'](self.disk, 'health'))
        self.assertEqual('repaired', self.space['maintain'](self.disk, 'repair')['outcome'])
        self.assertEqual('checked', self.space['maintain'](self.disk, 'health')['outcome'])

    def test_an_error_that_linux_noted_counts_until_the_repair(self):
        for values in dict(state=3), dict(error_count=4), dict(state=3, error_count=4):
            for name, value in values.items():
                subprocess.run(['debugfs', '-w', '-R', f'set_super_value {name} {value}', self.image], check=True, capture_output=True)
            self.assertEqual(max(1, values.get('error_count', 0)), self.space['superblock'](self.image)['errors'])
            self.assertEqual(0, subprocess.run(['e2fsck', '-fn', self.image], capture_output=True).returncode)  # It only reads and says nothing.
            for action in 'health', 'expand', 'compact':
                self.refused('unhealthy', lambda: self.space['maintain'](self.disk, action))
            self.assertEqual('repaired', self.space['maintain'](self.disk, 'repair')['outcome'])
            self.assertEqual(0, self.space['superblock'](self.image)['errors'])
            self.assertEqual('checked', self.space['maintain'](self.disk, 'health')['outcome'])

    def test_a_disk_stops_writing_after_an_error(self):
        before = Path(self.image).read_bytes()
        self.space['free'] = lambda device: False
        self.space['guard'](self.disk)
        self.assertEqual(before, Path(self.image).read_bytes())  # It is mounted.
        self.space['free'] = lambda device: True
        self.space['guard'](self.disk)
        self.assertTrue(self.space['superblock'](self.image)['stops'])
        after = Path(self.image).read_bytes()
        self.space['guard'](self.disk)
        self.assertEqual(after, Path(self.image).read_bytes())
        self.assertEqual('checked', self.space['maintain'](self.disk, 'health')['outcome'])

    def test_nothing_stops_a_command_that_writes(self):
        self.damage()
        real, seen = self.space['work'], []

        def watched(*command, stop=True, **words):
            seen.append((command[0], command[1] in ('-fn', '-h'), stop))
            return real(*command, stop=stop, **words)
        self.space['work'] = watched
        self.space['maintain'](self.disk, 'repair')
        with open(self.image, 'r+b') as file:
            file.truncate(128 << 20)
        self.space['maintain'](dict(self.disk, capacity=128 << 20), 'expand')
        self.space['renew'](self.disk, OTHER)
        self.assertEqual({'e2fsck', 'resize2fs', 'tune2fs'}, {name for name, only_reads, _ in seen if not only_reads})
        self.assertEqual([], [name for name, only_reads, stop in seen if stop and not only_reads])

    def test_a_repair_waits_for_an_earlier_one_that_still_runs(self):
        waiting = iter(['e2fsck', 'e2fsck', None, None])
        self.space.update(attached=lambda image: ('sdx',), worker=lambda device: next(waiting), time=SimpleNamespace(sleep=lambda seconds: None, monotonic=time.monotonic))
        self.assertEqual('clean', self.space['maintain'](self.disk, 'repair')['outcome'])
        self.assertEqual(2, sum(part.get('stage') == 'wait' for part in self.sent))

    def test_grow(self):
        self.refused('growth', lambda: self.space['maintain'](self.disk, 'expand'))
        with open(self.image, 'r+b') as file:
            file.truncate(256 << 20)
        answer = self.space['maintain'](dict(self.disk, capacity=256 << 20), 'expand')
        self.assertEqual(('expanded', 256 << 20), (answer['outcome'], answer['total']))

    def test_a_missing_program_is_found_before_the_change(self):
        which = shutil.which
        for absent, planned in (('resize2fs', 'expand'), ('fstrim', 'compact')):
            with mock.patch('shutil.which', lambda name, **more: None if name == absent else which(name, **more)):
                self.refused('tools', lambda: self.space['maintain'](self.disk, 'health', planned))
                self.assertEqual('checked', self.space['maintain'](self.disk, 'health')['outcome'])
                self.assertIn(absent, self.space['missing']()['names'])

    def test_a_copy_gets_its_own_uuid(self):
        self.space['renew'](self.disk, OTHER)
        self.assertIn(OTHER, subprocess.run(['dumpe2fs', '-h', self.image], capture_output=True, text=True).stdout)


class Rights(unittest.TestCase):
    """The right of one account more. Notes use a kind of attribute that needs no root, and the other account is only a number."""
    def setUp(self):
        self.space = fresh()
        self.space.update(GIVEN='user.given', BEFORE='user.before')
        self.place = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.place, True)
        (self.place/'closed').mkdir()
        for name, mode in (('closed/secret', 0o600), ('closed/tool', 0o750), ('open', 0o666), ('read', 0o644)):  # As root the change also reaches files that nobody may write.
            (self.place/name).write_text(name)
            os.chmod(self.place/name, mode)
        os.chmod(self.place/'closed', 0o700)
        (self.place/'link').symlink_to('/etc/passwd')
        self.person = os.getuid() + 1

    def run_all(self, change):
        root = os.open(self.place, os.O_RDONLY)
        try:
            return self.space['everything'](root, change, 'give')
        finally:
            os.close(root)

    def give(self):
        return self.run_all(lambda path, info: self.space['give_right'](path, info, self.person))

    def may(self, name):
        path = self.place/name
        rights = self.space['rights_of'](self.space['attribute'](path, self.space['RIGHTS']), os.stat(path).st_mode)
        return rights.get((2, self.person), 0) & rights.get((16, 0xffffffff), 7)

    def test_every_file_is_given_and_goes_back_exactly(self):
        before = tree(self.place)
        answer = self.give()
        self.assertEqual(answer, dict(changed=5, left=0))  # The top folder, "closed", and three files. Everybody may use "open" already.
        self.assertEqual([self.may(name) for name in ('closed', 'closed/secret', 'closed/tool', 'read', 'open')], [7, 6, 7, 6, 0])
        self.assertEqual(os.stat(self.place/'closed/secret').st_uid, os.getuid())
        self.assertEqual(self.give()['changed'], 0)
        self.assertEqual(self.run_all(self.space['take_right'])['changed'], 5)
        self.assertEqual(tree(self.place), before)

    def test_others_get_nothing_by_it(self):
        path, other = self.place/'closed/secret', self.person + 1
        rights = {(1, 0xffffffff): 6, (2, other): 7, (4, 0xffffffff): 6, (16, 0xffffffff): 4, (32, 0xffffffff): 0}
        os.setxattr(path, self.space['RIGHTS'], self.space['packed'](rights))
        before = tree(self.place)
        self.give()
        now = self.space['rights_of'](self.space['attribute'](path, self.space['RIGHTS']), 0)
        self.assertEqual((now[2, other], now[4, 0xffffffff], now[2, self.person]), (4, 4, 6))
        self.run_all(self.space['take_right'])
        self.assertEqual(tree(self.place), before)

    def test_what_somebody_changed_meanwhile_stays(self):
        self.give()
        os.chmod(self.place/'closed/secret', 0o640)
        self.run_all(self.space['take_right'])
        self.assertEqual(stat.S_IMODE(os.stat(self.place/'closed/secret').st_mode) & 0o707, 0o600)
        self.assertEqual(self.may('closed/secret'), 0)

    def test_a_stop_in_the_middle_goes_on_and_goes_back(self):
        before, calls = tree(self.place), []

        def some(path, info):
            if len(calls) == 2:
                raise self.space['Cancelled']
            calls.append(path)
            return self.space['give_right'](path, info, self.person)
        with self.assertRaises(self.space['Cancelled']):
            self.run_all(some)
        self.give()
        self.assertEqual(self.may('closed/secret'), 6)
        self.run_all(self.space['take_right'])
        self.assertEqual(tree(self.place), before)


class Session(unittest.TestCase):
    def test_a_long_command_reports_and_can_be_stopped(self):
        space, sent = fresh(), []
        space['say'] = sent.append
        code, output = space['work']('bash', '-c', 'echo text; echo 1 5 10 x >&$0; sleep .1; echo 5 1 2 x >&$0; exit 3', '{}', stage='Checking')
        self.assertEqual((3, b'text\n', [35, 98]), (code, output, [part['done'] for part in sent if 'done' in part]))
        space['beat'] = mock.Mock(side_effect=[None, None, space['Cancelled']])
        started = time.monotonic()
        with self.assertRaises(space['Cancelled']):
            space['work']('sleep', '30')
        self.assertLess(time.monotonic() - started, 5)
        # A change of the filesystem finishes, even if the app has gone.
        space['beat'] = mock.Mock(side_effect=BrokenPipeError)
        self.assertEqual(4, space['work']('sh', '-c', 'sleep .3; exit 4', stop=False)[0])
        with self.assertRaises(BrokenPipeError):
            space['work']('sleep', '30')

    def test_the_parts_replace_only_what_they_mean_to(self):
        """Both files share one namespace, so a second function with the same name would silently replace the first."""
        found = [node.name for part in PARTS for node in ast.parse(part).body if isinstance(node, (ast.FunctionDef, ast.ClassDef))]
        self.assertEqual(['lock'], sorted(name for name in set(found) if found.count(name) > 1))

    def test_writing_out_before_a_disconnect(self):
        space = fresh()
        view = mock.Mock(path='/proc/1/ns/mnt')
        space.update(attached=lambda image: ('sdb', '8:16'), mounted=lambda number: [(view, (number, '/', '/data', 'ext4', True))], work=mock.Mock(return_value=(0, b'')))
        self.assertEqual(dict(notes=[]), space['REQUESTS']['flush'](IMAGE))
        space['work'].assert_called_once_with('nsenter', '--mount=/proc/1/ns/mnt', 'sync', '-f', '--', '/data', stop=False)
        space['work'].return_value = 1, b"sync: error syncing '/data': Input/output error"
        self.assertIn('Input/output error', space['REQUESTS']['flush'](IMAGE)['notes'][0])

    def test_reads_from_the_disk_and_not_from_memory(self):
        space, size = fresh(), 4 << 30
        with tempfile.TemporaryDirectory() as folder:
            file = Path(folder)/'disk'
            with open(file, 'wb') as made:
                made.truncate(size)
            asked, real = [], os.open
            def opens(path, flags, *more):
                asked.append(flags & os.O_DIRECT and flags & os.O_ACCMODE == os.O_RDONLY)
                return real(path, flags & ~os.O_DIRECT, *more)  # The folder for temporary files may lie in memory.
            with mock.patch.object(os, 'open', opens):
                self.assertEqual(['zeros'] * 8, space['answers'](str(file), size))
                self.assertTrue(asked and all(asked))
                with open(file, 'r+b') as made:
                    made.seek((3 << 27) + 1080)
                    made.write(b'S')
                self.assertEqual(['zeros', 'zeros', 'data'], space['answers'](str(file), size))
                with mock.patch.object(os, 'preadv', side_effect=OSError(errno.EIO, 'Input/output error')):
                    self.assertEqual([errno.EIO] * 8, space['answers'](str(file), size))
                    self.assertEqual([errno.EIO] * 3, space['answers'](str(file), 64 << 20))
                self.assertEqual([errno.ENOENT] * 8, space['answers'](str(file) + 'x', size))

    def test_only_a_disk_that_gives_nothing_back_is_cut_off(self):
        """A copy with the same ID can still be read. Whoever takes it for a dead one ends the work of somebody."""
        space = fresh()
        dead = [errno.EIO] * 8
        table = (
            ('detached', []),
            ('attached', [['data']]),
            ('cut-off', [dead]),
            ('cut-off', [[errno.ENXIO] * 8]),
            ('cut-off', [[errno.EIO, 'zeros', errno.EIO, 'zeros']]),  # What was never written has no place in the file.
            ('attached', [[errno.EIO, 'data']]),  # Only its beginning is damaged.
            ('unclear', [['zeros'] * 8]),
            ('unclear', [['zeros', errno.EIO]]),
            ('unclear', [[errno.EACCES] * 8]),
            ('unclear', [[errno.EIO, errno.EACCES]]),
            ('unclear', [dead, dead]),
            ('attached', [dead, ['data']]))
        for state, found in table:
            disks = {f'sd{letter}': answer for letter, answer in zip('bcd', found)}
            space['devices'] = lambda: [('sda', '8:0', '1', OTHER, 5), *((name, '8:16', '2', IMAGE, 6) for name in disks)]
            space['answers'] = mock.Mock(side_effect=lambda device, size: disks[device.removeprefix('/dev/')])
            with self.subTest(found):
                self.assertEqual(dict(state=state), space['REQUESTS']['reach'](IMAGE))
                self.assertEqual({('/dev/' + name, 6) for name in disks}, {call.args for call in space['answers'].call_args_list})

    def test_a_disk_that_does_not_answer_is_unclear(self):
        space, ends = fresh(), threading.Event()
        self.addCleanup(ends.set)
        space['devices'] = lambda: [('sdb', '8:16', '2', IMAGE, 6)]
        space['answers'] = lambda device, size: ends.wait(60)
        self.assertEqual(dict(state='unclear'), space['reach'](IMAGE, .2))
        ends.set()

    def let_go(self, state, other=None):
        """Everything that happens when Linux shall let go of a disk of which reach says this state."""
        space, done = fresh(), []
        folder = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, folder)
        (folder/'sdb/device').mkdir(parents=True)
        (folder/'sdb/diskseq').write_text('2\n')
        gone, cache = folder/'sdb/device/delete', folder/'sdb/device/scsi_disk/0:0:0:5/cache_type'
        cache.parent.mkdir(parents=True)
        cache.write_text('write back')
        rows = [('8:16', '/', '/data', 'ext4', True), ('8:16', '/web', '/www', 'ext4', True), *([other] if other else [])]
        view = mock.Mock(wsl=True)
        view.rows = lambda: list(rows)

        def run(*command):
            done.append(command)
            rows[:] = [row for row in rows if row[2] != command[-1]]
        view.run = run
        space.update(BLOCKS=folder, reach=lambda image: dict(state=state), mounted=lambda number: [(view, row) for row in rows if row[0] == number],
                     devices=lambda: [('sda', '8:0', '1', OTHER, 5)] + ([] if gone.exists() else [('sdb', '8:16', '2', IMAGE, 6)]))
        try:
            answer = space['REQUESTS']['let_go'](IMAGE)
            # Otherwise Linux waits 40 seconds for the drive that is gone.
            self.assertEqual('temporary write through' if gone.exists() else 'write back', cache.read_text())
            return answer, done, gone.exists()
        except space['Refusal'] as error:
            return error.code, done, gone.exists()

    def test_linux_lets_go_of_a_dead_disk_and_of_no_other(self):
        places = [('umount', '-i', '-l', '--', '/www'), ('umount', '-i', '-l', '--', '/data')]
        self.assertEqual(({}, places, True), self.let_go('cut-off'))
        self.assertEqual(({}, [], False), self.let_go('detached'))
        self.assertEqual(('connected', [], False), self.let_go('attached'))
        self.assertEqual(('cut-off', [], False), self.let_go('unclear'))
        # Another disk is mounted inside. It would lose its place without a word.
        self.assertEqual(('busy', [], False), self.let_go('cut-off', ('8:32', '/', '/data/inner', 'ext4', True)))
        self.assertEqual(({}, places, True), self.let_go('cut-off', ('8:32', '/', '/database', 'ext4', True)))

    def test_a_finished_change_is_never_an_error(self):
        space = fresh()
        space.update(main=lambda *args: dict(state='attached'), look=mock.Mock(side_effect=space['Refusal']('identity')))
        self.assertEqual(dict(state='attached'), space['disk'](['disconnect']))

    def test_account(self):
        space = fresh()
        with tempfile.TemporaryDirectory() as folder:
            space['CONF'] = Path(folder)/'wsl.conf'
            me = space['pwd'].getpwuid(os.getuid())
            self.assertEqual(me, space['account'](me.pw_uid))
            space['CONF'].write_text(f'[boot]\nsystemd=true\n[User]\nDefault = root # note\n')
            self.assertEqual(0, space['account'](me.pw_uid).pw_uid)
            space['CONF'].write_text('[user]\ndefault=nobody-has-this-name\n')
            self.assertEqual(me, space['account'](me.pw_uid))

    def start(self, extra=''):
        # Only the folder of the lock file is another one. Everything else is the real pair of programs.
        run = tempfile.TemporaryDirectory()
        self.addCleanup(run.cleanup)
        code = PARTS[1].replace(b"if __name__ == '__main__'", f"RUN=Path({run.name!r})\n{extra}\n".encode() + b"if __name__ == '__main__'")
        child = subprocess.Popen([sys.executable, '-I', '-B', '-c', LOAD, 'serve', str(os.getuid())],
                                 stdin=subprocess.PIPE, stdout=subprocess.PIPE)
        self.addCleanup(lambda: (child.kill(), child.wait(), child.stdin.close(), child.stdout.close()))
        for part in (PARTS[0], code):
            child.stdin.write(b'%d\n' % len(part) + part)
        child.stdin.flush()
        return child, json.loads(child.stdout.readline())

    def test_what_a_stream_had_sent_already_is_no_request(self):
        child, _ = self.start()
        disk = dict(image=IMAGE, capacity=1 << 30, uuid=None)
        request = dict(do='receive', source='x', dest=disk, folder='', work='w', bytes=10)
        for end in ({'finish': True}, None):
            for line in (request, dict(path='a', kind='file'), dict(do='missing'), dict(data='aa', at=0)):
                child.stdin.write(json.dumps(line).encode() + b'\n')
            child.stdin.write((json.dumps(end, separators=(',', ':')) if end else 'cancel').encode() + b'\n')
            child.stdin.write(b'{"do": "missing"}\n')
            child.stdin.flush()
            self.assertIn('error', json.loads(child.stdout.readline()))
            self.assertIn('names', json.loads(child.stdout.readline())['result'])

    def ask(self, child, line):
        child.stdin.write(line.encode() + b'\n')
        child.stdin.flush()
        return json.loads(child.stdout.readline())

    def test_the_conversation(self):
        child, hello = self.start("REQUESTS['slow']=lambda: [(beat(), time.sleep(.01)) for _ in range(3000)]\n"
                                  "REQUESTS['quick']=lambda value: dict(value=value)\n")
        self.assertEqual(os.getuid(), hello['uid'])
        self.assertEqual(dict(result=dict(value=3)), self.ask(child, '{"do":"quick","value":3}'))
        self.assertEqual('linux', self.ask(child, '{"do":"nothing"}')['error'])
        self.assertEqual('linux', self.ask(child, 'no request')['error'])
        self.assertEqual('identity', self.ask(child, '{"do":"transfer","source":{"image":"a"},"dest":{"image":"a"}}')['error'])
        started = time.monotonic()
        self.assertEqual('cancelled', self.ask(child, '{"do":"slow"}\ncancel')['error'])
        self.assertLess(time.monotonic() - started, 5)
        # A Cancel that arrives after the end stops nothing that comes later.
        self.assertEqual(dict(result=dict(value=4)), self.ask(child, 'cancel\n{"do":"quick","value":4}'))
        child.stdin.close()
        self.assertEqual(0, child.wait(10))

    def test_both_parts_share_the_lock_for_one_request(self):
        with tempfile.TemporaryDirectory() as run:
            child, _ = self.start(f"RUN=Path({run!r})\nstatus=lambda images: dict(disks=images)\nlook=lambda images: dict(held=lock(0))\n"
                                  "REQUESTS['held']=lambda: dict(first=bool(lock(0)), again=bool(lock(0)))\n")
            self.assertEqual(dict(result=dict(first=True, again=True)), self.ask(child, '{"do":"held"}'))
            self.assertEqual(dict(result=dict(disks=[IMAGE], now=dict(held=True))), self.ask(child, json.dumps(dict(do='disk', args=['status', IMAGE]))))
            with open(Path(run)/'wsl-disk-manager.lock') as other:
                fcntl.flock(other, fcntl.LOCK_EX | fcntl.LOCK_NB)  # It is free between two requests.
                self.assertEqual(dict(result=dict(first=False, again=False)), self.ask(child, '{"do":"held"}'))
            child.stdin.close()
            self.assertEqual(0, child.wait(10))

    def test_work_that_writes_finishes_without_the_app(self):
        with tempfile.TemporaryDirectory() as run:
            child, _ = self.start(f"RUN=Path({run!r})\ndef long():\n    lock(0)\n"
                                  "    work('sh', '-c', 'for i in 1 2 3 4 5 6 7 8; do echo 1 $i 8 x >&$0; sleep .1; done; touch $1/one', '{}', str(RUN), stage='Repairing', stop=False)\n"
                                  "    work('sh', '-c', 'touch $0/two', str(RUN), stop=False)\n    return {}\nREQUESTS['long']=long\n")
            child.stdin.write(b'{"do":"long"}\n')
            child.stdin.flush()
            self.assertEqual('Repairing', json.loads(child.stdout.readline())['stage'])
            child.stdin.close()
            child.stdout.close()
            child.send_signal(signal.SIGHUP)  # The terminal that WSL gave it is gone too.
            child.wait(10)
            self.assertEqual(['one', 'two'], sorted(path.name for path in Path(run).iterdir() if path.suffix != '.lock'))

    def test_the_lock_stays_as_long_as_the_work(self):
        with tempfile.TemporaryDirectory() as run:
            child, _ = self.start(f"RUN=Path({run!r})\ndef long():\n    lock(0)\n"
                                  "    work('sh', '-c', 'touch $0/began; until [ -e $0/go ]; do sleep .05; done; touch $0/one', str(RUN), stop=False)\nREQUESTS['long']=long\n")
            child.stdin.write(b'{"do":"long"}\n')
            child.stdin.flush()
            soon(lambda: (Path(run)/'began').exists())
            child.kill()
            child.wait(10)
            with open(Path(run)/'wsl-disk-manager.lock') as other:
                def free():
                    try:
                        fcntl.flock(other, fcntl.LOCK_EX | fcntl.LOCK_NB)
                    except BlockingIOError:
                        return False
                    return True
                self.assertFalse(free())
                (Path(run)/'go').touch()
                soon(free)
            self.assertTrue((Path(run)/'one').exists())

    def test_the_end_of_the_app_stops_the_work(self):
        child, _ = self.start("REQUESTS['slow']=lambda: [(beat(), time.sleep(.01)) for _ in range(3000)]\n")
        child.stdin.write(b'{"do":"slow"}\n')
        child.stdin.close()
        self.assertEqual('cancelled', json.loads(child.stdout.readline())['error'])
        self.assertEqual(0, child.wait(10))


class Programs(unittest.TestCase):
    """Real programs, but only the ones that a check started itself can be seen and ended."""
    def setUp(self):
        self.space, self.mine = fresh(), []
        base = tempfile.TemporaryDirectory()
        self.addCleanup(base.cleanup)
        self.place = Path(base.name).resolve()
        (self.place/'shop').mkdir()
        number = os.stat(self.place).st_dev
        self.space['attached'] = lambda image: ('sdx', f'{os.major(number)}:{os.minor(number)}', 0, IMAGE, 0)
        self.space['mounted'] = lambda number: []
        self.space['holding'] = lambda number: [Path('/proc')/str(one.pid) for one in self.mine if one.poll() is None]

    def start(self, *command, folder='shop', terminal=False):
        one = subprocess.Popen(command, cwd=self.place/folder, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
        self.mine.append(one)
        self.addCleanup(lambda: (one.kill(), one.wait(), one.stdin.close(), one.stdout.close()))
        return one

    def holders(self):
        return self.space['kept_by'](IMAGE)['programs']

    def test_a_program_is_named_with_its_folder_and_its_start(self):
        one = self.start('sleep', '60')
        found, = self.holders()
        self.assertEqual((one.pid, 'sleep', 'program', str(self.place/'shop')), tuple(found[key] for key in ('id', 'name', 'kind', 'place')))
        self.assertLess(abs(found['since'] - time.time()), 5)

    def test_a_program_ends_when_it_is_asked(self):
        first, second = self.start('sleep', '60'), self.start('sleep', '60')
        wanted = [item for item in self.holders() if item['id'] == first.pid]
        self.assertEqual([], self.space['end'](IMAGE, wanted)['programs'])
        self.assertEqual(-signal.SIGTERM, first.wait())
        self.assertIsNone(second.poll())  # Nobody asked for it.

    def test_only_podman_says_which_account_it_belongs_to(self):
        self.start('sleep', '60'), self.start('sleep', '60')
        first, second = self.holders()
        self.space['holders'] = lambda *_: [dict(first, kind='podman'), dict(second), dict(second, id=2**22 + 1, kind='podman')]  # The last one ended meanwhile.
        self.assertEqual([self.space['owner'](os.getuid()), None, None], [item.get('account') for item in self.holders()])

    def test_the_helper_of_podman_is_never_ended(self):
        one = self.start('sleep', '60')
        found = [dict(item, kind='podman') for item in self.holders()]
        self.space['kept_by'] = lambda image: dict(programs=found)
        self.assertEqual(found, self.space['end'](IMAGE, found, force=True, seconds=0)['programs'])
        time.sleep(0.2)
        self.assertIsNone(one.poll())

    def podman(self, command, containers=('web',)):
        """A helper of Podman that this test started, and a podman that does what command says."""
        one = self.start('sleep', '60')
        self.space['kept_by'] = lambda image: dict(programs=[dict(id=one.pid, start=self.space['begun'](Path('/proc')/str(one.pid))[1], name='catatonit', kind='podman', place='', since=0,
                                                                  containers=list(containers), account=self.space['owner'](os.getuid()))] if one.poll() is None else [])
        tool = self.place/'podman'
        tool.write_text(f'#!/bin/sh\necho "$@" "$USER" "$HOME" >{self.place}/asked\n{command}\n')
        tool.chmod(0o755)
        real = subprocess.Popen
        def begin(args, **options):  # Only the program is another one. Which account and which settings it gets stays as it is.
            options = {name: value for name, value in options.items() if os.getuid() == 0 or name not in ('user', 'group', 'extra_groups')}
            return real([str(tool) if args[0] == 'podman' else args[0], *args[1:]], **options)
        patch = mock.patch.object(self.space['subprocess'], 'Popen', begin)
        patch.start()
        self.addCleanup(patch.stop)
        return one, self.holders()[0]

    def test_podman_ends_its_helper_itself(self):
        one, seen = self.podman('')
        (self.place/'podman').write_text(f'#!/bin/sh\necho "$@" "$USER" "$HOME" >{self.place}/asked\necho stopped web\nkill {one.pid}\n')
        self.assertEqual(dict(program=None, said='stopped web'), self.space['end_podman'](IMAGE, seen))
        person = pwd.getpwuid(os.getuid())
        self.assertEqual(f'system migrate {person.pw_name} {person.pw_dir}\n', (self.place/'asked').read_text())

    def test_podman_that_does_not_end_is_named_with_its_words(self):
        one, seen = self.podman('echo cannot stop web >&2; exit 125')
        answer = self.space['end_podman'](IMAGE, seen)
        self.assertEqual((seen, 'cannot stop web'), (answer['program'], answer['said']))
        self.assertIsNone(one.poll())

    def test_a_container_that_started_after_the_question_is_not_stopped(self):
        _, seen = self.podman('')
        answer = self.space['end_podman'](IMAGE, dict(seen, containers=[]))
        self.assertEqual((['web'], ''), (answer['program']['containers'], answer['said']))
        self.assertFalse((self.place/'asked').exists())
        self.assertIsNone(self.space['end_podman'](IMAGE, dict(seen, start=1))['program'])  # Another program has its number now.
        self.assertFalse((self.place/'asked').exists())

    def test_one_that_stays_is_named_and_ends_only_by_force(self):
        one = self.start('sh', '-c', "trap '' TERM; echo ready; while :; do sleep 0.1; done")
        one.stdout.readline()
        self.assertEqual([one.pid], [item['id'] for item in self.space['end'](IMAGE, self.holders(), seconds=1)['programs']])
        self.assertIsNone(one.poll())
        self.assertEqual([], self.space['end'](IMAGE, self.holders(), force=True)['programs'])
        self.assertEqual(-signal.SIGKILL, one.wait())

    def test_a_shell_with_a_terminal_leaves_as_when_its_window_closes(self):
        own, its = os.openpty()
        one = subprocess.Popen(['setsid', '--ctty', '--wait', 'bash', '--norc', '--noprofile', '-i'], cwd=self.place, stdin=its, stdout=its, stderr=its)
        os.close(its)
        self.addCleanup(lambda: (one.kill(), one.wait(), os.close(own)))
        for _ in range(50):
            shells = [Path('/proc')/name for name in (Path('/proc')/str(one.pid)/f'task/{one.pid}/children').read_text().split()] or [Path('/proc')/str(one.pid)]
            if (shells[0]/'comm').read_text() == 'bash\n' and self.space['begun'](shells[0])[0]:
                break
            time.sleep(0.1)
        shell = shells[0]
        time.sleep(0.5)  # It has read its settings.
        self.space['holding'] = lambda number: [shell] if shell.exists() else []
        found = self.holders()
        self.assertEqual('terminal', found[0]['kind'])
        self.assertEqual([], self.space['end'](IMAGE, found, seconds=5)['programs'])

    def test_only_a_shell_that_waits_for_a_person_is_a_terminal(self):
        def kind(*command, terminal=1, name='bash'):
            (self.place/'cmdline').write_bytes(b''.join(part.encode() + b'\0' for part in command))
            return self.space['is_terminal'](self.place, name, terminal)
        for command in ('-bash',), ('bash', '--norc', '-i'), ('bash', '--init-file', '/opt/editor/start.sh'), ('zsh', '-il'):
            self.assertTrue(kind(*command), command)
        for command in ('bash', 'serve.sh'), ('bash', '-c', 'npm start'), ('bash', '-lc', 'npm start'), ('bash', '-e', 'serve.sh'):
            self.assertFalse(kind(*command), command)
        self.assertFalse(kind('-bash', terminal=0))
        self.assertFalse(kind('node', name='node'))

    def test_another_program_with_the_same_number_is_not_touched(self):
        one = self.start('sleep', '60')
        found = self.holders()
        self.assertEqual([], self.space['end'](IMAGE, [dict(found[0], start=found[0]['start'] - 1)])['programs'])
        self.assertIsNone(one.poll())
        self.space['kept_by'] = lambda image: dict(programs=[dict(found[0], start=found[0]['start'] - 1)])  # It ended right after the look, and its number is used again.
        self.space['end'](IMAGE, [dict(found[0], start=found[0]['start'] - 1)], seconds=0)
        time.sleep(0.2)
        self.assertIsNone(one.poll())


if __name__ == '__main__':
    unittest.main()
