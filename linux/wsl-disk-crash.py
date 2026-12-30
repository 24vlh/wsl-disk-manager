"""Stops the shared Linux disk helper after every single change, as if the PC went off. The same file is used in both projects.

Afterwards the disk is either connected or gone, and no folder, line or entry stays behind without being found.
It uses the imitation of Linux in wsl-disk-checks.py. Nothing real is touched.
"""
import contextlib
import importlib.util
from pathlib import Path
import unittest
from unittest import mock

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('checks', HERE/'wsl-disk-checks.py')
checks = importlib.util.module_from_spec(spec)
spec.loader.exec_module(checks)
disk, IMAGE, SIZE, FOLDER = checks.disk, checks.IMAGE, checks.SIZE, '/srv/deep/data'


class Off(BaseException):
    """The PC goes off. Unlike an error, nothing runs after it, also no clean-up."""


class World(checks.Starting):
    """The same imitation without its own tests."""


for test in [key for key in dir(World) if key.startswith('test_')]:
    setattr(World, test, None)


class Crash(World):
    def setUp(self):
        super().setUp()
        self.table.write_text('# mine\n')
        (self.root/'srv').mkdir()
        patch = mock.patch.object(disk.os, 'fsync')  # Thousands of small files. The order of the changes stays the same.
        patch.start()
        self.addCleanup(patch.stop)

    def stop_at(self, step, action):
        """Run the action and stop at this change. Returns where, or None if it ended before."""
        count, where = 0, None

        def wrap(real, word, before=False):
            def call(*args, **more):
                nonlocal count, where
                if where:
                    raise Off()
                subject = next((str(arg) for arg in args if isinstance(arg, (str, Path))), '')
                if not before and Path(subject).name.startswith(disk.DRAFT):
                    return real(*args, **more)
                result = None if before else real(*args, **more)
                count += 1
                if count == step:
                    where = f'{word} {subject.replace(str(self.root), "")}'
                    raise Off()
                return real(*args, **more) if before else result
            return call
        with contextlib.ExitStack() as patches:
            for owner, key, word, before in ((disk, 'seal', 'lock or unlock', False), (checks.FakeView, 'run', 'mount or unmount', False),
                                             (disk.os, 'replace', 'before moving', True), (disk, 'replace', 'write', False),
                                             (Path, 'mkdir', 'make', False), (Path, 'rmdir', 'remove', False),
                                             (Path, 'unlink', 'delete', False), (Path, 'symlink_to', 'link', False)):
                patches.enter_context(mock.patch.object(owner, key, wrap(getattr(owner, key), word, before)))
            try:
                action()
            except Off:
                return where
        return None

    def next_start(self):
        """Linux starts again, all disks are gone. The start step runs only if it is really there."""
        there = self.program.exists() and self.program.read_bytes() == checks.HELPER.read_bytes() and \
            (self.unit.exists() or self.conf.exists() and disk.COMMAND in self.conf.read_text())
        with contextlib.nullcontext() if there else mock.patch.object(disk, 'boot'):
            self.start()

    def look(self):
        """What the action finish does. Before it, names alone must know everything that is left and change nothing."""
        left, folder = self.left(), (self.root/FOLDER[1:]).exists()
        found = [item['folder'] for item in disk.name_list()['names']]
        if folder or disk.MARK in self.table.read_text():
            self.assertIn(FOLDER, found)
        self.assertEqual((self.left(), (self.root/FOLDER[1:]).exists()), (left, folder))
        disk.finish()
        disk.tidy()
        return disk.name_list()['names']

    def nothing_left(self):
        self.assertEqual((self.look(), self.left(), self.table.read_text(), (self.root/'srv/deep').exists(), self.locked, self.places()),
                         ([], [], '# mine\n', False, set(), []))

    def points(self, prepare, action, after):
        """after gets the world as the stopped action left it, once for every change."""
        step = 1
        while True:
            self.setUp()  # A fresh world. The last one is cleaned at the end of the test.
            prepare()
            where = self.stop_at(step, action)
            if where is None:
                return self.assertGreater(step, 8)
            with self.subTest(step=step, stopped_at=where):
                after()
            step += 1

    def actions(self):
        for auto in ('off', 'on'):
            connect = lambda: disk.connect(IMAGE, SIZE, FOLDER, checks.UUID, auto, checks.FILE)
            yield auto, 'connect', lambda: None, connect
            yield auto, 'disconnect', connect, lambda: disk.disconnect(IMAGE, SIZE)

    def test_after_the_next_start_it_is_connected_or_gone(self):
        for auto, what, prepare, action in self.actions():
            def after():
                self.next_start()
                names = self.look()
                if self.places():
                    self.assertEqual((auto, len(self.places()), [item['state'] for item in names]), ('on', 2, ['used']))
                    disk.disconnect(IMAGE, SIZE)
                    disk.free_name(FOLDER)
                else:  # Auto-mount may be written already, or still be there.
                    self.assertIn([item['state'] for item in names], ([], ['returns']) if auto == 'on' else ([],))
                    for item in names:
                        disk.free_name(item['folder'])
                self.nothing_left()
            with self.subTest(action=what, auto=auto):
                self.points(prepare, action, after)

    def test_while_linux_goes_on_the_next_look_or_disconnect_ends_it(self):
        for auto, what, prepare, action in self.actions():
            def after():
                self.look()
                disk.disconnect(IMAGE, SIZE)
                if auto == 'on':
                    disk.auto_mount(IMAGE, False)
                self.nothing_left()
            with self.subTest(action=what, auto=auto):
                self.points(prepare, action, after)

    def test_connecting_again_works_after_every_stop(self):
        for auto, what, prepare, action in self.actions():
            def after():
                disk.connect(IMAGE, SIZE, FOLDER, checks.UUID, 'off')
                self.assertEqual(len(self.places()), 2)
                disk.disconnect(IMAGE, SIZE)
                self.nothing_left()
            with self.subTest(action=what, auto=auto):
                self.points(prepare, action, after)

    def test_a_disk_of_an_earlier_version(self):
        """It kept no list of names, and its own program runs at the start until something new replaces it."""
        def prepare():
            disk.connect(IMAGE, SIZE, FOLDER, checks.UUID)
            self.names.unlink()
            self.program.write_text('earlier')

        def after():
            self.next_start()
            for item in self.look():
                self.assertEqual(item['state'], 'left')
                disk.free_name(item['folder'])
            self.assertFalse((self.root/FOLDER[1:]).exists())
            self.assertEqual((self.left(), self.table.read_text(), self.locked), ([], '# mine\n', set()))
        self.points(prepare, lambda: disk.disconnect(IMAGE, SIZE), after)

    def test_stopped_again_while_it_cleans_up(self):
        for what in ('connect', 'disconnect'):
            connect = lambda: disk.connect(IMAGE, SIZE, FOLDER, checks.UUID)
            action = connect if what == 'connect' else lambda: disk.disconnect(IMAGE, SIZE)
            first = 1
            while True:
                second = 1
                while True:
                    self.setUp()
                    if what == 'disconnect':
                        connect()
                    where = self.stop_at(first, action)
                    again = where and self.stop_at(second, self.next_start)
                    if again:
                        with self.subTest(action=what, stopped_at=where, then=again):
                            self.next_start()
                            self.nothing_left()
                        second += 1
                    else:
                        break
                if where is None:
                    break
                first += 1


if __name__ == '__main__':
    unittest.main()
