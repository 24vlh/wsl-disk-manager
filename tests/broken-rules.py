"""Breaks one rule of the engine at a time, in a copy, and shows that the tests notice it. Words as arguments try only the rules that contain them.
3/8 tries the third of eight parts, so several computers can share them. RULES_NOTICED is a file for the names of those that a test noticed. --names prints all names and breaks nothing.

A test that fails for another reason notices nothing. So the test that noticed a broken rule has to pass on the whole source right after it."""
import os, pathlib, queue, re, shutil, signal, subprocess, sys, tempfile
from concurrent.futures import ThreadPoolExecutor
home = pathlib.Path(__file__).resolve().parent.parent
faults = [
    ('the old file is not checked before it is deleted', 'Core/Files.cs', 'old.FileId == work.FileId && old.Length == work.Length && old.Modified == work.Modified, Codes.Changed', 'old.FileId == work.FileId, Codes.Changed'),
    ('a copy goes on although the disk was used', 'Core/Files.cs', 'bool same = old.Length == work.Length && old.Modified == work.Modified &&', 'bool same ='),
    ('Auto-mount stays on during a move', 'Core/Connections.cs', 'if (returns && (work.Kind is Kind.Move or Kind.MoveAll || work.IsResize))', 'if (returns && work.Kind == Kind.Move && work.Auto == false)'),
    ('the record goes before the list is saved', 'Core/Engine.cs', '        data.Save(saved, work.Kind == Kind.Move ? work.Path : null);\n        if (work.Once == false)', '        if (!work.IsAsked) data.Finish(work.Id);\n        data.Save(saved, work.Kind == Kind.Move ? work.Path : null);\n        if (work.Once == false)'),
    ('a new file is made under its final name', 'Core/Engine.cs', 'files.Create(work.Part, work.Image, work.Capacity);\n            part = Expect(work.Part', 'files.Create(work.Path, work.Image, work.Capacity);\n            return Expect(work.Path'),
    ('a refused connection keeps the file', 'Core/Connections.cs', 'if (ours) await Release(run, linux, work.Path, work.Image);', ''),
    ('lost writes are forgotten', 'Core/Connections.cs', 'run.Lost |= answer.Notes is { Length: > 0 };', 'run.Lost |= false;'),
    ('a twin is not refused', 'Core/Engine.cs', 'is var behind and not "detached") throw', 'is var behind and not ("detached" or "attached")) throw'),
    ('cut off: a dead disk counts as a copy', 'Core/Engine.cs', 'behind == "attached" ? Codes.Twin : Codes.CutOff', 'Codes.Twin'),
    ('cut off: a dead disk is connected over', 'Core/Engine.cs', 'is var behind and not "detached") throw', 'is var behind and not ("detached" or LinuxDisk.CutOff)) throw'),
    ('cut off: without an answer the disk is connected over', 'Core/Engine.cs', 'is var behind and not "detached") throw', 'is var behind and not ("detached" or LinuxDisk.Unclear)) throw'),
    ('cut off: without an answer other work begins', 'Core/Engine.cs', 'Refusal.Unless(await linux.Reach(image) is "attached" or "detached",', 'Refusal.Unless(await linux.Reach(image) is not LinuxDisk.CutOff,'),
    ('cut off: a disconnection begins and stops halfway', 'Core/Connections.cs', '        await NotCutOff(linux, work.Path, work.Image);\n', ''),
    ('cut off: a disconnection that was begun is forgotten', 'Core/Connections.cs', '        await NotCutOff(linux, work.Path, work.Image);\n', '        try { await NotCutOff(linux, work.Path, work.Image); } catch (Refusal) { data.Finish(work.Id); throw; }\n'),
    ('cut off: other work takes the folder away and stops', 'Core/Choices.cs', 'await NotCutOff(target, work.Path, work.Image);', ''),
    ('cut off: the row speaks of a copy', 'Core/States.cs', '        if (seen is { State: LinuxDisk.CutOff }) return (State.CutOff, Codes.CutOff);\n', ''),
    ('cut off: without an answer the row speaks of a copy', 'Core/States.cs', '        if (seen is { State: LinuxDisk.Unclear }) return (State.Unknown, Codes.CutOff);\n', ''),
    ('cut off: a Linux that does not answer says that the disk is dead', 'Core/States.cs', 'return images.ToDictionary(image => image, _ => LinuxDisk.Unclear);', 'return images.ToDictionary(image => image, _ => LinuxDisk.CutOff);'),
    ('cut off: a restart leaves the disk out', 'Core/Restart.cs', 'if (!view.Disk.Connected && view.Linux?.Folder is null) continue;', 'if (!view.Disk.Connected && view.Linux?.IsConnected != true) continue;'),
    ('WSL and not the file says whether a disk is free', 'Core/Engine.cs', 'catch (Refusal refusal) { said = refusal; }', 'catch (Refusal) { throw; }'),
    ('a disk that WSL keeps counts as free', 'Core/Engine.cs', 'if (left == 0) throw said ?? new Refusal(Codes.Held, facts: ("path", path));', 'if (left == 0) return;'),
    ('two operations share a disk', 'Core/Engine.cs', 'held = data.Hold(path, to);', 'held = data.Hold();'),
    ('the reason of WSL is thrown away', 'Platform/Wsl.cs', 'lines[false].Any() ? lines[false] : lines[true].Select(line => line[3..])', 'lines[false]'),
    ('the lines of a failed start run together', 'Platform/LinuxHelper.cs', "text.Append('\\n').Append(await errors", "text.Append(' ').Append(await errors"),
    ('a refused disconnect stays open', 'Core/Connections.cs', 'if (await Unchanged(linux, work.Image, before)) data.Finish(work.Id);', ''),
    ('a half-done disconnect is forgotten', 'Core/Connections.cs', 'if (await Unchanged(linux, work.Image, before)) data.Finish(work.Id);', 'data.Finish(work.Id);'),
    ('a refused file always belongs to an administrator', 'Platform/DiskFiles.cs', '            if (refused.NativeErrorCode == Native.Denied) return null;\n', ''),
    ('a file that a program holds is damaged', 'Platform/DiskFiles.cs', 'Unread(windows.NativeErrorCode) ?? (length', '(length'),
    ('a disk may be made smaller', 'Platform/DiskFiles.cs', 'capacity > file.Capacity', 'capacity > 0'),
    ('a disk with errors is copied first', 'Core/Resize.cs', 'if (part.Fault == Codes.FileMissing)', 'if (part.Fault == "never")'),
    ('a half-changed copy is used', 'Core/Resize.cs', 'if (isCopied && !await IsHealthy(run, linux, part))', 'if (isCopied && part.Fault == "never")'),
    ('a changed copy is used although the disk was used', 'Core/Resize.cs', 'bool isCopied = isBegun && isSame && part.Fault is null;', 'bool isCopied = part.Fault is null;'),
    ('half a change in the disk itself is not corrected', 'Core/Resize.cs', 'if (!run.Work.OnCopy && !(isBegun && await IsSound(run, linux, target)))', 'if (!run.Work.OnCopy)'),
    ('the disk itself is changed without a yes', 'Core/Resize.cs', 'Refusal.Unless(copy || accepted || IsCovered(path), Codes.NeedsBackup', 'Refusal.Unless(true, Codes.NeedsBackup'),
    ('a refused change leaves the disk disconnected', 'Core/Resize.cs', 'try { await Back(run, linux); }', 'try { await Task.CompletedTask; }'),
    ('Auto-mount stays on while the size changes', 'Core/Connections.cs', 'if (returns && (work.Kind is Kind.Move or Kind.MoveAll || work.IsResize))', 'if (returns && work.Kind == Kind.Move)'),
    ('the old file of a change is deleted unasked', 'Core/Resize.cs', 'if (run.Work.OnCopy) Step(run, "old", now => now with { Moment = Now });', 'if (run.Work.OnCopy) { files.Delete(files.Read(run.Work.Kept)); data.Finish(run.Work.Id); }'),
    ('the copy is not compared', 'Core/Files.cs', ': await files.Same(old, work.Part, done => run.Tell("compare", done, old.Length), run.Cancel);', ': await files.Same(old, work.Part, done => run.Tell("compare", done, old.Length), run.Cancel) ?? "none";'),
]
faults += [
    ('install: it is installed although the person said no', '../app/Asking.cs', 'if (await ask(lack, stop))', 'if (await ask(lack, stop) || (await work.Install(lack.Linux, lack.Kit)).Ok)'),
    ('install: the refused work does not go on afterwards', '../app/Asking.cs', 'Again.Value?.Invoke();\n                    continue;', 'return answer;'),
    ('install: the word of the package manager is enough', 'Core/Install.cs', 'await Lacks(target, kit, default) is { } still ?', 'await Task.FromResult<Refusal?>(null) is { } still ?'),
    ('install: a question comes out of nothing', '../app/Asking.cs', 'if (Quiet.Contains(method!.Name) || !method.ReturnType', 'if (!method!.ReturnType'),
    ('install: Linux ends before it has read everything', 'Platform/LinuxHelper.cs', 'head -c $3 >/dev/null; ', ''),
    ('install: the question counts in the time of the step', '../app/Asking.cs', 'Again.Value?.Invoke();', ''),
    ('install: a set that is half done begins again', '../app/Asking.cs', 'when disks.All(disk => !disk.Result.Ok) =>', '=>'),
]
faults += [
    ('restart: running work is cut off', 'Core/Restart.cs', 'data.Hold(paths) ??', 'data.Hold() ??'),
    ('restart: only what Linux shows comes back', 'Core/Restart.cs', 'if (!view.Disk.Connected && view.Linux?.Folder is null) continue;', 'if (view.Linux?.Folder is null) continue;'),
    ('restart: a lost write is not told', 'Core/Restart.cs', 'cancel)).Notes is { Length: > 0 }) left.Add(disk); }', 'cancel)).Notes is { Length: > 1000 }) left.Add(disk); }'),
    ('restart: one disk that gives no answer keeps the others from being written', 'Core/Restart.cs', 'catch (Refusal) { left.Add(disk); }', 'catch (Refusal) { return disks; }'),
    ('restart: it looks as if everything were written', 'Core/Restart.cs', 'if (unconfirmed.Count > 0) Tell("unsure");', ''),
    ('restart: Linux is asked to write to a disk whose drive was away', 'Core/Restart.cs', 'view.Linux is { State: LinuxDisk.CutOff or LinuxDisk.Unclear } || view is', 'view is'),
    ('restart: Linux is asked to write to a disk whose drive is still away', 'Core/Restart.cs', ' || view is { Linux.IsAttached: true, File.Fault: Codes.DriveMissing or Codes.FileMissing }', ''),
    ('restart: everything returns by itself from then on', 'Core/Restart.cs', 'Connect(disk.Path, home, folder, isOnce: isOnce)', 'Connect(disk.Path, home, folder, true, isOnce: isOnce)'),
    ('restart: the last moment to stop is missed', 'Core/Restart.cs', '            cancel.ThrowIfCancellationRequested();  // It may have waited here.\n', ''),
    ('places: the drive of the disk itself is offered', 'Core/Places.cs', '&& !drive.Folder[..2].Equals(path[..2], StringComparison.OrdinalIgnoreCase)', ''),
    ('places: the reserve is forgotten', 'Core/Places.cs', 'file + Rules.Reserve - drive.Free', 'file - drive.Free'),
    ('places: the drive under a disk does not count', 'Core/Places.cs', 'if (!to.File.IsFixedSize)', 'if (to.File.IsFixedSize)'),
    ('places: a disk with errors is offered', 'Core/Places.cs', 'view.State == State.Connected && view.Disk.Image', '(view.State is State.Connected or State.HasErrors) && view.Disk.Image'),
    ('names: a used one counts as left', 'Core/Connections.cs', 'kept.Contains(name.Folder) && name.State is not ("used" or "line")', 'kept.Contains(name.Folder)'),
    ('wish: a disconnect forgets it', 'Core/Connections.cs', 'data.SetReturns(work.Image, before.Auto);', '{ }'),
    ('wish: a second disconnect overwrites it', 'Core/Connections.cs', 'Auto: false } && (before.Rule is not null || before.Auto) &&', 'Auto: false } &&'),
    ('wish: the next connection does not know it', 'Core/Connections.cs', 'Auto = auto ?? data.Returns(file.Image.Value)', 'Auto = auto'),
    ('wish: it stays here while Linux knows better', 'Core/Engine.cs', 'data.SetReturns(work.Image, null);', '{ }'),
    ('wish: a move forgets it', 'Core/MoveAll.cs', 'data.SetReturns(work.Made, wish);', '{ }'),
    ('put back over: the disk leaves before the copy is compared', 'Core/Backups.cs', '                await Prove(run, source);\n                Step(run, "compared"', '                await Leave(run);\n                await Prove(run, source);\n                Step(run, "compared"'),
    ('put back over: the file of today is deleted', 'Core/Backups.cs', 'Refusal.Unless(files.Rename(today, run.Work.Kept), Codes.Other);', 'files.Delete(today);'),
    ('put back over: another file is put aside', 'Core/Backups.cs', 'Refusal.Unless(file.FileId == work.FileId && (IsHarmed(file) || file.Image == work.Image), Codes.Changed', 'Refusal.Unless(true, Codes.Changed'),
    ('put back over: a damaged disk is refused', 'Core/Backups.cs', 'if (file.Fault is { } fault && !IsHarmed(file))', 'if (file.Fault is { } fault)'),
    ('put back over: another disk is replaced', 'Core/Backups.cs', 'Refusal.Unless(saved.Image == source.Image, Codes.Exists, facts: ("path", path));', ''),
    ('put back over: Undo leaves the disk disconnected', 'Core/Backups.cs', 'return await Rejoin(run);\n        data.Finish(work.Id);', 'return new(End.Done);\n        data.Finish(work.Id);'),
    ('put back over: Undo leaves the copy', 'Core/Backups.cs', '        Discard(run);\n        // Until the copy', '        // Until the copy'),
    ('put back over: nobody is asked about the old file', 'Core/Backups.cs', 'Step(run, "old", now => now with { Moment = Now });  // Both files are complete. The old one waits for a yes.', 'data.Finish(run.Work.Id);'),
    ('put back over: the backup can be deleted meanwhile', 'Core/Store.cs', ' || Rules.Paths.Equals(work.Source, path)))', '))'),
    ('put back over: an interrupted copy is used', 'Core/Backups.cs', 'if (run.Work.NewId is null || files.Read(run.Work.Part).FileId != run.Work.NewId)', 'if (files.Read(run.Work.Part).Fault is not null)'),
    ('put back over: a damaged old file can never be deleted', 'Core/Files.cs', 'bool isHarmed = work.Kind == Kind.Replace && IsHarmed(old);', 'bool isHarmed = false;'),
]
faults += [
    ('open work does not come first', 'Core/Engine.cs', 'is { IsDone: false } work ? work : null;', 'is { IsDone: false, Path: "never" } work ? work : null;'),
    ('a running work of another program is shown as unfinished', 'Core/Engine.cs', 'data.Works.Where(work => !data.IsHeld(work.Path))', 'data.Works'),
    ('work that another program finished is done again', 'Core/Engine.cs', '() => (Find(), false)', '() => (now, false)'),
    ('an outdated copy is used', 'Core/Files.cs', 'else if (IsOutdated(work, file))', 'else if (IsOutdated(work, file) && to == "never")'),
    ('the last file with the data is deleted', 'Core/Files.cs', 'if (part.Fault == Codes.DriveMissing || !hasOriginal) run.Left', 'if (part.Fault == Codes.DriveMissing) run.Left'),
    ('a name in a Linux that never starts stays open', 'Core/Files.cs', '(work.IsDone || work.Code is not ("" or Codes.Cancelled))', 'work.Code is not ("" or Codes.Cancelled)'),
    ('a disk of a removed Linux cannot be released', 'Core/Connections.cs', '|| refusal.Code == Codes.Start && target is { Running: false } && isSure', ''),
    ('Linux does not learn the new place of a disconnected disk', 'Core/Files.cs', 'else await TellNewPlace(run, work.To!);', ''),
    ('Undo leaves the new place in Linux', 'Core/Files.cs', 'else if (work.Kind == Kind.Move && work.Auto == true) await TellNewPlace(run, work.Path);', ''),
    ('a backup is connected as a disk', 'Core/Connections.cs', '        Refusal.Unless(!file.IsProtected, Codes.Protected, facts: ("path", path));\n        var saved = data.Disk(path) ?? Follow', '        var saved = data.Disk(path) ?? Follow'),
    ('a damaged backup is put back', 'Core/Backups.cs', 'if (expected is null || hash == expected) return hash;', 'if (hash != "never") return hash;'),
    ('a backup of an earlier state counts', 'Core/Backups.cs', 'row.SourceModified == disk.Modified && ', ''),
    ('a finished backup is not described', 'Core/Backups.cs', 'if (run.Work is { Kind: Kind.Backup, IsPortable: false }) files.Describe(run.Work.To!, NoteOf(run.Work).Text());', ''),
    ('a second disk with the same IDs is put back', 'Core/Backups.cs', 'throw new Refusal(Codes.Twin, facts: ("path", disk.Path));', '{ }'),
    ('Undo is offered for a finished backup', 'Core/Files.cs', 'Kind.Backup or Kind.PutBack or Kind.Clone => work.NewId is null,', 'Kind.Backup or Kind.PutBack or Kind.Clone => true,'),
    ('a disk that is put back elsewhere keeps its old place in Linux', 'Core/Backups.cs', 'if (saved.DistributionId is not null) await TellNewPlace(run, made.Path);', ''),
    ('a connected new disk is formatted again', 'Core/Engine.cs', 'disk.Image == work.Image && disk.IsConnected)) return await Mount(run, linux, file);', 'disk.Image == Guid.Empty && disk.IsConnected)) return await Mount(run, linux, file);'),
    ('a clone keeps the filesystem ID', 'Core/Backups.cs', 'if (before == work.NewUuid) return;', 'if (before != Guid.Empty) return;'),
    ('a clone that Linux refuses stays', 'Core/Backups.cs', 'try { await Revert(run); }', 'try { await Task.CompletedTask; }'),
    ('Undo of a clone forgets that WSL has it', 'Core/Files.cs', 'Refusal.Unless(await IsFree(run, work.Part), Codes.Held, facts: ("path", work.Part));\n            Discard(run);', 'Discard(run);'),
    ('a packed ZIP counts as a backup', 'Platform/OldBackup.cs', ' || BitConverter.ToUInt16(head, 8) != 0', ''),
    ('the sum of a ZIP is not looked at', 'Core/Files.cs', 'old.Offset > 0 ? await files.Digest(files.Read(work.Part), done => run.Tell("compare", done, old.Length), run.Cancel)', 'old.Offset > 0 ? work.Sha256'),
    ('the input begins with a mark', 'Platform/Wsl.cs', 'StandardInputEncoding = new UTF8Encoding(false)', 'StandardInputEncoding = new UTF8Encoding(true)'),
    ('something is written into an input that nobody reads', 'Platform/Wsl.cs', 'process.StandardInput.Close();\n        Task<string> output', 'process.StandardInput.Write("\\n"); process.StandardInput.Close();\n        Task<string> output'),
    ('the disk of a Linux system can be allowed', 'Core/Connections.cs', '        NotSystem(await wsl.Distributions(run.Cancel), path);\n        var file = files.Read(path);\n        if (file.Fault == Codes.Access)', '        var file = files.Read(path);\n        if (file.Fault == Codes.Access)'),
    ('Windows is asked for a file that is allowed', 'Core/Connections.cs', 'if (file.Fault == Codes.Access)\n        {\n            run.Tell("permit");', 'if (file.Fault != Codes.FileMissing)\n        {\n            run.Tell("permit");'),
    ('copy files: what WSL has for the work is not written down', 'Core/CopyFiles.cs', 'now => now with { Lent = [.. now.Lent.Union(free)] }', 'now => now'),
    ('copy files: the finished copy is not recognised', 'Core/CopyFiles.cs', 'room, work.Id, run.Tell', 'room, Guid.NewGuid(), run.Tell'),
    ('copy files: the end is not written down before Linux forgets it', 'Core/CopyFiles.cs', 'Step(run, "close", now => now with { Copy = done });', ''),
    ('copy files: a refused copy stays open', 'Core/CopyFiles.cs', 'else if (!isOpen) data.Finish(work.Id);', ''),
    ('copy files: a stopped copy is forgotten', 'Core/CopyFiles.cs', 'if (!isOpen) data.Finish(work.Id);', 'data.Finish(work.Id);'),
    ('copy files: a stopped copy keeps the disks', 'Core/CopyFiles.cs', 'await GiveBack(run, linux);\n                if (!isOpen && work.Kind == Kind.MoveAll)', 'if (!isOpen && work.Kind == Kind.MoveAll)'),
    ('copy files: the drive of Windows is not looked at', 'Core/CopyFiles.cs', 'long room = to.IsFixedSize ? 0 :', 'long room = to.Capacity > 0 ? 0 :'),
    ('move all: the other disk is not looked at', 'Core/MoveAll.cs', 'Refusal.Unless(await linux.IsEmpty(new(work.Made, to.Capacity, work.NewUuid)), Codes.NotEmpty, facts: ("path", work.To));', ''),
    ('move all: the old disk comes back by itself', 'Core/Connections.cs', 'work.Kind is Kind.Move or Kind.MoveAll || work.IsResize', 'work.Kind is Kind.Move || work.IsResize'),
    ('move all: a free old disk comes back by itself', 'Core/MoveAll.cs', 'else if (now.Auto)', 'else if (now.Auto && now.IsConnected)'),
    ('move all: the new disk does not come back by itself', 'Core/MoveAll.cs', 'work.Takes ? work.Auto == true : null', 'null'),
    ('move all: undo forgets the other disk', 'Core/MoveAll.cs', 'await Join(run, linux, work.ToFolder, null);', ''),
    ('move all: undo forgets that it comes back by itself', 'Core/MoveAll.cs', 'if (!work.Connect && work.Auto == true) await WishAgain(run);\n        // It came', 'if (work.Step == "never") return new(End.Done);\n        // It came'),
    ('move all: a refused copy leaves the old disk out', 'Core/CopyFiles.cs', 'if (!isOpen && work.Kind == Kind.MoveAll) await UndoMoveAll(run, hasPart: false);\n                else if (!isOpen)', 'if (!isOpen)'),
    ('move all: the name is lost', 'Core/MoveAll.cs', 'Title = work.NewTitle ?? other.Title', 'Title = other.Title'),
    ('move all: a deleted disk stays in the list', 'Core/Files.cs', 'if (delete && work.Kind == Kind.MoveAll) data.Forget(place);', ''),
    ('move all: a disk that was moved by hand is forgotten', 'Core/Files.cs', 'if (delete && work.Kind == Kind.MoveAll)', 'if (work.Kind == Kind.MoveAll && files.Read(place).Fault == Codes.FileMissing)'),
    ('holders: a Windows program is asked in Linux', 'Core/Holders.cs', 'programs.Where(program => program.CanEnd)', 'programs'),
    ('holders: a program is ended without a yes', 'Core/Holders.cs', 'linux.End(image, [.. some], byForce)', 'linux.End(image, [.. some], true)'),
    ('holders: a stopped Linux is started', 'Core/Holders.cs', "all.FirstOrDefault(item => item.Id == some.Key) is not { Running: true } target", "all.FirstOrDefault(item => item.Id == some.Key) is not { } target"),
    ('holders: the list does not name them', 'Core/States.cs', 'holders.Add((disk.Image, await linux.Holders(disk.Image)))', 'holders.Clear()'),
    ('the work is done on the thread of the window', 'Core/Engine.cs', 'Away<T>(Func<Task<T>> work) => Task.Run(work);', 'Away<T>(Func<Task<T>> work) => work();'),
    ('a disk goes on writing after an error', 'Core/Engine.cs', '        await linux.Guard(new(work.Image, work.Capacity, work.Uuid));\n', ''),
    ('a connected disk with errors is shown as right', 'Core/States.cs', '            if (seen.Errors > 0) return (State.HasErrors, "");\n', ''),
    ('a free disk with errors is shown as right', 'Core/States.cs', 'file.Volume is { HasErrors: true } ? State.HasErrors : State.Off', 'State.Off'),
    ('a file that another program has open is called damaged', 'Core/States.cs', 'Codes.InUse or Codes.Other => (State.Unknown, fault), ', ''),
    ('a connected disk is unknown while its file is held', 'Core/States.cs', 'file.Fault == Codes.InUse && seen is { IsAttached: true }', 'false'),
    ('a backup that another program has open counts as changed', 'Core/Backups.cs', 'file.IsUnread ? file.Fault! : row.FileId', 'row.FileId'),
    ('a backup that nobody could read counts as wrong', 'Core/Backups.cs', '        if (file.IsUnread) throw new Refusal(file.Fault!, facts: ("path", backup));\n', ''),
    ('a rest that nobody could read is deleted', 'Core/Search.cs', '        Refusal.Unless(!file.IsUnread, file.Fault ?? "", facts: ("path", path));\n', ''),
    ('the mark of an error is not read by Windows', 'Platform/Volumes.cs', '(super[58] & 2) != 0 || Number(super, 404) != 0', 'false'),
    ('search: a rest is taken for a disk', 'Core/Search.cs', 'Rules.IsPart(path) ? Role.Rest : file.IsProtected', 'file.IsProtected'),
    ('search: a copy with another disk ID is another disk', 'Core/Search.cs', 'uuid != Guid.Empty && uuid == Uuid(other);', 'uuid == Guid.Empty && uuid == Uuid(other);'),
    ('search: files of one date are not equal', 'Core/Search.cs', ': newest.Length == 1 ? (newest[0]', ': newest.Length > 0 ? (newest[0]'),
    ('search: the connected file is not the best', 'Core/Search.cs', 'found.File.InUse == true).ToArray() is [var used]', 'found.File.InUse is null).ToArray() is [var used]'),
    ('search: the part of open work is a rest', 'Core/Search.cs', 'if (busy.Contains(path)) continue;', ''),
    ('search: the disk of a Linux system is shown', 'Core/Search.cs', 'if (own.Contains(path)) { systems++; continue; }', ''),
    ('search: what was found is lost after a stop', 'Core/Search.cs', 'catch (Exception error) { result = Result.Of(error, cancel.IsCancellationRequested); }\n        try', 'catch (Exception error) { return Result.Of(error, cancel.IsCancellationRequested); }\n        try'),
    ('search: Linux is not asked', 'Core/Search.cs', 'seen = (await look).Others;', 'await look;'),
    ('a disk that is found loses its Linux', 'Core/Connections.cs', 'uuid, found?.Distribution, found?.Folder', 'uuid, null, null'),
    ('files: a copy beside the disk is taken for the moved file', 'Core/Inspect.cs', ' && files.Read(known.Path).Fault == Codes.FileMissing }', ' }'),
    ('a rest that may be the last file goes without a yes', 'Core/Search.cs', 'if (file.Image is { } image && !accepted)', 'if (file.Image is { } image && stays == "never")'),
    ('a rest is the file that stays', 'Core/Search.cs', '!Rules.IsPart(stays) && ', ''),
    ('another file with the name of a rest is deleted', 'Core/Search.cs', 'Refusal.Unless(file.FileId == fileId, Codes.Changed, facts: ("path", path));', ''),
    ('the part of open work is deleted', 'Core/Search.cs', '!data.Works.Any(work => Rules.Paths.Equals(work.Part, path))', 'data.Works.Length >= 0'),
    ('the list follows although the file is there', 'Core/Search.cs', 'files.Read(disk.Path).Fault == Codes.FileMissing && data.WorkAt', 'data.WorkAt'),
    ('the list follows although the drive is away', 'Core/Search.cs', 'files.Read(disk.Path).Fault == Codes.FileMissing && data.WorkAt', 'files.Read(disk.Path).Fault is Codes.FileMissing or Codes.DriveMissing && data.WorkAt'),
    ('search: every ZIP is a backup', 'Platform/Finder.cs', ' && OldBackup.Begins(entry.ToFullPath())', ''),
    ('search: a closed folder is not counted', 'Platform/Finder.cs', 'Closed + 1, Folders', 'Closed, Folders'),
    ('a freed name takes the disk away from where it is now', 'Core/Connections.cs', 'run.Work.IsDone && data.Disk(run.Work.Path) is { Connected: true } again', 'run.Work.Step == "never" && data.Disk(run.Work.Path) is { Connected: true } again'),
    ('once: the choice that is saved is lost', 'Core/Engine.cs', 'if (work.Once == true) data.SetOnce(work.Image, work.Saved ?? new());', ''),
    ('once: Linux brings the disk back', 'Core/Engine.cs', 'isOnce || isPaused ? false : work.Auto', 'isPaused ? false : work.Auto'),
    ('start: nobody hears why a disk did not come back', 'Core/States.cs', 'State == State.Off && Linux is { Auto: true, Problem: { Length: > 0 } why } ? why : null', 'null'),
    ('once: a wish that only Linux knew is lost', 'Core/Engine.cs', 'if ((isOnce || isPaused) && (await Standing(linux, work.Image)).Auto) data.SetReturns(work.Image, true);', ''),
    ('once: a new choice leaves the one before behind', 'Core/Engine.cs', 'if (work.Once == false) data.SetOnce(work.Image, null);', ''),
    ('pause: a new connection tells Linux its wish', 'Core/Engine.cs', 'isOnce || isPaused ? false : work.Auto', 'isOnce ? false : work.Auto'),
    ('pause: what Linux knew is not kept here', 'Core/Choices.cs', 'data.SetReturns(disk.Image, true);\n                    await linux.Auto(disk.Image, false', 'await linux.Auto(disk.Image, false'),
    ('restart: nobody finishes the disconnection of a disk that WSL held', 'Core/Restart.cs', 'foreach (var (disk, work) in leaving) freed.Add((disk, await Continue(work)));', ''),
    ('restart: a disk from elsewhere stays for good', 'Core/Restart.cs', 'view.IsOnce || view.Linux is { Folder: not null, Rule: null }', 'view.IsOnce'),
    ('choice: Linux is to bring a disk back to the place before', 'Core/Choices.cs', 'isThere && returns && data.Pause.Since is null', 'returns && data.Pause.Since is null'),
    ('choice: another file than the disk in Linux is kept', 'Core/Choices.cs', 'Refusal.Unless(file.Image == image, Codes.Changed, facts: ("path", path)); ', ''),
    ('choice: a folder of Linux itself can be used', 'Core/Rules.cs', ' && !System().IsMatch(folder)', ''),
    ('state: a disk that is closed to the person counts as connected', 'Core/States.cs', '"none" => State.Closed', '"none" => State.Connected'),
    ('state: a Linux that only sees the disk speaks for the one that is off', 'Core/States.cs', 'if (!seen.IsConnected && !asked && saved.Connected && home is not null)', 'if (!seen.IsConnected && !asked && home is { Running: null })'),
    ('state: a Linux that only sees the disk becomes its own', 'Core/States.cs', 'linux is { Folder: not null } or { Rule: not null } ? from', 'linux is not null ? from'),
    ('state: an answer that nobody gave is a yes', 'Core/States.cs', '_ => State.Unsure', '_ => State.Connected'),
    ('state: nobody says that the Linux of a disk is gone', 'Core/States.cs', '(state, code) = (State.LinuxGone, Codes.NoLinux);', 'code = Codes.NoLinux;'),
    ('held: a Linux that does not answer is not named', 'Core/Choices.cs', 'catch (Refusal) { silent.Add(system.Name); }', 'catch (Refusal) { }'),
]
# Files, checks and repairs, several disks at once, moves with a look first, and the way back
faults += [
    ('look: a disk that nobody uses is given to WSL', 'Core/Inside.cs', 'if (file.InUse == true) return await Ask(file, ask, _ => { }, cancel);\n            Refusal', 'if (file.InUse is not null) return await Ask(file, ask, _ => { }, cancel);\n            Refusal'),
    ('look: a disk that Windows uses is asked in Linux', 'Core/Inside.cs', 'Refusal.Unless(isThere, Codes.OpenInWindows, facts: ("path", file.Path));', ''),
    ('look: another filesystem is read', 'Core/Inside.cs', 'Refusal.Unless(file.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", file.Volume?.Type));', ''),
    ('look: a wrong name is no refusal', 'Core/Inside.cs', 'Refusal.Unless(reader.Find(pick) is not null, Codes.Gone, facts: ("path", pick));', '{ }'),
    ('look: work that ended during the look counts as stopped', 'Core/States.cs', 'works = [.. data.Works.Where(item => works.Any(before => before.Id == item.Id))];', ''),
    ('keep: an old note of Linux names the file', '../app/EngineWork.cs', '{ Fault: null } noted && noted.Image == disk.Image)', '{ Fault: null } noted)'),
    ('look: an answer that began earlier replaces a newer one', '../app/EngineWork.cs', 'if (number > newest) (newest, seen)', 'if (number > 0) (newest, seen)'),
    ('look: a file with two names counts twice', 'Core/Inside.cs', 'if (entry.Has is not { Names: > 1 } has || seen.Add(has.Node)) bytes += entry.Size;', 'if (entry.Has is not { Names: > 1 } has || seen.Add(has.Node) || count > 0) bytes += entry.Size;'),
    ('copy files: a backup is given to WSL', 'Core/CopyFiles.cs', 'bool isRead = left.InUse != true && (from is null || left.IsProtected);', 'bool isRead = left.InUse is null;'),
    ('copy files: names are taken without a question', 'Core/CopyFiles.cs', 'if (open.Length == 0 && found.More == 0) return;', 'if (open.Length >= 0 && found.More == 0) return;'),
    ('copy files: what a backup does not give back is not named', 'Core/CopyFiles.cs', '                        giver.Unread(path);\n                        continue;', '                        giver.Unread("");\n                        continue;'),
    ('copy files: the same file is asked about', 'Core/CopyFiles.cs', 'EntryKind.File => name.Sha256 is { } sum && Try(', 'EntryKind.File => name.Sha256 is { Length: 1 } sum && Try('),
    ('copy files: the answer for one name is lost', 'Core/CopyFiles.cs', 'work.Answers?.GetValueOrDefault(name.Path, work.Names) ?? work.Names;', 'work.Names;'),
    ('copy files: a backup is attached for a copy after all', 'Core/CopyFiles.cs', 'if (work.IsRead) await Lend(run, linux, to); else await Lend(run, linux, from, to);', 'await Lend(run, linux, from, to);'),
    ('copy files: the rest of a copy stays', 'Core/CopyFiles.cs', '            if (await linux.DropCopy(work.Image, new(work.Made, to.Capacity, work.NewUuid), work.Inner, run.Tell)) Step(run, run.Work.Step, now => now with { IsLeft = true });\n', ''),
    ('take out: a folder of the person is written into', 'Core/TakeOut.cs', 'Refusal.Unless(!files.Exists(folder), Codes.Exists, facts: ("path", folder));', ''),
    ('compare: a folder that is gone counts as one file', 'Core/Compare.cs', '            if (entry.Kind == EntryKind.Folder)\n            {\n                foreach', '            if (entry.Kind == EntryKind.Unread)\n            {\n                foreach'),
    ('take out: what Windows wrote is not compared', 'Core/TakeOut.cs', 'Refusal.Unless(file.Seal(length, time) == sha256, Codes.Different, facts: ("path", path));', 'file.Seal(length, time);'),
    ('take out: half a folder stays', 'Core/TakeOut.cs', '                files.DeleteFolder(work.Bag);\n                data.Finish(work.Id);\n                throw;', '                data.Finish(work.Id);\n                throw;'),
    ('take out: an earlier attempt is mixed in', 'Core/TakeOut.cs', '                files.DeleteFolder(work.Bag);  // What an earlier attempt left cannot be compared any more.\n', ''),
    ('take out: two names become one file', 'Core/TakeOut.cs', 'for (int number = 2; !used.Add(free); number++)', 'for (int number = 2; !used.Add(free) && number < 2; number++)'),
    ('take out: another name is not told', 'Core/TakeOut.cs', 'if (free != name && ++renamedCount <= Shown) renamed.Add(new(path, free));', 'renamedCount += 0;'),
    ('take out: what stays is not told', 'Core/TakeOut.cs', 'if (++leftCount <= Shown) left.Add(new(path, why));', 'leftCount += 0;'),
    ('take out: the room is not looked at', 'Core/TakeOut.cs', '        CheckRoom(run.Work.Bag, total);\n', ''),
    ('check: a check repairs', 'Core/Files.cs', 'repair ? "repair" : "examine"', '"repair"'),
    ('check: a disk with errors goes back to Linux', 'Core/Files.cs', 'if (work.Connect && !health.IsDamaged) return', 'if (work.Connect) return'),
    ('repair: nobody asks for a backup', 'Core/Files.cs', ': accepted || IsCovered(path) ? Check(', ': accepted || path != "" ? Check('),
    ('search: the swap file of WSL is offered as a disk', 'Core/Search.cs', '            if (known is null && IsSwap(file) && seen.All(item => item.Disk.Image != file.Image)) { systems++; continue; }\n', ''),
    ('repair: a repair is stopped in the middle', 'Core/Files.cs', '            if (repair) run.MustFinish("check");\n', ''),
    ('repair: it goes on without the backup', 'Core/Backups.cs', "bool isSame = part.Fault is null && part.Image == old.Image && await files.Digest(part, done => run.Tell(\"compare\", done, old.Length), run.Cancel) == sum;", 'bool isSame = part.Fault is null;'),
    ('remove: the disk leaves the list before its backup is good', 'Core/Backups.cs', '        var made = Note(run);\n        // The backup', '        if (work.Next == Next.Forget) data.Forget(work.Path);\n        var made = Note(run);\n        // The backup'),
    ('remove: the disk comes back by itself', 'Core/Backups.cs', 'Kind = Kind.Disconnect, Auto = false, Connect = false,', 'Kind = Kind.Disconnect, Auto = null, Connect = false,'),
    ('set: a copy begins while another disk is in use', 'Core/Sets.cs', 'null, set, true, step => progress', 'null, set, false, step => progress'),
    ('set: a disk that cannot leave stops nobody', 'Core/Sets.cs', '            if (done[path].Ok) continue;\n', '            if (done[path].Code != "never") continue;\n'),
    ('set: two files get one name', 'Core/Sets.cs', 'for (int number = 2; !stems.Add(stem); number++) stem = $"{plain}-{number}";', 'for (int number = 2; !stems.Add(stem) && number < 2; number++) stem = $"{plain}-{number}";'),
    ('set: one that came later is said to be of the same moment', 'Core/Sets.cs', 'view?.Record.Started > set.Moment', 'false'),
    ('set: a disk that was left out does not go back', 'Core/Sets.cs', 'var back = await Undo(id);', 'var back = await Task.FromResult(result);'),
    ('set: the room for all is not looked at', 'Core/Sets.cs', '            CheckRoom(Rules.Join(folder, "disk.vhdx"), disks.Sum(disk => files.Read(disk.Path).Length) + Rules.Reserve);\n', ''),
    ('set: the backups do not know each other', 'Core/Backups.cs', 'data.Disk(work.Path)?.Title, work.Folder, work.Modified) { Set = work.Set };', 'data.Disk(work.Path)?.Title, work.Folder, work.Modified);'),
    ('rebuild: another file is written over', 'Core/Sets.cs', 'Refusal.Unless(!files.Exists(file) || List(files.Text(file)) is not null, Codes.Exists, facts: ("path", file));', ''),
    ('rebuild: the disks come back by themselves', 'Core/Sets.cs', 'await Disconnect(paths[at], true, step', 'await Disconnect(paths[at], false, step'),
    ('rebuild: the ones before are forgotten', 'Core/Sets.cs', '[.. before.Where(row => rows.All(other => other.Image != row.Image)), .. rows[..(at + 1)]]', '[.. rows[at..(at + 1)]]'),
    ('rebuild: a list with a place on a server is taken', 'Core/Sets.cs', 'row.Image != Guid.Empty && Rules.IsLocal(row.Path) && Rules.IsImage(row.Path)', 'row.Image != Guid.Empty'),
    ('rebuild: what came back by itself is not known', 'Core/Sets.cs', 'data.SetReturns(row.Image, row.Returns);', ''),
    ('rebuild: a disk that is back still waits', 'Core/Sets.cs', 'is not { Connected: true })) is { Length: > 0 } rows', 'is not { Capacity: -1 })) is { Length: > 0 } rows'),
    ('look first: the new disk takes over by itself', 'Core/MoveAll.cs', 'if (run.Work is { IsLook: true, IsSwitching: false })', 'if (run.Work is { IsLook: true, IsSwitching: true })'),
    ('look first: a used copy takes over', 'Core/MoveAll.cs', 'Refusal.Unless(used.Files == 0, Codes.Used,', 'Refusal.Unless(used.Files >= 0, Codes.Used,'),
    ('look first: what came later is lost', 'Core/MoveAll.cs', 'var copied = await linux.Refresh(source, dest, moment, run.Tell, run.Cancel);', 'var copied = await Task.FromResult(new CopiedFiles(0, moment));'),
    ('look first: a disk from before is deleted', 'Core/MoveAll.cs', '&& (!delete || work.IsNewDisk), async run', ', async run'),
    ('look first: after a stop the own files count as somebody else\'s', 'Core/MoveAll.cs', 'Step(run, "files", now => now with { Moment = 0 });', 'Step(run, "files");'),
    ('look first: a stopped look leaves the new disk', 'Core/MoveAll.cs', 'if (run.Work.IsNewDisk) await DropNew(run);', ''),
    ('look first: a refused change of place leaves the old disk out', 'Core/MoveAll.cs', 'try { await (run.Work.Asked is { } asked ? AskAgain(run, asked) : UndoSwitch(run)); }', 'try { await Task.CompletedTask; }'),
    ('back: an old disk that was used is taken', 'Core/MoveAll.cs', 'Refusal.Unless(old.Fault is null && old.FileId == asked.FileId && old.Length == asked.Length && old.Modified == asked.Modified,', 'Refusal.Unless(old.Fault is null,'),
    ('back: the newer one is deleted', 'Core/MoveAll.cs', 'IsBack = !asked.IsBack, Asked = asked with { Asked = null }', 'IsBack = !asked.IsBack'),
    ('back: what was written later is not told', 'Core/MoveAll.cs', 'item.Entry.Has?.Changed > moment', 'item.Entry.Has?.Changed > long.MaxValue - 1'),
    ('stop: the last safe moment is not asked again', 'Core/Engine.cs', '            Tell(step);\n            Cancel.ThrowIfCancellationRequested();\n', '            Tell(step);\n'),
    ('stop: a work that has to finish still ends', 'Core/Engine.cs', 'Cancel = default;  // From here on no Stop counts.', ''),
    ('stop: the button comes back after the last safe moment', 'Core/Engine.cs', 'CanStop = !mustFinish }', 'CanStop = !mustFinish || inner.Total == 0 }'),
    ('stop: Linux is not heard to its end', 'Platform/LinuxHelper.cs', '                        // Leaving here at once would let the next question read the rest of this answer.\n                        failed = reason;\n                        Halt();', '                        failed = reason;\n                        throw;'),
    ('reader: a wrong entry of a file is believed', 'Platform/DiskReader.cs', 'Volumes.Require(written == (isLong ? sum : sum & 0xffff));', '_ = written == (isLong ? sum : sum & 0xffff);'),
    ('reader: a wrong map of a file is believed', 'Platform/DiskReader.cs', 'Volumes.Require(from >= least);', ''),
    ('reader: a name with a slash is believed', 'Platform/DiskReader.cs', 'Volumes.Require(!text.ContainsAny((byte)0, (byte)\'/\'));', ''),
    ('reader: a feature that nobody knows is skipped', 'Platform/DiskReader.cs', '(features & ~Known) == 0 && ', ''),
    ('reader: what Linux did not finish is not told', 'Platform/DiskReader.cs', 'IsBehind = plan.IsUnfinished || (features & 4) != 0;', 'IsBehind = plan.IsUnfinished;'),
    ('reader: the end of a block of names says what the block is', 'Platform/DiskReader.cs', 'if (tree == 0) return', 'if (tree >= 0) return'),
    ('reader: a wrong tree over the names is believed', 'Platform/DiskReader.cs', 'new byte[4]) == Volumes.Number(block, end + 4);', 'new byte[4]) + 0L >= 0;'),
    ('reader: what Windows did not finish is not told', 'Platform/DiskReader.cs', 'IsBehind = plan.IsUnfinished || (features & 4) != 0;', 'IsBehind = (features & 4) != 0;'),
]
if sys.argv[1:] == ['--names']: sys.exit(print(*(fault[0] for fault in faults), sep='\n'))
words = [word for word in sys.argv[1:] if not re.fullmatch(r'\d+/\d+', word)]
faults = [fault for fault in faults if not words or any(word in fault[0] for word in words)]
for part, parts in (map(int, word.split('/')) for word in sys.argv[1:] if word not in words):
    if not 1 <= part <= parts: sys.exit(f'There is no part {part} of {parts}.')
    faults = faults[part - 1::parts]

# One copy for the whole run. Somebody may go on writing in the source meanwhile, and half of a change does not compile.
kept = tempfile.TemporaryDirectory()
source = pathlib.Path(kept.name)
for part in 'app', 'engine', 'linux', 'tests':
    shutil.copytree(home/part, source/part, ignore=shutil.ignore_patterns('bin', 'obj', 'Lab', 'Window', 'vm'))
for file in home.glob('*.*'):
    if file.is_file(): shutil.copy(file, source)

lost = [name for name, file, old, new in faults if (source/'engine'/file).read_text().count(old) != 1]
if lost: sys.exit('Not found exactly once in the code: ' + ', '.join(lost))
print(len(faults), 'rules', flush=True)

def tests(folder, *only):
    """What the tests say. A broken rule can also make them wait for ever, so they get ten minutes."""
    # Tests that are ended in the middle leave their files, so these lie in a folder that goes in any case.
    with tempfile.TemporaryDirectory(prefix='broken-rules-', dir='/dev/shm' if os.path.isdir('/dev/shm') else None, ignore_cleanup_errors=True) as own:
        run = subprocess.Popen(['dotnet', str(folder/'tests/Engine/bin/Release/net10.0-windows/Tests.dll'), *only], stdout=subprocess.PIPE, text=True, start_new_session=True, env={**os.environ, 'TESTS_IN': own})
        try:
            return run.communicate(timeout=600)[0]
        except subprocess.TimeoutExpired:
            os.killpg(run.pid, signal.SIGKILL)
            return run.communicate()[0] + '\nThe tests did not end.'
        finally:
            # .NET and Python both stop at a name that is no text.
            subprocess.run(['rm', '-rf', '--', *map(str, pathlib.Path(own).iterdir())])

def build(folder):
    return subprocess.run(['dotnet', 'build', str(folder/'tests/Engine'), '-c', 'Release', '-v', 'quiet', '-m:2', '-nodeReuse:false', '-p:UseSharedCompilation=false'], capture_output=True, text=True)

def attempt(number, slots):
    name, file, old, new = faults[number]
    here = slots.get()
    try:
        # Every place keeps its copy, so only what the broken rule touches is compiled again.
        if not (here/'engine').exists():
            shutil.copytree(source, here, dirs_exist_ok=True)
        whole = (source/'engine'/file).read_text()
        (here/'engine'/file).write_text(whole.replace(old, new))
        said = build(here)
        out = said.stdout
        if not said.returncode:
            # Most broken rules show in the fast tests. All of them, with the slow ones, run only for the others.
            for group in 'Operation:', 'Connection:', 'File:', 'Set:', 'Window:', 'State:', 'Platform:', 'Reader:', 'Install:', None:
                out = tests(here, *([group] if group else []))
                if ' passed, 0 failed.' not in out: break
        (here/'engine'/file).write_text(whole)
    finally:
        slots.put(here)
    found = [line.split('FAILED')[1].strip() for line in out.splitlines() if line.startswith('FAILED')]
    # Without a last line the tests did not end, or the changed code did not compile. That proves nothing.
    verdict = 'NOT NOTICED' if ' passed, 0 failed.' in out else 'NO ANSWER ' + out[-300:]
    # A part of a run that ended in the middle has no name, and nobody knows why it ended.
    named = next((test for test in found if ': ' in test), None)
    if found and not named: verdict = 'NO ANSWER ' + found[0]
    if named:
        verdict, again = named, tests(sound, named)
        if ' passed, 0 failed.' not in again or again.startswith('0 passed'):
            named, verdict = None, f'NO ANSWER "{named}" fails without the broken rule too: ' + again[-300:]
    print(f'{name}: {verdict}', flush=True)
    if named and (noticed := os.environ.get('RULES_NOTICED')):
        with open(noticed, 'a') as file: file.write(name + '\n')
    return not named


# On a computer that others use too, SIDE=3 and nice leave them room.
side = int(os.environ.get('SIDE', 8))
with tempfile.TemporaryDirectory() as folder, ThreadPoolExecutor(side) as pool:
    sound = pathlib.Path(folder)/'sound'
    shutil.copytree(source, sound)
    if (said := build(sound)).returncode: sys.exit('The source does not compile: ' + said.stdout[-600:])
    slots = queue.Queue()
    for number in range(side): slots.put(pathlib.Path(folder)/str(number))
    sys.exit(sum(pool.map(lambda number: attempt(number, slots), range(len(faults)))))
