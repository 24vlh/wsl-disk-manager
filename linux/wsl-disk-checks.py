"""Contract of the shared Linux disk helper. The same file is used in both projects."""
import contextlib
import importlib.util
import io
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import threading
import time
from types import SimpleNamespace
import unittest
from unittest import mock

HERE = Path(__file__).resolve().parent
HELPER = next(path for path in (HERE/'../scripts/disk/wsl-disk.py', HERE/'../desktop/wsl-disk.py', HERE/'wsl-disk.py') if path.is_file())
spec = importlib.util.spec_from_file_location('disk', HELPER)
disk = importlib.util.module_from_spec(spec)
sys.dont_write_bytecode = True
spec.loader.exec_module(disk)

REAL = {name: getattr(disk, name) for name in ('views', 'holders', 'run', 'PROC')}  # Before a check puts something else in their place.
IMAGE = '11111111-2222-4333-8444-555555555555'
OTHER = '99999999-2222-4333-8444-555555555555'
UUID = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee'
SIZE = 1 << 30
MOUNTS = '/mnt'
FILE = 'D:' + chr(92) + 'data.vhdx'  # A Windows path. The privacy check refuses real ones in the source.


def reply(code=0, out=b'', err=b''):
    return SimpleNamespace(returncode=code, stdout=out, stderr=err)


def soon(true):
    """Waits for what has to become true. A fixed time would be too short on a busy PC."""
    until = time.monotonic() + 60
    while not true():
        if time.monotonic() > until:
            raise AssertionError('It did not happen within a minute.')
        time.sleep(.02)


class Facts(dict):
    """Equal to an answer that has at least these facts."""
    def __eq__(self, other):
        return all(key in other and other[key] == value for key, value in self.items())


def name(folder, state, **more):
    """The answer about one folder name. A name that our own records explain has an image."""
    can = state in ('unfinished', 'left', 'returns')
    return Facts({**dict(folder=folder, state=state, sure='image' in more, removable=can, locked=False, files=[], line=None), **more})


class FakeView:
    """A mount namespace whose table changes with mount and umount."""

    def __init__(self, world, name, wsl=True, main=False, container=False, programs=()):
        self.world, self.name, self.wsl, self.main, self.container = world, name, wsl, main, container
        self.programs, self.path, self.process = list(programs), name, None
        self.keeps = self.linked = False  # A view of another account: the disk stays there for good, or goes along with ours.
        self.table = [('8:0' if not container else '0:50', '/', '/', 'ext4', True)]
        self.refuse = None

    def rows(self):
        """Through the text that Linux writes. In a container a mount can be without a source."""
        def name(part):
            return re.sub(r'[ \t\n\\]', lambda sign: '\\%03o' % ord(sign[0]), part)
        source = '' if self.container else '/dev/sdx'
        return disk.rows(''.join(f'71 60 {number} {name(root)} {name(folder)} rw,relatime shared:9 - {kind} {source} {"rw" if writes else "ro"}\n'
                                 for number, root, folder, kind, writes in self.table))

    def locked(self):
        return self.keeps or self.linked

    def stays(self, number):
        return self.container or self.keeps

    def run(self, *command):
        if command[0] == 'sync':
            return reply()
        self.world.log.append((self.name, *command[:1], command[-1]))
        if command[0] == 'umount':
            if self.refuse:
                return reply(32, err=self.refuse)
            row = next(row for row in reversed(self.table) if row[2] == command[-1])
            self.table.remove(row)
            for view in self.world.all if self.main else []:
                view.table = [other for other in view.table if not (view.linked and other[2] == row[2])]
        elif '--bind' in command:
            self.table.append(('8:16', '/part', command[-1], 'ext4', True))
        else:
            if self.world.refuse_mount == self.name:
                return reply(32, err=b'mount: wrong fs type')
            self.table.append(('8:16', '/', command[-1], 'ext4', self.world.writable))
        return reply()


class World(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        os.chmod(self.root, 0o755)
        (self.root/'etc').mkdir()
        (self.root/'run').mkdir()
        self.now = self.root/'proc/sys/kernel/random/boot_id'
        self.now.parent.mkdir(parents=True)
        self.now.write_text('first\n')
        self.book, self.conf = self.root/'etc/wsl-disks.json', self.root/'etc/wsl.conf'
        self.program, self.unit = self.root/'usr/wsl-disk.py', self.root/'systemd/wsl-disks.service'
        self.table, self.names = self.root/'etc/fstab', self.root/'etc/wsl-disk-names.json'
        self.log, self.refuse_mount, self.writable = [], None, True
        self.main = FakeView(self, 'normal', main=True)
        self.admin = FakeView(self, 'administrator')
        self.all = [self.main, self.admin]
        self.data = {'TYPE': 'ext4', 'UUID': UUID, 'LABEL': 'data'}
        self.here, self.busy, self.other = ('sdb', '8:16', '7', IMAGE, SIZE), [], False
        self.marker, self.blank, self.lockable, self.locked, self.owned = None, True, True, set(), {'/afs', '/systemd'}
        self.marks, self.absent, self.commands = dict(errors=0, stops=False), set(), []
        for name, value in dict(ROOT=self.root, TABLE=self.table, RUN=self.root/'run', SYSTEMD=self.root/'no-systemd',
                                PROC=self.root/'proc', BOOK=self.book, NAMES=self.names, CONF=self.conf, PROGRAM=self.program, UNIT=self.unit,
                                WANTED=self.root/'systemd/sysinit.target.wants/wsl-disks.service',
                                views=lambda: list(self.all), superblock=lambda device: dict(self.marks),
                                holders=self.holders,
                                attached=lambda image: self.here if image == IMAGE else ('sdz', '8:99', '9', image, 1) if image == self.marker else None,
                                check_device=lambda found, capacity: '/no/device', blank=lambda device: self.blank, probe=lambda device: dict(self.data),
                                free=lambda device: not self.other and not self.places(),
                                devices=lambda: [self.here] if self.here else [], born=lambda folder: 5,
                                shutil=SimpleNamespace(which=lambda program: None if program in self.absent else '/usr/bin/' + program),
                                seal=self.seal, locked=lambda path: '/' + str(path.relative_to(self.root)) in self.locked, run=self.answer).items():
            patch = mock.patch.object(disk, name, value)
            patch.start()
            self.addCleanup(patch.stop)

    def holders(self, number, places=(), stuck=None):
        """Like the real list: open files first, then the views that keep the disk. The real one has checks of its own."""
        shown = [(name, 'program') for name in self.busy] + [(view.programs[0], 'podman' if 'catatonit' in view.programs[0] else 'container' if view.container else 'program')
                                                             for view, _ in places if view.programs and (view.stays(number) or view is stuck and not view.wsl)]
        return [dict(id=int(name.partition('(')[2][:-1]), name=name.partition(' ')[0], kind=kind, **(dict(words='Podman has it.') if kind == 'podman' else {})) for name, kind in dict.fromkeys(shown)]

    def answer(self, *command, **_):
        """rpm and dpkg know the owned folders. Everything else just works."""
        self.commands.append(command)
        if command[0] == 'tune2fs' and self.marks.get('locked'):
            return reply(1, err=b'tune2fs: Read-only file system')
        return reply(1) if command[0] in ('rpm', 'dpkg') and command[-1] not in self.owned else reply()

    def seal(self, folder, wanted):
        if self.lockable:
            (self.locked.add if wanted else self.locked.discard)(folder)
        return self.lockable

    def places(self):
        return [(view.name, row[2]) for view in self.all for row in view.table if row[0] == '8:16']

    def connect(self, folder='/data', uuid=UUID, *auto):
        return disk.connect(IMAGE, SIZE, folder, uuid, *auto)

    def left(self):
        """Everything of ours that remains in Linux."""
        return [str(path.relative_to(self.root)) for path in sorted(self.root.rglob('*'))
                if not path.is_dir() and path.parts[len(self.root.parts)] not in ('proc', 'run') and path != self.table]

    @contextlib.contextmanager
    def refused(self, code, text=''):
        with self.assertRaises(disk.Refusal) as caught:
            yield caught
        self.assertEqual(caught.exception.code, code)
        self.assertIn(text, caught.exception.message)


class Connecting(World):
    def test_mounts_for_normal_and_administrator_programs(self):
        self.assertEqual(self.connect()['state'], 'connected')
        self.assertEqual(self.places(), [('normal', '/data'), ('administrator', '/data')])
        self.assertTrue((self.root/'data').is_dir())

    def test_one_marked_rule_that_never_blocks_start(self):
        self.table.write_text('# mine\nLABEL=x /x ext4 defaults 0 0')
        self.connect()
        lines = self.table.read_text().splitlines()
        self.assertEqual(lines[:2], ['# mine', 'LABEL=x /x ext4 defaults 0 0'])
        source, folder, kind, options, dump, check = lines[2].split()
        self.assertEqual((source, folder, kind, dump, check), ('UUID=' + UUID, '/data', 'ext4', '0', '0'))
        self.assertIn('nofail', options.split(','))
        self.assertNotIn('noauto', options.split(','))
        self.assertIn('x-wsl-disk=' + IMAGE, options.split(','))

    def test_repeating_changes_nothing(self):
        self.connect()
        before = self.table.read_text()
        self.log.clear()
        self.connect()
        self.assertEqual((self.log, self.table.read_text()), ([], before))

    def test_its_rule_keeps_its_place(self):
        self.connect()
        with open(self.table, 'a') as file:
            file.write('/data/www /www none bind 0 0')
        self.connect('/data', UUID, 'on')
        self.table.write_text(self.table.read_text().replace('nosuid,', ''))
        self.connect()
        first, last = self.table.read_text().splitlines()
        self.assertIn('nosuid,', first)
        self.assertEqual(last, '/data/www /www none bind 0 0')

    def test_a_folder_bound_elsewhere_is_no_obstacle(self):
        self.connect()
        self.main.table.append(('8:16', '/www', '/var/www', 'ext4', True))
        self.assertEqual(self.connect()['state'], 'connected')
        self.admin.table = self.admin.table[:1]
        self.connect()
        self.assertEqual(len(self.places()), 3)
        self.main.table = [row for row in self.main.table if row[2] != '/data']
        self.admin.table = self.admin.table[:1]
        with self.refused('elsewhere', '/var/www'):
            self.connect()

    def test_attached_but_not_mounted_after_a_restart(self):
        self.connect()
        for view in self.all:
            view.table = view.table[:1]
        self.connect()
        self.assertEqual(len(self.places()), 2)

    def test_adds_a_missing_view_only(self):
        self.connect()
        self.admin.table = self.admin.table[:1]
        (self.root/'data/file').write_text('seen through the mount')
        self.log.clear()
        self.connect()
        self.assertEqual(self.log, [('administrator', 'mount', '/data')])

    def test_replaces_an_entry_wrapped_in_comments(self):
        self.table.write_text(f'# BEGIN WSL disk web\nUUID={UUID} /data ext4 noauto,nofail 0 0\n# END WSL disk web\n# mine\n')
        self.connect()
        text = self.table.read_text()
        self.assertTrue(text.startswith('UUID=') and text.endswith('\n# mine\n'))
        self.assertNotIn('noauto', text)

    def test_moves_its_own_rule_to_a_new_folder(self):
        self.connect()
        disk.disconnect(IMAGE, SIZE)
        self.connect('/srv/new')
        self.assertEqual(self.table.read_text().count(IMAGE), 1)
        for view in self.all:
            view.table.pop()  # WSL attached the disk again, but nobody mounted it.
        self.connect('/data')
        self.assertEqual(((self.root/'srv/new').exists(), self.locked), (False, {'/data'}))

    def test_no_file_can_land_under_the_disk(self):
        (self.root/'data').mkdir(mode=0o777)
        os.chmod(self.root/'data', 0o777)
        self.lockable = False
        with self.refused('folder', 'must belong to root'):
            self.connect()
        self.lockable = True
        self.connect()  # Locked, so it does not matter who owns the folder.
        self.assertEqual(self.locked, {'/data'})
        disk.disconnect(IMAGE, SIZE)
        self.assertEqual((self.locked, (self.root/'data').exists()), (set(), False))

    def test_a_file_that_arrives_before_the_lock_stops_it(self):
        (self.root/'data').mkdir()
        def seal(folder, wanted):
            if wanted:
                (self.root/'data/new').write_text('keep')
            return self.seal(folder, wanted)
        with mock.patch.object(disk, 'seal', seal), self.refused('occupied', 'files'):
            self.connect()
        self.assertEqual((self.places(), self.locked, (self.root/'data/new').exists()), ([], set(), True))

    def test_keeps_a_rule_someone_else_wrote(self):
        for line in (f'UUID={UUID} /elsewhere ext4 noauto 0 0', 'LABEL=data /elsewhere ext4 defaults 0 0', '/dev/sdz /data ext4 defaults 0 0',
                     f'/dev/disk/by-uuid/{UUID} /elsewhere ext4 defaults 0 0'):
            self.table.write_text('# first\n' + line + '\n')
            with self.refused('fstab', 'Line 2'):
                self.connect()
            self.assertEqual((self.places(), self.table.read_text()), ([], '# first\n' + line + '\n'))

    def test_a_folder_of_another_connected_disk_is_refused(self):
        self.table.write_text(disk.new_rule(OTHER, OTHER, '/data'))
        with self.refused('occupied', 'Disconnect it first'):
            self.connect()
        self.assertEqual(self.places(), [])

    def test_failed_mount_leaves_nothing_behind(self):
        self.refuse_mount = 'administrator'
        with self.refused('mount', 'wrong fs type'):
            self.connect('/srv/deep/data')
        self.assertEqual((self.places(), self.table.exists(), (self.root/'srv').exists(), self.locked), ([], False, False, set()))

    def test_read_only_mount_is_undone(self):
        self.writable = False
        with self.refused('readonly'):
            self.connect()
        self.assertEqual(self.places(), [])

    def test_refuses_the_wrong_or_unusable_disk(self):
        with self.refused('filesystem'):
            self.connect(uuid=OTHER)
        self.data = {}
        with self.refused('blank'):
            self.connect()
        self.data = {'PTTYPE': 'gpt'}
        with self.refused('filesystem'):
            self.connect()
        self.here = None
        with self.refused('missing'):
            self.connect()

    def test_refuses_a_disk_that_another_distribution_uses(self):
        self.other = True
        with self.refused('other'):
            self.connect()
        self.assertEqual(self.places(), [])

    def test_refuses_a_folder_with_content_or_another_mount(self):
        (self.root/'data').mkdir()
        (self.root/'data/file').write_text('keep')
        with self.refused('occupied', 'files'):
            self.connect()
        self.main.table.append(('0:9', '/', '/srv/data', 'tmpfs', True))
        for folder in ('/srv', '/srv/data', '/srv/data/sub'):
            with self.assertRaises(disk.Refusal):
                self.connect(folder)

    def test_refuses_system_folders_links_and_shared_folders(self):
        for folder in ('/', '/etc/x', '/home' + '/x', '/mnt', '/mnt' + '/c', '/mnt' + '/wsl/x', 'data', '/a/../b', '/a b', '/a//b', '/.x', '/srv'):
            with self.refused('path'):
                self.connect(folder)
        os.symlink('/tmp', self.root/'link')
        with self.refused('folder'):
            self.connect('/link/data')
        (self.root/'open').mkdir()
        os.chmod(self.root/'open', 0o777)
        with self.refused('folder'):
            self.connect('/open/data')


class Locking(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        (self.root/'data').mkdir()

    def test_changes_one_flag_of_the_folder_itself(self):
        os.symlink('data', self.root/'link')
        flags = [0x80000]
        def ioctl(handle, request, value):
            if request == 0x80086601:
                return disk.struct.pack('i4x', flags[-1])
            flags.append(disk.struct.unpack('i4x', value)[0])
        with self.copy(self.root), mock.patch.object(disk.fcntl, 'ioctl', ioctl):
            self.assertEqual((disk.seal('/data', True), disk.seal('/data', True), disk.seal('/data', False)), (True,) * 3)
            self.assertEqual(flags, [0x80000, 0x80010, 0x80000])
            self.assertEqual((disk.seal('/link', True), disk.seal('/none', True)), (False, False))
            self.assertEqual(len(flags), 3)

    def test_finds_files_under_the_disk(self):
        with self.copy(self.root):
            self.assertFalse(disk.hidden('/data'))
            (self.root/'data/early').write_text('keep')
            self.assertTrue(disk.hidden('/data'))
            self.assertFalse(disk.hidden('/none'))

    def test_works_without_a_copy_of_the_root_mount(self):
        with self.copy(None):
            self.assertEqual((disk.seal('/data', True), disk.hidden('/data')), (False, False))

    @contextlib.contextmanager
    def copy(self, root):
        """Only root can copy a mount, so the kernel's answer is replaced by the folder itself."""
        import ctypes
        def syscall(number, _, path, flags):
            self.assertEqual((number, flags & 1), (428, 1))
            return os.open(root, os.O_RDONLY | os.O_DIRECTORY) if root else -1
        with mock.patch.object(ctypes, 'CDLL', lambda *_, **__: SimpleNamespace(syscall=syscall)):
            yield


class Damaged(World):
    """ext4 goes on writing after an error unless the disk says otherwise, and each write can damage more."""

    def test_the_disk_is_protected_before_it_is_mounted(self):
        order = []
        with mock.patch.object(disk, 'protect', side_effect=lambda device: order.append(len(self.places())) or []):
            self.connect()
        self.assertEqual(order, [0])
        self.assertEqual(disk.protect('/no/device'), [])
        self.assertIn(('tune2fs', '-e', 'remount-ro', '/no/device'), self.commands)

    def test_a_connected_disk_is_left_alone(self):
        self.connect()
        self.commands.clear()
        self.connect()
        self.assertNotIn('tune2fs', [command[0] for command in self.commands])

    def test_a_protected_disk_is_not_written_to_again(self):
        self.marks['stops'] = True
        self.assertEqual(self.connect()['notes'], [])
        self.assertNotIn('tune2fs', [command[0] for command in self.commands])

    def test_a_refused_connection_changes_nothing_on_the_disk(self):
        (self.root/'data').mkdir(mode=0o755)
        (self.root/'data/file').touch()
        with self.refused('occupied'):
            self.connect()
        self.assertNotIn('tune2fs', [command[0] for command in self.commands])

    def test_it_connects_without_protection_and_says_so(self):
        for absent, marks, text in (({'tune2fs'}, {}, 'tune2fs is missing'), (set(), dict(locked=True), 'Read-only file system')):
            self.absent = absent
            self.marks.update(marks)
            result = self.connect()
            self.assertEqual((result['state'], len(result['notes'])), ('connected', 1))
            self.assertIn(text, result['notes'][0])
            disk.disconnect(IMAGE, SIZE)

    def test_earlier_errors_are_told_and_the_files_stay_reachable(self):
        self.marks.update(errors=3, stops=True)
        result = self.connect()
        self.assertEqual(result['state'], 'connected')
        self.assertEqual(result['notes'], [disk.damage(3)])
        shown = disk.status([])['disks'][0]
        self.assertEqual((shown['state'], shown['errors'], shown['problem']), ('connected', 3, disk.damage(3)))

    def test_a_disk_that_stopped_after_an_error_says_why(self):
        # What the kernel writes for such a disk: up to 6.14, from 6.15 on, and after the drive went away.
        for options in ('ro,discard,errors=remount-ro', 'rw,discard,errors=remount-ro,emergency_ro', 'rw,discard,errors=remount-ro,shutdown'):
            with self.subTest(options):
                self.marks['errors'] = 0
                self.connect()
                self.marks['errors'] = 1
                for view in self.all:
                    view.table = [*(row for row in view.table if row[0] != '8:16'),
                                  *disk.rows(f'71 60 8:16 / /data rw,relatime shared:9 - ext4 /dev/sdb {options}\n')]
                shown = disk.status([])['disks'][0]
                self.assertIn('takes no more changes', shown['problem'])
                with self.refused('readonly', 'takes no more changes'):
                    self.connect()
                self.assertEqual(disk.disconnect(IMAGE, SIZE)['state'], 'attached')

    def test_errors_are_told_also_while_the_disk_is_not_connected(self):
        self.marks['errors'] = 2
        shown = disk.status([IMAGE])['disks'][0]
        self.assertEqual((shown['state'], shown['errors'], shown['problem']), ('attached', 2, disk.damage(2)))

    def test_a_healthy_disk_says_nothing(self):
        self.assertEqual(self.connect()['notes'], [])
        self.assertEqual([disk.status([])['disks'][0][key] for key in ('errors', 'problem')], [0, None])


class Disconnecting(World):
    def setUp(self):
        super().setUp()
        self.table.write_text('# mine\n')
        self.connect()
        self.log.clear()

    def disconnect(self):
        return disk.disconnect(IMAGE, SIZE)

    def test_removes_mounts_rule_and_empty_folder(self):
        self.assertEqual(self.disconnect(), dict(state='attached', folder='/data', kept=[], lines=[], auto=False, notes=[], names=[name('/data', 'free')]))
        self.assertEqual((self.places(), self.table.read_text(), (self.root/'data').exists()), ([], '# mine\n', False))
        self.assertEqual(self.left(), [])

    def test_copy_kept_by_a_service_is_unmounted_first(self):
        service = FakeView(self, 'service', wsl=False, programs=['cron (9)'])
        service.table.append(('8:16', '/', '/data', 'ext4', True))
        self.all.append(service)
        self.disconnect()
        self.assertEqual([entry[0] for entry in self.log], ['service', 'administrator', 'normal'])

    def test_open_file_names_the_program_and_changes_nothing(self):
        self.busy = ['vim (12)', 'bash (7)', 'vim (12)']
        before = self.table.read_text()
        with self.refused('busy', 'vim (12), bash (7).') as caught:
            self.disconnect()
        self.assertEqual(caught.exception.facts, dict(programs=[dict(id=12, name='vim', kind='program'), dict(id=7, name='bash', kind='program')]))
        self.assertEqual((self.log, self.table.read_text(), len(self.places())), ([], before, 2))
        self.busy = []
        self.disconnect()

    def test_container_volume_is_not_pulled_away(self):
        box = FakeView(self, 'box', wsl=False, container=True, programs=['nginx (40)'])
        box.table.append(('8:16', '/www', '/srv/www', 'ext4', True))
        self.all.append(box)
        with self.refused('busy', 'nginx (40)') as caught:
            self.disconnect()
        self.assertEqual((self.log, caught.exception.facts), ([], dict(programs=[dict(id=40, name='nginx', kind='container')])))

    def test_the_helper_of_podman_is_named_before_anything_changes(self):
        helper = FakeView(self, 'helper', wsl=False, programs=['catatonit (1067)'])
        helper.keeps = True
        helper.table.append(('8:16', '/', '/data', 'ext4', True))
        self.all.append(helper)
        with self.refused('busy', 'Podman has it.') as caught:
            self.disconnect()
        self.assertEqual((self.log, caught.exception.facts), ([], dict(programs=[dict(id=1067, name='catatonit', kind='podman', words='Podman has it.')])))
        self.assertEqual(caught.exception.message, 'Podman has it.')
        helper.keeps, helper.linked = False, True
        self.assertEqual(self.disconnect()['state'], 'attached')
        self.assertEqual([entry[0] for entry in self.log], ['administrator', 'normal'])

    def test_a_linked_copy_that_stays_all_the_same_undoes_everything(self):
        view = FakeView(self, 'odd', wsl=False)
        view.linked = True
        view.table.append(('8:16', '/', '/elsewhere', 'ext4', True))
        self.all.append(view)
        with self.refused('busy', '/elsewhere'):
            self.disconnect()
        self.assertEqual(sorted(self.places()), [('administrator', '/data'), ('normal', '/data'), ('odd', '/elsewhere')])

    def test_a_service_that_does_not_let_go_is_in_the_list_too(self):
        service = FakeView(self, 'service', wsl=False, programs=['cron (9)'])
        service.table.append(('8:16', '/', '/data', 'ext4', True))
        service.refuse = b'umount: /data: target is busy.'
        self.all.append(service)
        with self.refused('busy', 'In use by cron (9).') as caught:
            self.disconnect()
        self.assertEqual(caught.exception.facts, dict(programs=[dict(id=9, name='cron', kind='program')]))

    def test_late_failure_mounts_everything_again(self):
        self.main.refuse = b'umount: /data: target is busy.'
        with self.refused('busy', 'target is busy'):
            self.disconnect()
        self.assertEqual(sorted(self.places()), [('administrator', '/data'), ('normal', '/data')])
        self.assertIn(IMAGE, self.table.read_text())

    def test_another_distribution_may_still_use_it(self):
        # Refusing here would leave two distributions waiting for each other.
        self.other = True
        self.assertEqual(self.disconnect()['state'], 'shared')
        self.assertEqual((self.places(), self.table.read_text()), ([], '# mine\n'))

    def test_a_slow_unmount_is_undone_like_a_failed_one(self):
        plain = self.main.run

        def slow(*command):
            if command[0] == 'umount':
                raise subprocess.TimeoutExpired(command, 60)
            return plain(*command)
        with mock.patch.object(self.main, 'run', slow), self.refused('busy', 'more than 60 seconds'):
            self.disconnect()
        self.assertEqual(sorted(self.places()), [('administrator', '/data'), ('normal', '/data')])

    def test_a_disk_that_still_writes_stays_as_it_is(self):
        plain = self.main.run

        def slow(*command):
            if command[0] == 'sync':
                raise subprocess.TimeoutExpired(command, 60)
            return plain(*command)
        with mock.patch.object(self.main, 'run', slow), self.refused('busy', 'still writing'):
            self.disconnect()
        self.assertEqual(sorted(self.places()), [('administrator', '/data'), ('normal', '/data')])
        self.assertNotIn('umount', [entry[1] for entry in self.log])

    def test_a_lost_write_is_told_and_does_not_block(self):
        plain, code, error = self.main.run, 1, b"sync: error syncing '/data': Input/output error"

        def failing(*command):
            return reply(code, err=error) if command[0] == 'sync' else plain(*command)
        with mock.patch.object(self.main, 'run', failing):
            self.main.refuse = b'target is busy'
            with self.refused('busy', 'Input/output error'):  # Linux reports it only once, so a refusal carries it too.
                self.disconnect()
            self.main.refuse = None
            answer = self.disconnect()
            self.assertEqual((answer['state'], self.places(), len(answer['notes'])), ('attached', [], 1))
            self.assertIn('Input/output error', answer['notes'][0])
            # A container without sync, or a program that just ended, says nothing about the disk.
            for code, error in (127, b'nsenter: failed to execute sync: No such file'), (1, b'nsenter: cannot open /proc/9/ns/mnt: No such file'):
                self.connect()
                self.assertEqual(self.disconnect()['notes'], [])

    def test_bind_mounts_go_first(self):
        self.main.table.append(('8:16', '/part', '/www', 'ext4', True))
        self.disconnect()
        self.assertEqual((self.log[0], self.places()), (('normal', 'umount', '/www'), []))

    def test_a_mount_inside_another_goes_before_it(self):
        self.main.table += [('8:16', '/one', '/www', 'ext4', True), ('8:16', '/two', '/www/files', 'ext4', True)]
        self.disconnect()
        self.assertEqual([entry[2] for entry in self.log[:2]], ['/www/files', '/www'])

    def test_folders_made_on_the_way_go_too(self):
        self.disconnect()
        (self.root/'srv').mkdir()
        for used in (False, True):
            self.connect('/srv/deep/er/data')
            self.connect('/srv/deep/er/data')  # Connecting again must not forget them.
            if used:
                (self.root/'srv/deep/mine').write_text('keep')
            self.assertEqual(self.disconnect()['kept'], [])
            self.assertEqual(((self.root/'srv/deep').exists(), (self.root/'srv/deep/er').exists()), (used, False))
        self.assertTrue((self.root/'srv').exists())

    def test_folder_with_content_is_kept(self):
        (self.root/'data/file').write_text('keep')
        self.assertEqual(self.disconnect()['kept'], ['/data'])
        self.assertTrue((self.root/'data/file').exists())

    def test_cleans_up_when_wsl_lost_the_disk(self):
        for view in self.all:
            view.table = view.table[:1]
        self.here = None
        self.assertEqual(self.disconnect()['state'], 'detached')
        self.assertEqual((self.table.read_text(), (self.root/'data').exists()), ('# mine\n', False))

    def test_reports_a_rule_someone_else_wrote(self):
        self.table.write_text(f'UUID={UUID} /data ext4 defaults 0 0\n')
        self.assertEqual(self.disconnect()['lines'], [1])
        self.assertIn('defaults', self.table.read_text())

    def test_repeating_is_harmless(self):
        self.disconnect()
        self.assertEqual(self.disconnect()['state'], 'attached')


class Names(World):
    """Folder names that a disk reserved. None may stay behind without a word."""

    def look(self, *known):
        """Only reading. Nothing in Linux may be different afterwards."""
        def all():
            return [(str(path), path.lstat().st_mtime_ns, path.read_bytes() if path.is_file() else b'') for path in sorted(self.root.rglob('*'))], set(self.locked)
        before = all()
        found = disk.name_list(known)['names']
        self.assertEqual(all(), before)
        return found

    def folder(self, name, lock=False):
        (self.root/name[1:]).mkdir(parents=True)
        (self.locked.add if lock else self.locked.discard)(name)

    def test_a_connected_disk_uses_its_name(self):
        self.connect()
        self.assertEqual(self.look(), [name('/data', 'used', image=IMAGE)])
        with self.refused('busy', 'Disconnect it first'):
            disk.free_name('/data')
        self.assertEqual(len(self.places()), 2)

    def test_the_name_is_written_down_before_the_folder_exists(self):
        real, seen = Path.mkdir, []
        def mkdir(path, *args, **more):
            if path == self.root/'data':
                seen.append(self.names.exists() and self.program.exists())
            return real(path, *args, **more)
        with mock.patch.object(Path, 'mkdir', mkdir):
            self.connect()
        self.assertEqual(seen, [True])

    def test_a_failed_connection_reserves_nothing(self):
        self.refuse_mount = 'administrator'
        with self.refused('mount'):
            self.connect('/srv/data')
        self.assertEqual((self.left(), self.look()), ([], []))

    def test_an_interrupted_one_is_reported_and_only_an_action_ends_it(self):
        def stopped():
            disk.install(True)
            disk.reserve('/data', 1, IMAGE)
            self.folder('/data', lock=True)
        for end in (lambda: (disk.finish(), disk.tidy()), lambda: disk.free_name('/data'), lambda: disk.disconnect(IMAGE, SIZE),
                    lambda: (self.connect('/other'), disk.disconnect(IMAGE, SIZE))):
            stopped()
            self.assertEqual(self.look(), [name('/data', 'unfinished', image=IMAGE, locked=True, born=5, by='tool', why='ours')])
            end()
            self.assertEqual((self.look(), self.left(), (self.root/'data').exists()), ([], [], False))
        stopped()
        self.assertEqual(disk.disconnect(IMAGE, SIZE)['names'], [name('/data', 'free')])

    def test_a_folder_with_files_is_shown_and_never_removed(self):
        self.connect()
        for number in range(7):
            (self.root/f'data/file{number}').write_text('keep')
        answer = disk.disconnect(IMAGE, SIZE)
        found = name('/data', 'files', image=IMAGE, files=[f'file{number}' for number in range(5)], count=7, folders=0, size=28, complete=True, why='files')
        self.assertEqual((answer['kept'], answer['names']), (['/data'], [found]))
        self.assertEqual((self.look(), disk.free_name('/data')['state']), ([found], 'files'))
        disk.finish()
        self.assertEqual(len(list((self.root/'data').iterdir())), 7)
        self.assertFalse(self.program.exists())  # Nothing is left to do for the start step.
        for file in (self.root/'data').iterdir():
            file.unlink()
        self.assertEqual(self.look()[0]['state'], 'unfinished')
        self.assertEqual((disk.free_name('/data')['state'], self.left(), self.look()), ('free', [], []))

    def test_something_else_in_place_of_the_folder_is_kept(self):
        self.connect()
        (self.root/'data').rmdir()
        (self.root/'data').write_text('mine')
        self.assertEqual(disk.disconnect(IMAGE, SIZE)['names'][0]['state'], 'files')
        self.assertEqual((disk.free_name('/data')['state'], (self.root/'data').read_text()), ('files', 'mine'))

    def test_leftovers_of_an_earlier_version_are_found_and_freed(self):
        for folder in ('/gone', '/srv/deep', '/srv/deeper/still'):
            self.folder(folder, lock=True)
        self.folder('/old')
        self.folder(MOUNTS + '/old')
        self.table.write_text(f'# mine\nUUID={UUID} /line ext4 nofail,x-wsl-disk={OTHER} 0 0\n')
        self.assertEqual(sorted(self.look(), key=lambda item: item['folder']), [
            name('/gone', 'left', locked=True, born=5, by='earlier', why='locked'), name('/line', 'left', image=OTHER, by='tool'),
            name(MOUNTS + '/old', 'left', born=5, by='unknown', why='empty'),
            name('/old', 'left', born=5), name('/srv/deep', 'left', locked=True, born=5), name('/srv/deeper/still', 'left', locked=True, born=5)])
        disk.finish()
        disk.tidy()
        self.assertEqual(len(self.look()), 6)  # Someone else may need such a folder. Only a person's choice frees it.
        while found := self.look():  # /srv/deeper itself becomes visible as soon as it is empty.
            for item in found:
                self.assertEqual(disk.free_name(item['folder'])['state'], 'free')
        self.assertEqual((self.look(), self.left(), self.table.read_text(), (self.root/'srv').exists()), ([], [], '# mine\n', True))

    def test_only_an_empty_folder_of_root_without_another_reason_is_probable(self):
        reasons = {'/file': 'files', '/shared': 'owner', '/snap': 'system', '/afs': 'system', '/owned': 'package', '/unit-x': 'unit', '/other': 'other',
                   MOUNTS + '/c': 'system', MOUNTS + '/wsl': 'system', '/etc': 'files', '/srv': 'system', '/none': 'gone', '/ruled': 'line'}
        for folder in ('/plain', '/lost+found', '/deep/er', '/link/target', '/srv', *(set(reasons) - {'/other', '/etc', '/none', '/srv'})):
            self.folder(folder)
        self.owned.add('/owned')
        (self.root/'file/one').write_text('mine')
        os.chmod(self.root/'shared', 0o777)
        (self.root/'etc/systemd/system').mkdir(parents=True)
        (self.root/'etc/systemd/system/unit\\x2dx.automount').write_text('')
        os.symlink('plain', self.root/'other')
        self.table.write_text('LABEL=x /ruled ext4 noauto 0 0\n')
        self.assertEqual([item['folder'] for item in self.look()], ['/plain'])
        # A folder that a person adds is always answered, with the reason if it cannot go.
        for folder, why in reasons.items():
            with self.subTest(folder=folder):
                item = next(item for item in self.look(folder) if item['folder'] == folder)
                self.assertEqual((item['why'], item['removable'], bool(item['message'])), (why, False, True))
                with self.refused('fstab') if why == 'line' else contextlib.nullcontext():
                    disk.free_name(folder)
                self.assertEqual(os.path.lexists(self.root/folder[1:]), why != 'gone')

    def test_a_person_can_add_a_folder(self):
        self.folder('/deep/er/still')
        self.assertEqual(self.look(), [])
        for text in ('/deep/er/still', '//deep/er/still/', '/deep/x/../er/still'):
            self.assertEqual(self.look(text), [name('/deep/er/still', 'left', why='empty')], text)
        self.assertEqual(self.look('deep')[0]['state'], 'unknown')
        self.assertEqual(disk.free_name('/deep/er/still/')['state'], 'free')
        self.assertEqual(((self.root/'deep/er/still').exists(), (self.root/'deep/er').exists()), (False, True))

    def test_how_much_is_in_a_folder(self):
        (self.root/'data/sub/empty').mkdir(parents=True)
        (self.root/'data/one').write_text('12345')
        (self.root/'data/sub/two').write_text('678')
        self.assertEqual(self.look('/data'), [name('/data', 'files', files=['one', 'sub'], count=4, folders=2, size=8, complete=True)])
        with mock.patch.object(disk.time, 'monotonic', side_effect=range(0, 100, 2)):
            self.assertFalse(disk.name_state('/data')['complete'])

    def test_without_a_clear_answer_about_the_package_it_is_not_removable(self):
        self.folder('/plain')
        for answer in (reply(2, err=b'locked'), subprocess.TimeoutExpired('rpm', 30)):
            with mock.patch.object(disk, 'run', side_effect=answer if isinstance(answer, Exception) else None, return_value=answer):
                self.assertEqual(disk.name_list()['names'], [])
                self.assertEqual((disk.name_state('/plain')['why'], disk.name_state('/plain')['removable']), ('unclear', False))

    def test_a_file_that_arrives_before_freeing_is_safe(self):
        self.folder('/plain')
        self.assertEqual(self.look()[0]['state'], 'left')
        real = disk.remove_folder
        def late(path, made):
            (self.root/'plain/new').write_text('mine')
            return real(path, made)
        with mock.patch.object(disk, 'remove_folder', late):
            self.assertEqual(disk.free_name('/plain')['state'], 'files')
        self.assertEqual((self.root/'plain/new').read_text(), 'mine')

    def test_a_disk_without_a_record_can_be_taken_over_or_disconnected(self):
        for takes_over in (True, False):
            self.folder('/other')
            for view in self.all:
                view.table.append(('8:16', '/', '/other', 'ext4', True))
            self.assertEqual(self.look(), [name('/other', 'used', image=IMAGE, sure=False)])
            if takes_over:
                self.assertEqual(self.connect('/other')['state'], 'connected')
                self.assertEqual(self.look(), [name('/other', 'used', image=IMAGE)])
                self.assertIn('x-wsl-disk=' + IMAGE, self.table.read_text())
            self.assertEqual(disk.disconnect(IMAGE, SIZE)['names'], [name('/other', 'free')])
            self.assertEqual(((self.root/'other').exists(), self.places(), self.left()), (False, [], []))

    def test_a_line_of_someone_else_stays(self):
        self.table.write_text('# mine\nLABEL=x /x ext4 defaults 0 0\n')
        self.assertEqual(self.look('/x'), [name('/x', 'line', line=2, why='line')])
        with self.refused('fstab', 'Line 2'):
            disk.free_name('/x')
        self.assertEqual(self.table.read_text(), '# mine\nLABEL=x /x ext4 defaults 0 0\n')

    def test_a_name_comes_back_with_auto_mount_until_it_is_freed(self):
        self.connect('/data', UUID, 'on', FILE)
        self.assertEqual(disk.disconnect(IMAGE, SIZE)['names'], [name('/data', 'returns', image=IMAGE)])
        self.assertEqual((disk.free_name('/data')['state'], self.left()), ('free', []))

    def test_a_free_name_that_a_new_disk_cannot_use_says_why(self):
        self.connect('/srv/data')
        (self.root/'srv/other').mkdir()
        os.chmod(self.root/'srv', 0o777)
        answer = disk.disconnect(IMAGE, SIZE)
        self.assertEqual((answer['state'], answer['names'][0]['state']), ('attached', 'refused'))
        self.assertIn('owned by root', answer['names'][0]['message'])

    def test_a_proof_that_fails_does_not_undo_the_disconnect(self):
        self.connect()
        with mock.patch.object(disk, 'name_state', side_effect=OSError('no answer')):
            answer = disk.disconnect(IMAGE, SIZE)
        self.assertEqual((answer['state'], answer['names']), ('attached', [name('/data', 'unknown', message='no answer')]))
        self.assertEqual((self.places(), self.left()), ([], []))

    def test_a_damaged_list_of_names_stops_nothing(self):
        for text in ('{', '[]', '{"names": [{}]}', '{"names": [5]}'):
            self.connect()
            self.names.write_text(text)
            self.assertEqual(disk.disconnect(IMAGE, SIZE)['names'], [name('/data', 'free')], text)
            self.assertEqual(self.look(), [])

    def test_other_drives_are_never_looked_at(self):
        self.folder('/net2')
        self.folder('/plain')
        self.main.table.append(('0:99', '/', '/net2', 'nfs4', True))
        real, touched = os.scandir, []
        with mock.patch.object(disk.os, 'scandir', lambda path: touched.append(Path(path).name) or real(path)):
            disk.name_list()
        self.assertNotIn('net2', touched)
        self.assertGreater(len(touched), 1)

    def test_a_huge_folder_does_not_hide_a_leftover(self):
        for number in range(30):
            (self.root/f'many/{number}/deep').mkdir(parents=True)
        self.folder('/gone', lock=True)
        self.assertEqual([item['folder'] for item in self.look()], ['/gone'])

    def test_the_folders_of_wsl_itself_are_no_leftovers_of_a_disk(self):
        for folder in '/wslFjhfAb', '/wslJoKkLN', '/wsldisk', '/wsl-data1':
            self.folder(folder)
        self.assertEqual({item['folder'] for item in self.look()}, {'/wsldisk', '/wsl-data1'})
        asked = next(item for item in disk.name_list(['/wslFjhfAb'])['names'] if item['folder'] == '/wslFjhfAb')
        self.assertEqual((asked['removable'], asked['message']), (False, 'WSL makes such folders for itself when Linux starts.'))

    def test_an_unfinished_file_is_removed_by_the_next_action(self):
        (self.root/'etc/.wsl-disk-abc').write_text('half')
        self.look()
        self.assertEqual(self.left(), ['etc/.wsl-disk-abc'])
        disk.tidy()
        self.assertEqual(self.left(), [])


class StartRules(World):
    def test_the_table_changes_in_one_step(self):
        self.table.write_text('# old\n')
        os.chmod(self.table, 0o640)
        with mock.patch.object(disk.os, 'replace', side_effect=OSError('full')), self.assertRaises(OSError):
            disk.change_table('# old\n', [], 'new\n')
        self.assertEqual((self.table.read_text(), os.listdir(self.root/'etc')), ('# old\n', ['fstab']))
        disk.change_table('# old\n', [], 'new\n')
        self.assertEqual((self.table.read_text(), self.table.stat().st_mode & 0o777), ('# old\nnew\n', 0o640))

    def test_a_change_by_someone_else_is_never_overwritten(self):
        self.table.write_text('# theirs\n')
        with self.refused('fstab'):
            disk.change_table('# old\n', [], 'new\n')
        self.assertEqual(self.table.read_text(), '# theirs\n')

    def test_one_change_at_a_time(self):
        self.assertTrue(disk.lock(0))
        with mock.patch.object(disk.time, 'sleep') as waited:
            self.assertFalse(disk.lock(1))
            self.assertEqual(waited.call_count, 4)
            with self.refused('locked', 'Another disk operation'):
                disk.main('connect', IMAGE, str(SIZE), '/data', UUID)
            self.assertEqual((self.places(), self.left()), ([], []))
            self.assertEqual(disk.main('status', IMAGE)['disks'][0]['state'], 'attached')  # Reading goes on.

    def test_broken_or_linked_tables_are_left_alone(self):
        self.table.write_text('broken\n')
        with self.refused('fstab', 'Line 1'):
            self.connect()
        self.table.unlink()
        self.table.symlink_to('/dev/null')
        with self.refused('fstab'):
            self.connect()

    def test_a_block_with_other_content_is_not_managed(self):
        text = f'# BEGIN WSL disk web\nUUID={UUID} /data ext4 noauto 0 0\nLABEL=y /y ext4 defaults 0 0\n# END WSL disk web\n'
        self.assertEqual([rule[4] for rule in disk.rules(text)], [None, None])


class Formatting(World):
    def format(self, label=''):
        with mock.patch.object(disk.pwd, 'getpwuid', return_value=SimpleNamespace(pw_uid=1000, pw_gid=1000)), \
                mock.patch.object(disk.shutil, 'which', return_value='/usr/sbin/tool'), mock.patch.object(disk, 'run', self.answer):
            return disk.format_disk(IMAGE, SIZE, '/data', UUID, 1000, label)

    def answer(self, *command, **_):
        self.log.append(command)
        if command[0] == 'mkfs.ext4':
            self.data = {'TYPE': 'ext4', 'UUID': UUID}
        return reply(out=json.dumps({'signatures': self.signatures}).encode())

    def test_only_an_empty_disk_is_formatted(self):
        self.data, self.signatures = {}, []
        self.assertEqual(self.format()['state'], 'formatted')
        command = self.log[-1]
        self.assertEqual(command[0], 'mkfs.ext4')
        self.assertNotIn('-F', command)
        self.assertIn('root_owner=1000:1000', command)
        self.assertEqual(command[command.index('-L') + 1], 'data')
        self.assertEqual(command[command.index('-e') + 1], 'remount-ro')  # Protected from its first day.

    def test_label_can_be_chosen(self):
        self.data, self.signatures = {}, []
        self.format('my_label')
        self.assertIn('my_label', self.log[-1])
        for label in ('-F', 'a' * 17, 'a b'):
            with self.refused('path'):
                self.format(label)

    def test_existing_data_is_refused(self):
        self.data, self.signatures = {'TYPE': 'xfs', 'UUID': 'x'}, [{'type': 'xfs'}]
        with self.refused('content'):
            self.format()
        self.assertNotIn('mkfs.ext4', [command[0] for command in self.log])

    def test_a_damaged_filesystem_is_not_called_empty(self):
        self.data, self.signatures, self.blank = {}, [], False
        with self.refused('content'):
            self.format()
        self.assertNotIn('mkfs.ext4', [command[0] for command in self.log])
        with self.refused('filesystem', 'may be damaged'):
            self.connect()

    def test_continuing_does_not_format_twice(self):
        self.signatures = [{'type': 'ext4'}]
        self.assertEqual(self.format()['state'], 'formatted')
        self.assertEqual(self.log, [])

    def test_a_used_disk_is_refused(self):
        self.other = True
        with self.refused('busy'):
            self.format()


class Watching(World):
    def test_status_shows_known_and_requested_disks(self):
        self.assertEqual(disk.status([IMAGE])['disks'][0]['state'], 'attached')
        self.connect()
        answer = disk.status([])
        self.assertEqual([(item['state'], item['rule'], item['folders'], item['auto']) for item in answer['disks']],
                         [('connected', '/data', ['/data'], False)])
        self.here = None
        for view in self.all:
            view.table = view.table[:1]
        self.assertEqual(disk.status([])['disks'][0]['state'], 'detached')

    def test_one_unreadable_disk_does_not_hide_the_others(self):
        self.connect()
        other, attached = '99999999-2222-4333-8444-555555555555', disk.attached

        def twice(image):
            disk.require(image != other, 'identity')
            return attached(image)
        with mock.patch.object(disk, 'attached', twice):
            with self.assertRaises(disk.Refusal):
                disk.status([other])
            self.assertEqual(['connected', 'unknown'], [item['state'] for item in disk.status([other], strict=False)['disks']])


class Starting(World):
    """What happens at each start of Linux. WSL itself attaches earlier disks only after idle."""

    def setUp(self):
        super().setUp()
        self.device, self.asked, self.windows, self.held = self.here, [], (0, ''), False

        def ask(action, path, *_, **__):
            self.asked.append(path)
            self.held = action == '--mount'
            if not self.windows[0] and self.held:
                self.here = self.device
            return self.windows
        # Every attached disk gets a new sequence number.
        there = lambda: [self.here] if self.here else [('sdy', '8:98', '8', OTHER, SIZE)] if self.asked and self.held else []
        for name, value in dict(ask_windows=ask, devices=there, print=lambda *_, **__: None).items():
            patch = mock.patch.object(disk, name, value, create=True)
            patch.start()
            self.addCleanup(patch.stop)
        patch = mock.patch.object(disk.time, 'sleep')
        self.sleep = patch.start()
        self.addCleanup(patch.stop)

    def start(self, real=True, boot='next'):
        """A real start loses every attached disk. Waking up brings them back."""
        self.now.write_text(boot + '\n')
        for view in self.all:
            view.table = view.table[:1]
        if real:
            self.here = self.marker = None
        (self.root/'run/wsl-disk-boot.json').unlink(missing_ok=True)
        self.asked.clear()
        disk.boot()

    def test_a_disk_with_auto_mount_returns_after_a_real_start(self):
        self.assertTrue(self.connect('/data', UUID, 'on', FILE)['auto'])
        self.start()
        self.assertEqual((self.asked, len(self.places())), ([FILE], 2))
        self.assertIn('x-wsl-disk=' + IMAGE, self.table.read_text())

    def test_a_disk_without_it_leaves_nothing_behind(self):
        self.table.write_text('# mine\n')
        self.connect()
        self.start()
        self.assertEqual((self.asked, self.places(), self.table.read_text(), (self.root/'data').exists(), self.left()),
                         ([], [], '# mine\n', False, []))

    def test_waking_from_idle_brings_both_back(self):
        for auto in ('off', 'on'):
            self.connect('/data', UUID, auto, FILE)
            self.start(real=False)
            self.assertEqual((self.asked, len(self.places())), ([], 2))

    def test_a_disconnected_disk_stays_away_until_a_real_start(self):
        self.connect('/data', UUID, 'on', FILE)
        self.assertTrue(disk.disconnect(IMAGE, SIZE)['auto'])
        self.here, self.marker = None, OTHER
        disk.witness(OTHER)
        self.start(real=False, boot='first')  # Only this distribution was restarted.
        self.assertEqual((self.asked, self.places()), ([], []))
        for boot in ('second', 'third'):
            self.start(real=False, boot=boot)
            self.assertEqual((self.asked, self.places()), ([], []))
        self.start(boot='fourth')
        self.assertEqual((len(self.asked), len(self.places())), (1, 2))

    def test_connecting_again_ends_the_pause(self):
        self.connect('/data', UUID, 'on', FILE)
        disk.disconnect(IMAGE, SIZE)
        self.assertTrue(self.connect()['auto'])
        self.start(real=False, boot='first')
        self.assertEqual(len(self.places()), 2)
        self.assertEqual(json.loads(self.book.read_text())['disks'][0]['path'], FILE)

    def test_a_missing_file_is_reported_and_kept_for_later(self):
        self.connect('/data', UUID, 'on', FILE)
        self.windows = 1, 'Failed to attach disk. Error code: Wsl/Service/AttachDisk/MountVhd/HCS/ERROR_FILE_NOT_FOUND'
        self.start()
        self.assertEqual((self.places(), (self.root/'data').exists()), ([], False))
        item = disk.status([])['disks'][0]
        self.assertIn('no file at ' + FILE, item['problem'])
        self.assertEqual((item['auto'], item['rule']), (True, '/data'))
        self.windows = 0, ''
        self.start(boot='later')
        self.assertEqual(len(self.places()), 2)

    def several(self, *names):
        """More disks with Auto-mount beside the usual one, and what Windows answers about each."""
        self.connect('/data', UUID, 'on', FILE)
        book = json.loads(self.book.read_text())
        images = {FILE: IMAGE} | {name: f'{number}{number}999999-2222-4333-8444-555555555555' for number, name in enumerate(names, 1)}
        book['disks'] = [book['disks'][0], *(dict(image=images[name], uuid=images[name], folder='/' + name, path=name) for name in names)]
        self.book.write_text(json.dumps(book))
        return images

    def test_all_disks_are_asked_for_at_once(self):
        # WSL waits ten seconds for this step. One after another took 20 seconds for three disks at a slow start.
        images, here, together = self.several('one', 'two', 'three'), [], threading.Barrier(4, timeout=5)

        def ask(action, path, *_, **__):
            together.wait()  # Breaks when one waits for the answer about another.
            here.append(('sd' + 'bcde'[len(here)], f'8:{len(here)}', str(20 + len(here)), images[path], SIZE))
            return 0, ''
        with mock.patch.object(disk, 'ask_windows', ask), mock.patch.object(disk, 'devices', lambda: list(here)):
            self.assertEqual(disk.attach(json.loads(self.book.read_text())['disks']), {})
        self.assertEqual({entry[3] for entry in here}, set(images.values()))

    def test_a_refusal_for_a_moment_gets_a_second_try(self):
        for text, tries in ('ERROR_SHARING_VIOLATION', 2), ('ERROR_FILE_NOT_FOUND', 1):
            self.connect('/data', UUID, 'on', FILE)
            answers = [(1, text)]

            def ask(action, path, *_, **__):
                self.asked.append(path)
                if answers:
                    return answers.pop()
                self.here, self.held = self.device, True
                return 0, ''
            with mock.patch.object(disk, 'ask_windows', ask):
                self.start(boot=text)
            self.assertEqual((len(self.asked), len(self.places())), (tries, 2 if tries == 2 else 0), text)
            problem = json.loads((self.root/'run/wsl-disk-boot.json').read_text())
            self.assertEqual(list(problem), [] if tries == 2 else [IMAGE])
            self.here = self.device

    def test_the_start_goes_on_when_nothing_can_be_attached(self):
        self.connect('/data', UUID, 'on', FILE)
        for fault in disk.Refusal('identity', 'No.'), OSError('No.'):
            with mock.patch.object(disk, 'attach', side_effect=fault):
                self.start(boot=str(id(fault)))
            self.assertEqual(json.loads((self.root/'run/wsl-disk-boot.json').read_text()), {IMAGE: 'No.'})

    def test_a_slow_disk_is_not_blamed_for_a_strange_one(self):
        images, here, turns = self.several('strange'), [], []

        def ask(action, path, *_, **__):
            self.asked.append((action, path))
            if path == 'strange' and action == '--mount':
                here.append(('sdx', '8:90', '90', '88888888-2222-4333-8444-555555555555', SIZE))
            return 0, ''

        def wait(seconds):
            turns.append(seconds)
            if len(turns) == 9:
                here.append(('sdb', '8:16', '91', IMAGE, SIZE))
        with mock.patch.object(disk, 'ask_windows', ask), mock.patch.object(disk, 'devices', lambda: list(here)), mock.patch.object(disk.time, 'sleep', wait):
            problems = disk.attach(json.loads(self.book.read_text())['disks'])
        self.assertEqual(list(problems), [images['strange']])
        self.assertIn('not the disk that was connected before', problems[images['strange']])
        self.assertIn(('--unmount', 'strange'), self.asked)
        self.assertNotIn(('--unmount', FILE), self.asked)

    def test_another_disk_at_the_same_place_is_not_mounted(self):
        self.connect('/data', UUID, 'on', FILE)
        self.device = None
        self.sleep.reset_mock()
        self.start()
        self.assertIn('not the disk that was connected before', disk.status([])['disks'][0]['problem'])
        self.assertLess(self.sleep.call_count, 8)  # Linux does not wait for a disk that cannot come.
        self.device = 'sdb', '8:16', '7', IMAGE, SIZE
        self.data['UUID'] = OTHER
        self.start(boot='later')
        self.assertIn('UUID differs', json.loads((self.root/'run/wsl-disk-boot.json').read_text())[IMAGE])

        self.assertTrue(self.held)
        self.here = self.device = None
        self.start(boot='last')
        self.assertFalse(self.held)  # The other file is free again.

    def test_an_expanded_disk_returns(self):
        self.connect('/data', UUID, 'on', FILE)
        self.device = *self.device[:4], 2 * SIZE
        with mock.patch.object(disk, 'check_device', lambda found, capacity: self.assertEqual(found[4], capacity) or '/no/device'):
            self.start()
        self.assertEqual(len(self.places()), 2)

    def test_one_faulty_disk_does_not_stop_the_others(self):
        self.connect('/data', UUID, 'on', FILE)
        plain = disk.attached
        for fault in disk.Refusal('duplicate', 'Two copies.'), subprocess.TimeoutExpired(['blkid'], 15), OSError('No.'):
            book = json.loads(self.book.read_text())
            book['disks'] = [dict(image=OTHER, uuid=OTHER, folder='/other', path='other.vhdx'), book['disks'][-1]]
            self.book.write_text(json.dumps(book))
            self.table.write_text(disk.new_rule(OTHER, OTHER, '/other'))

            def broken(image):
                if image == OTHER:
                    raise fault
                return plain(image)
            with mock.patch.object(disk, 'attached', broken), mock.patch.object(disk, 'seen', lambda image: True):
                self.start(boot=str(id(fault)))
            self.assertEqual(len(self.places()), 2)
            self.assertEqual(list(json.loads((self.root/'run/wsl-disk-boot.json').read_text())), [OTHER])

    def test_a_problem_after_attaching_is_shown(self):
        self.connect('/data', UUID, 'on', FILE)
        self.start()
        for view in self.all:
            view.table = view.table[:1]
        self.table.write_text('')
        (self.root/'data/file').write_text('mine')
        self.start(boot='later')
        item = disk.status([])['disks'][0]
        self.assertEqual(item['state'], 'attached')
        self.assertIn('already contains files', item['problem'])

    def test_an_old_disk_does_not_return_in_place_of_a_new_one(self):
        self.connect('/data', UUID, 'on', FILE)
        disk.disconnect(IMAGE, SIZE)
        old, self.here = self.here, None
        new = '77777777-2222-4333-8444-555555555555'
        with mock.patch.object(disk, 'attached', lambda image: ('sdb', '8:16', '8', new, SIZE) if image == new else None):
            answer = disk.connect(new, SIZE, '/data', UUID)
        self.assertEqual((answer['auto'], len(answer['notes'])), (False, 1))
        self.assertIn('turned off for ' + FILE, answer['notes'][0])
        self.assertIn('It is not on for this disk.', answer['notes'][0])
        self.assertFalse(self.book.exists())
        self.here = old
        self.start()
        self.assertEqual((self.asked, self.places()), ([], []))

    def test_another_start_command_is_named(self):
        self.conf.write_text('[boot]\ncommand=service docker start\n')
        with self.refused('start', disk.COMMAND):
            self.connect('/data', UUID, 'on')
        self.assertEqual(self.places(), [])
        self.connect()
        with self.refused('start', disk.COMMAND):
            disk.auto_mount(IMAGE, True)
        with mock.patch.object(disk, 'SYSTEMD', self.root):
            self.assertIn(disk.COMMAND, disk.auto_mount(IMAGE, True)['notes'][0])
        self.conf.write_text('[boot]\ncommand=service docker start; ' + disk.COMMAND + '\n')
        self.assertEqual(disk.auto_mount(IMAGE, True)['notes'], [])
        self.assertEqual(self.connect()['notes'], [])

    def test_a_name_that_cannot_be_freed_does_not_stop_the_others(self):
        self.connect('/data', UUID, 'on', FILE)
        disk.reserve('/half', 1, OTHER)
        with mock.patch.object(disk, 'release', side_effect=OSError('no space left')):
            self.start()
        self.assertEqual((len(self.places()), [item['folder'] for item in disk.read_names()]), (2, ['/half', '/data']))

    def test_a_second_run_in_the_same_start_does_nothing(self):
        self.connect('/data', UUID, 'on', FILE)
        self.start()
        disk.boot()
        self.assertEqual(len(self.asked), 1)

    def test_the_flag_can_change_later(self):
        with self.refused('missing'):
            disk.auto_mount(IMAGE, True, FILE)
        self.connect()
        disk.auto_mount(IMAGE, True, FILE)
        self.assertTrue(disk.status([])['disks'][0]['auto'])
        self.assertTrue(self.connect()['auto'])  # Connecting again keeps it.
        disk.auto_mount(IMAGE, False)
        self.assertFalse(self.book.exists())
        self.assertTrue(self.program.exists())  # Still needed to clean up after the next real start.
        self.start()
        self.assertEqual((self.asked, self.places(), self.left()), ([], [], []))

    def mounted_before(self):
        """Something else mounted the disk for normal programs, so there is no rule."""
        (self.root/'data').mkdir()
        self.main.table.append(('8:16', '/', '/data', 'ext4', True))

    def test_takes_over_a_disk_that_something_else_mounted(self):
        self.mounted_before()
        self.assertTrue(disk.auto_mount(IMAGE, True, FILE)['auto'])
        # The existing mount was not touched.
        self.assertEqual(self.log, [('administrator', 'mount', '/data')])
        self.assertEqual((self.locked, disk.status([])['disks'][0]['rule']), ({'/data'}, '/data'))
        self.start()
        self.assertEqual((self.asked, len(self.places())), ([FILE], 2))
        disk.disconnect(IMAGE, SIZE)
        disk.auto_mount(IMAGE, False)
        self.assertEqual((self.places(), self.locked, self.left(), (self.root/'data').exists()), ([], set(), [], False))

    def test_connecting_again_keeps_such_a_disk_after_idle(self):
        self.mounted_before()
        self.assertFalse(self.connect()['auto'])
        self.assertEqual((self.locked, self.log), ({'/data'}, [('administrator', 'mount', '/data')]))
        self.start(real=False)
        self.assertEqual(len(self.places()), 2)

    def test_names_files_that_would_stop_it_after_a_restart(self):
        self.mounted_before()
        with mock.patch.object(disk, 'hidden', lambda folder: True):
            with self.refused('occupied', 'while the disk was missing'):
                disk.auto_mount(IMAGE, True)
            self.assertEqual((self.places(), self.left()), ([('normal', '/data')], []))
            self.connect()  # Without Auto-mount they don't matter.

    def test_turning_it_off_for_a_disconnected_disk_removes_every_trace(self):
        self.connect('/data', UUID, 'on', FILE)
        disk.disconnect(IMAGE, SIZE)
        self.assertTrue(self.unit.exists())
        disk.auto_mount(IMAGE, False)
        self.assertEqual(self.left(), [])

    def test_the_start_step_is_this_same_file(self):
        self.connect()
        self.assertEqual(self.program.read_bytes(), HELPER.read_bytes())
        self.assertEqual((self.root/'systemd/sysinit.target.wants/wsl-disks.service').readlink(), self.unit)
        # The other start step may have removed this file already.
        self.assertIn(f'\nConditionPathExists={disk.COMMAND.split()[-2]}\n', self.unit.read_text())

    def test_wsl_conf_keeps_every_other_line(self):
        ours = 'command=' + disk.COMMAND + '\n'
        for text in ('', '[boot]\nsystemd=true\n', '# note\r\n[boot]\r\nsystemd=true', '[user]\ndefault=me', '[BOOT]\n#command=x\n[user]\ndefault=me\n'):
            changed = disk.boot_command(text, True)
            self.assertEqual(changed.count(ours), 1, text)
            self.assertEqual(disk.boot_command(changed, True), changed)
            self.assertEqual(disk.boot_command(changed, False).rstrip('\n'), text.rstrip('\n'))
        theirs = '[boot]\ncommand = service docker start\n'
        self.assertEqual((disk.boot_command(theirs, True), disk.boot_command(theirs, False)), (theirs, theirs))

    def test_a_damaged_list_is_not_replaced(self):
        self.book.write_text('{"disks": [{}]}')
        with self.refused('book', 'damaged'):
            self.connect()
        self.assertEqual((self.places(), self.book.read_text()), ([], '{"disks": [{}]}'))


class Holding(unittest.TestCase):
    """Real programs of this computer. Only the ones that a check started itself count."""

    def setUp(self):
        base = tempfile.TemporaryDirectory()
        self.addCleanup(base.cleanup)
        self.place, self.mine = Path(base.name).resolve(), []
        (self.place/'shop').mkdir()
        device = os.stat(self.place).st_dev
        self.number = f'{os.major(device)}:{os.minor(device)}'
        real = disk.holding
        patch = mock.patch.object(disk, 'holding', lambda number: [process for process in real(number) if int(process.name) in self.mine])
        patch.start()
        self.addCleanup(patch.stop)

    def start(self, *command):
        one = subprocess.Popen(command, cwd=self.place/'shop', stdin=subprocess.PIPE, stdout=subprocess.PIPE)
        self.addCleanup(lambda: (one.kill(), one.wait(), one.stdin.close(), one.stdout.close()))
        self.mine.append(one.pid)
        return one

    def test_a_program_is_named_with_its_folder_and_its_start(self):
        began = time.time()
        one = self.start('sleep', '60')
        soon(lambda: disk.holders(self.number)[0]['name'] == 'sleep')  # Until then it is still the program that starts it.
        found, = disk.holders(self.number)
        self.assertEqual((one.pid, 'sleep', 'program', str(self.place/'shop')), tuple(found[key] for key in ('id', 'name', 'kind', 'place')))
        self.assertTrue(began - 5 < found['since'] < time.time() + 5)
        self.assertEqual(disk.begun(Path('/proc')/str(one.pid))[1], found['start'])
        self.assertEqual(disk.in_use([found]), f'In use by sleep ({one.pid}). Close the program or leave the folder, then disconnect again.')

    def test_a_shell_that_runs_a_script_is_no_terminal(self):
        one = self.start('sh', '-c', 'read line; true')
        found, = disk.holders(self.number)
        self.assertEqual((one.pid, 'program'), (found['id'], found['kind']))

    def test_a_terminal_is_a_shell_in_which_somebody_types(self):
        process = self.place
        for words, wanted in ((['bash'], True), (['-bash'], True), (['bash', '--login'], True), (['bash', '--rcfile', 'mine', '-i'], True), (['sh', '-i'], True),
                              (['bash', '-c', 'make'], False), (['bash', '-lc', 'make'], False), (['bash', 'build.sh'], False), (['bash', '-x', 'build.sh'], False)):
            (process/'cmdline').write_bytes(b''.join(word.encode() + b'\0' for word in words))
            self.assertEqual(disk.is_terminal(process, words[0].strip('-'), 34816), wanted, words)
        self.assertFalse(disk.is_terminal(process, 'bash', 0))  # It has no terminal.
        self.assertFalse(disk.is_terminal(process, 'vim', 34816))

    def test_a_container_counts_without_an_open_file_and_only_once(self):
        one, other, third = self.start('sleep', '60'), subprocess.Popen(['sleep', '60'], cwd='/'), subprocess.Popen(['sleep', '60'], cwd='/')
        self.addCleanup(lambda: [(program.kill(), program.wait()) for program in (other, third)])
        def view(process, container):
            return SimpleNamespace(name=str(process.pid), container=container, wsl=False, podman=None, process=Path('/proc')/str(process.pid), stays=lambda number: container)
        box, same, plain = view(other, True), view(one, True), view(third, False)
        row = (self.number, '/www', '/srv/www', 'ext4', True)
        found = disk.holders(self.number, [(box, row), (same, row), (plain, row)])
        self.assertEqual([(one.pid, str(self.place/'shop')), (other.pid, '/srv/www')], [(item['id'], item['place']) for item in found])
        self.assertIn(third.pid, [item['id'] for item in disk.holders(self.number, [(plain, row)], stuck=plain)])

    def test_windows_programs_are_one_entry_that_linux_cannot_end(self):
        self.start('sleep', '60'), self.start('sleep', '60')
        with mock.patch.object(disk, 'is_windows', lambda process: True):
            self.assertEqual([(0, 'windows', 'Windows')], [(item['id'], item['kind'], item['name']) for item in disk.holders(self.number)])

    def test_a_program_that_ended_meanwhile_is_left_out(self):
        gone = subprocess.Popen(['true'])
        gone.wait()
        with mock.patch.object(disk, 'holding', lambda number: [Path('/proc')/str(gone.pid)]):
            self.assertEqual([], disk.holders(self.number))

    def test_the_answer_carries_the_programs(self):
        text = HELPER.read_text()
        ask = text.replace("answer = {'result': main(*sys.argv[1:])}", "raise Refusal('busy', 'In use by vim (12).', programs=[dict(id=12, name='vim')])")
        self.assertNotEqual(text, ask)
        result = subprocess.run([sys.executable, '-I', '-B', '-', 'status'], input=ask.encode(), capture_output=True, timeout=30)
        self.assertEqual(json.loads(result.stdout), dict(error='busy', message='In use by vim (12).', programs=[dict(id=12, name='vim')]))


class Reading(unittest.TestCase):
    def test_the_marks_of_ext4_are_read_where_they_stand(self):
        for state, reaction, count, wanted in ((1, 1, 0, (0, False)), (1, 2, 0, (0, True)), (3, 1, 0, (1, False)), (1, 2, 5, (5, True)), (3, 3, 7, (7, False))):
            with tempfile.NamedTemporaryFile() as file:
                data = bytearray(2048)
                data[1024 + 58:1024 + 62] = state.to_bytes(2, 'little') + reaction.to_bytes(2, 'little')
                data[1024 + 404:1024 + 408] = count.to_bytes(4, 'little')
                file.write(data)
                file.flush()
                self.assertEqual(tuple(disk.superblock(file.name).values()), wanted)

    def test_only_a_disk_without_any_data_is_blank(self):
        class Device(io.FileIO):
            def seek(self, place, whence=os.SEEK_SET):
                if whence == os.SEEK_SET and place > os.fstat(self.fileno()).st_size:
                    raise OSError(22, 'Invalid argument')  # A real disk refuses this, a file does not.
                return super().seek(place, whence)
        opener = mock.patch.object(disk, 'open', lambda path, mode: Device(path), create=True)
        with opener, tempfile.NamedTemporaryFile() as file:
            file.truncate(1 << 30)
            self.assertTrue(disk.blank(file.name))
            for place in (1080, 8193 * 1024 + 56, 32768 * 4096 + 56, (1 << 30) - 512):
                file.seek(place)
                file.write(b'S')
                file.flush()
                self.assertFalse(disk.blank(file.name), place)
                file.seek(place)
                file.write(b'\0')
                file.flush()
            self.assertTrue(disk.blank(file.name))

    def test_identity_is_the_complete_microsoft_id(self):
        value = b'MSFT    ' + disk.UUID(IMAGE).bytes_le
        page = bytes([1, 1, 0, 24]) + value
        full = bytes([0, 0x83]) + len(page).to_bytes(2, 'big') + page
        self.assertEqual(disk.image_id(full), IMAGE)
        double = page + page
        for wrong in (full[:-1], b'', bytes([0, 0x80]) + full[2:], bytes([0, 0x83]) + len(double).to_bytes(2, 'big') + double):
            self.assertIsNone(disk.image_id(wrong))

    def test_mount_table_with_escaped_names(self):
        text = '85 69 8:48 / / rw,relatime - ext4 /dev/sdd rw\n86 85 8:16 /a\\040b /x\\040y ro shared:3 - ext4 /dev/sdb rw\n'
        self.assertEqual(disk.rows(text), [('8:48', '/', '/', 'ext4', True), ('8:16', '/a b', '/x y', 'ext4', False)])

    # Signs that Linux writes as they are. Python counts each as a space or as the end of a line.
    SIGNS = '\r', '\x0b', '\x0c', '\x1c', '\x85', '\xa0', '\u2028', '\u3000'

    def test_a_mount_without_a_source_and_with_any_name_is_read(self):
        folders = ['/used/www', *(f'/a{sign}b' for sign in self.SIGNS)]
        text = ''.join(f'660 399 0:93 / {folder} rw,relatime - tmpfs  rw,size=64k\n' for folder in folders)
        expected = [('0:93', '/', folder, 'tmpfs', True) for folder in folders]
        with tempfile.TemporaryDirectory() as place:
            view = disk.View('box', Path(place)/'ns')
            with mock.patch.object(disk, 'run', return_value=reply(out=text.encode())):
                self.assertEqual(view.rows(), expected)
            view.process = Path(place)
            (view.process/'mountinfo').write_bytes(text.encode())
            self.assertEqual(view.rows(), expected)

    def test_linux_itself_writes_a_mount_without_a_source(self):
        with tempfile.TemporaryDirectory() as place:
            result = subprocess.run(['unshare', '-Urm', 'sh', '-c', 'mount -t tmpfs "" "$0" && cat /proc/self/mountinfo', place], capture_output=True)
        if result.returncode:
            self.skipTest('This Linux allows an ordinary user no mounts of their own.')
        text = result.stdout.decode()
        self.assertIn(' - tmpfs  rw', text)
        self.assertIn((place, 'tmpfs', True), [row[2:] for row in disk.rows(text)])

    def test_a_program_is_found_by_a_mapped_file_with_any_name(self):
        with tempfile.TemporaryDirectory() as place:
            process = Path(place)/'7'
            (process/'fd').mkdir(parents=True)
            for name in ('cwd', 'root'):
                (process/name).symlink_to('/')
            others = ''.join(f'7f00-7f01 r--p 00000000 00:2f 12{" " * 20}/a{sign}b\n' for sign in self.SIGNS)
            (process/'maps').write_bytes((others + '7f02-7f03 r--p 00000000 08:10 13   /data/library\n').encode())
            with mock.patch.object(disk, 'PROC', Path(place)):
                self.assertEqual(disk.holding('8:16'), [process])
                self.assertEqual(disk.holding('8:32'), [])

    def test_this_process_is_found_by_its_open_folder(self):
        device = os.stat('/').st_dev
        self.assertIn(Path('/proc')/str(os.getpid()), disk.holding(f'{os.major(device)}:{os.minor(device)}'))

    def test_errors_are_one_line_of_json(self):
        result = subprocess.run([sys.executable, '-I', '-B', HELPER, 'status', 'no-uuid'], capture_output=True, timeout=30)
        self.assertEqual(json.loads(result.stdout)['error'], 'linux')
        self.assertEqual(result.stderr, b'')


    def test_only_containers_of_the_same_account_are_named(self):
        """podman system migrate stops those of one account, so the others are not in danger."""
        base = tempfile.TemporaryDirectory()
        self.addCleanup(base.cleanup)
        proc = Path(base.name)
        for number, name, person, words in (5, 'conmon', 0, '-n one'), (6, 'conmon', 1, '-n two'), (7, 'other', 0, '-n three'), (8, 'conmon', 0, '--name=x'), (9, 'conmon', 0, '--name a\x1b[2Jb'):
            (proc/str(number)).mkdir(parents=True)
            (proc/str(number)/'comm').write_text(name + '\n')
            (proc/str(number)/'cmdline').write_text('\0'.join(['/usr/bin/conmon', *words.split(' '), '']))
            (proc/str(number)/'status').write_text(f'Name:\t{name}\nUid:\t{person}\t{person}\t{person}\t{person}\n')
        with mock.patch.object(disk, 'PROC', proc):
            self.assertEqual(['a__2Jb', 'one', 'one without a name'], disk.containers(disk.owner(0)))
            self.assertEqual(['two'], disk.containers(disk.owner(1)))

    def test_everything_about_views_in_a_linux_of_its_own(self):
        """The class Apart runs there as root, and nothing outside notices."""
        result = subprocess.run([*APART, sys.executable, '-B', __file__, 'Apart'], env=dict(os.environ, WSL_DISK_APART='1'), capture_output=True, timeout=60)
        if b'Ran ' not in result.stderr:
            self.skipTest('This Linux allows an ordinary user no Linux of their own.')
        self.assertEqual(result.returncode, 0, result.stderr.decode())


APART = 'unshare', '--user', '--map-root-user', '--mount', '--pid', '--fork', '--mount-proc'


if os.environ.get('WSL_DISK_APART'):
    class Apart(World):
        """Real mounts and real programs. Only the disk itself is a small filesystem in memory."""

        def setUp(self):
            super().setUp()
            for name, real in REAL.items():
                patch = mock.patch.object(disk, name, real)
                patch.start()
                self.addCleanup(patch.stop)
            self.place = self.root/'data'
            self.place.mkdir()

        def mount(self):
            subprocess.run(['mount', '-t', 'tmpfs', '', self.place], check=True)
            self.addCleanup(subprocess.run, ['umount', self.place], capture_output=True)
            device = os.stat(self.place).st_dev
            self.here = 'sdb', f'{os.major(device)}:{os.minor(device)}', '7', IMAGE, SIZE

        def start(self, name, *command, words=(), view=('unshare', '--user', '--mount', '--propagation', 'unchanged')):
            """A program under this name, usually with a view that another account made for itself."""
            wait = f"open('/proc/self/comm', 'w').write('{name}'); import time; time.sleep(60)"
            one = subprocess.Popen([*view, *command, sys.executable, '-c', wait, *words], cwd='/')
            self.addCleanup(lambda: (one.kill(), one.wait()))
            soon(lambda: one.poll() is not None or (Path('/proc')/str(one.pid)/'comm').read_text() == name + '\n')
            self.assertIsNone(one.returncode, f'{name} ended before it was ready.')
            return one

        def shown(self, process='self'):
            return f' {self.place} ' in (Path('/proc')/str(process)/'mountinfo').read_text()

        def test_the_helper_of_podman_keeps_the_disk_until_it_ends(self):
            self.mount()
            helper = self.start('catatonit')
            with self.refused('busy', 'podman system migrate') as caught:
                disk.disconnect(IMAGE, SIZE)
            found, = caught.exception.facts['programs']
            self.assertEqual((helper.pid, 'catatonit', 'podman', str(self.place)), tuple(found[key] for key in ('id', 'name', 'kind', 'place')))
            self.assertEqual(([], caught.exception.message), (found['containers'], found['words']))
            person = disk.owner(os.getuid())
            self.assertIn(f'No container of {person} runs, so nothing is lost.', found['words'])
            self.assertIn(f'Run this in Linux as {person}:', found['words'])
            self.assertTrue(self.shown() and self.shown(helper.pid))
            helper.kill()
            helper.wait()
            self.assertEqual(disk.disconnect(IMAGE, SIZE)['state'], 'attached')
            self.assertFalse(self.shown())

        def test_the_containers_that_podman_would_stop_are_named(self):
            self.mount()
            self.start('catatonit')
            for name in 'web', 'db', 'web':  # A command in a running container has a conmon of its own.
                self.start('conmon', words=['-c', '1' * 64, '-n', name, '--exit-command-arg', '-n'], view=())
            with self.refused('busy', f'It stops the containers of {disk.owner(os.getuid())} that run now: db, web. Then disconnect again.') as caught:
                disk.disconnect(IMAGE, SIZE)
            self.assertEqual([['db', 'web']], [item['containers'] for item in caught.exception.facts['programs']])

        def test_each_account_is_told_only_about_its_own_containers(self):
            """The command reaches one account. The containers of the other go on, so the words must not say that none runs."""
            self.mount()
            tester, second = self.start('catatonit'), self.start('catatonit')
            beside = self.start('conmon', words=['-n', 'of-second'], view=())
            people = {str(tester.pid): 'tester', str(second.pid): 'second', str(beside.pid): 'second'}
            with mock.patch.object(disk, 'runs_as', lambda process: people[process.name]), self.refused('busy', 'podman system migrate') as caught:
                disk.disconnect(IMAGE, SIZE)
            found = {item['id']: item for item in caught.exception.facts['programs']}
            self.assertEqual({tester.pid: [], second.pid: ['of-second']}, {number: item['containers'] for number, item in found.items()})
            self.assertTrue(found[tester.pid]['words'].endswith('Run this in Linux as tester: podman system migrate. No container of tester runs, so nothing is lost. Then disconnect again.'))
            self.assertTrue(found[second.pid]['words'].endswith('Run this in Linux as second: podman system migrate. It stops the containers of second that run now: of-second. Then disconnect again.'))

        def test_another_program_that_only_keeps_a_copy_says_so(self):
            self.mount()
            one = self.start('sandbox')
            with self.refused('busy', f'sandbox ({one.pid}) keeps a copy of this disk') as caught:
                disk.disconnect(IMAGE, SIZE)
            self.assertEqual(['copy'], [item['kind'] for item in caught.exception.facts['programs']])
            self.assertNotIn('In use by', caught.exception.message)

        def test_with_an_open_file_it_is_a_program_like_any_other(self):
            self.mount()
            one = self.start('sandbox', 'sh', '-c', 'cd "$0" && exec "$@"', self.place)
            with self.refused('busy', f'In use by sandbox ({one.pid}). Close the program'):
                disk.disconnect(IMAGE, SIZE)

        def test_a_linked_copy_goes_along_and_holds_nothing(self):
            subprocess.run(['mount', '--make-rshared', '/'], check=True)
            self.addCleanup(subprocess.run, ['mount', '--make-rprivate', '/'])
            self.mount()
            helper = self.start('catatonit')
            self.assertTrue(self.shown(helper.pid))
            self.assertEqual(disk.disconnect(IMAGE, SIZE)['state'], 'attached')
            self.assertFalse(self.shown() or self.shown(helper.pid))

        def test_a_container_is_known_by_its_first_folder(self):
            self.mount()
            inside = ("set -e; mount -t tmpfs '' /mnt; cd /mnt; mkdir usr proc old www; for name in bin lib lib64; do ln -s usr/$name $name; done; mount --rbind /usr usr; "
                      # Ubuntu 26.04 has no command pivot_root, so Python makes the call. 155 is its number on x86-64.
                      'mount --rbind /proc proc; mount --rbind "$0" www; "$1" -c "import ctypes, os; assert not ctypes.CDLL(None).syscall(155, os.fsencode(\'.\'), os.fsencode(\'old\'))"; '
                      'umount -l old; exec "$@"')
            box = self.start('nginx', '--map-root-user', '--propagation', 'private', 'sh', '-c', inside, self.place)
            with self.refused('busy', f'In use by nginx ({box.pid})') as caught:
                disk.disconnect(IMAGE, SIZE)
            found, = caught.exception.facts['programs']
            self.assertEqual(('container', '/www'), (found['kind'], found['place']))


if __name__ == '__main__':
    unittest.main()
