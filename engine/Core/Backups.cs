using System.Text.Json;
using System.Text.Json.Serialization;

namespace WslDisks;

/// <summary>An entry of backups.json. Another product reads this file, so names and meaning stay.</summary>
/// <param name="Source">The disk file on Windows when the backup was made.</param>
/// <param name="Output">The backup itself.</param>
/// <param name="Verified">When the whole backup was last read from its drive and was right. Null when that is not so any more.</param>
/// <param name="SourceModified">The date of the disk file at that moment. Another date now means that the disk was used since.</param>
public sealed record BackupRecord(Guid Id, Guid Group, DateTimeOffset Started, string Source, Guid Image, Guid Uuid, string Output, DateTimeOffset? Verified = null, string? Hash = null,
    string? Reason = null, string? Title = null, string? Mount = null, int Expected = 0, string? Manifest = null, string? FileId = null, long? Bytes = null, DateTime? Modified = null,
    string? Status = null, DateTimeOffset? LastVerified = null, bool Handoff = false, DateTime? SourceModified = null)
{
    /// <summary>The disks that were backed up together with this one. Null for a backup of its own.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public BackupSet? Set { get; init; }
}

/// <summary>Several disks at the same moment, because only then their files fit together. Every backup of the set carries all of this.</summary>
/// <param name="Moment">When all of them had left Linux. A backup that began later is one that was tried again.</param>
public sealed record BackupSet(Guid Id, string Name, DateTimeOffset Moment, SetMember[] Disks);
public sealed record SetMember(Guid Image, string Title, string? Folder);

/// <summary>What happens with the disk after a good backup. Without a good one it always goes back to where it was.</summary>
public enum Next
{
    /// <summary>It goes back to where it was.</summary>
    Return,
    /// <summary>Linux repairs it, and then it goes back.</summary>
    Repair,
    /// <summary>It leaves Linux and the list. The disk file stays.</summary>
    Forget,
    /// <summary>It leaves Linux for good, also after a restart, and stays in the list.</summary>
    Leave
}

/// <summary>
/// What stands beside a backup, in a file with its name and .json. With it the backup can be found and put back on another PC, without any list. It names no place on Windows.
/// </summary>
public sealed record BackupNote(int Version, Guid Id, DateTimeOffset Created, Guid Image, Guid? Uuid, long Capacity, long Bytes, string Sha256, string? Title, string? Folder, DateTime SourceModified)
{
    public const int Format = 3;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public BackupSet? Set { get; init; }

    /// <summary>A backup in one file has no number of its own. The sum of its disk gives one, and it is the same on every PC.</summary>
    public static Guid Number(string sha256) => new(Convert.FromHexString(sha256).AsSpan(0, 16));

    internal static BackupNote? Read(string? text)
    {
        try
        {
            return text is not null && JsonSerializer.Deserialize<BackupNote>(text, JsonSerializerOptions.Web) is { Version: Format, Bytes: > 0, Capacity: > 0, Sha256.Length: 64 } note
                && note.Image != Guid.Empty ? note : null;
        }
        catch (JsonException) { return null; }
    }
    public string Text() => JsonSerializer.Serialize(this, new JsonSerializerOptions(JsonSerializerOptions.Web) { WriteIndented = true });
}

/// <param name="Code">Empty when the file is there and still the one that was verified. Otherwise why nobody can read it now, such as file-missing, drive-missing or in-use, changed, or unverified when nobody has read it back yet.</param>
/// <param name="Covers">The disk is exactly as it was when this backup was made. Null when the disk cannot be compared, because it is in use or not there.</param>
public sealed record BackupView(BackupRecord Record, string Code, bool? Covers);

public sealed partial class Engine
{
    // Back up

    /// <summary>An exact copy of the disk file, compared with it. A connected disk is disconnected for it and comes back afterwards.</summary>
    /// <param name="isPortable">Disk and description in one ZIP file, for another PC. Otherwise a disk file with the description beside it, which every program can use.</param>
    /// <param name="next">What follows a good backup.</param>
    /// <param name="distribution">The Linux for a repair of a disk that never had one.</param>
    public Task<Result> Backup(string path, string folder, bool isPortable = false, Next next = Next.Return, Guid? distribution = null, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        Backup(path, folder, isPortable, next, distribution, null, false, progress, cancel);

    /// <param name="stem">The beginning of the file name. Null takes the one of the disk file.</param>
    /// <param name="isHeld">The disk only leaves Linux. Its copy waits for Continue, until the other disks of the set have left too.</param>
    private Task<Result> Backup(string path, string folder, bool isPortable, Next next, Guid? distribution, BackupSet? set, bool isHeld, Action<Progress>? progress, CancellationToken cancel, string? stem = null, bool isPlanned = false)
    {
        string name = $"{stem ?? Path.GetFileNameWithoutExtension(Rules.File(path))}-{DateTime.Now:yyyyMMdd-HHmmss}", form = isPortable ? Rules.Zip : ".vhdx";
        // Two backups of a small disk can begin within one second.
        string to = Enumerable.Range(1, 99).Select(number => Rules.Join(folder, number == 1 ? name + form : $"{name}-{number}{form}")).First(file => !data.Backups.Any(row => Rules.Paths.Equals(row.Output, file)));
        return Begin(path, to, () =>
        {
            var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
            var file = Expect(path, saved.Image, saved.FileId);
            Refusal.Unless(!file.IsProtected, Codes.Protected, facts: ("path", path));
            CheckPlace(to, file.Length + Rules.Reserve);
            return new(Guid.NewGuid(), Kind.Backup, "check", DateTimeOffset.UtcNow, saved.Image, path, file.Capacity)
            {
                FileId = saved.FileId, Uuid = saved.Uuid, Distribution = (saved.Connected ? saved.DistributionId : null) ?? distribution ?? saved.DistributionId, Folder = saved.Mount,
                Connect = saved.Connected || file.InUse == true, To = to, Next = next, Set = set, IsHeld = isHeld, IsPlanned = isPlanned
            };
        }, Backup, progress, cancel);
    }

    /// <summary>A free name for a new file, on a drive with enough room.</summary>
    private void CheckPlace(string to, long needed)
    {
        Rules.CheckFile(to, true);
        CheckRoom(to, needed, () => Refusal.Unless(files.Read(to).Fault == Codes.FileMissing, Codes.Exists, facts: ("path", to)));
    }

    private void CheckRoom(string file, long needed, Action? first = null)
    {
        var room = files.Room(Rules.Folder(file));
        if (room.Fault is { } fault) throw new Refusal(fault, facts: ("path", room.Folder));
        first?.Invoke();
        Refusal.Unless(room.Free >= needed, Codes.NoRoom, facts: [("free", room.Free), ("needed", needed)]);
    }

    private async Task<Result> Backup(Run run)
    {
        var work = run.Work;
        // The final name is given only to a compared copy. So if it is there, only the notes about it can be missing.
        if (files.Read(work.To!).Fault == Codes.FileMissing)
        {
            var old = Expect(work.Path, work.Image, work.FileId);
            if (work.Next == Next.Repair) await Target(work.Distribution ?? Guid.Empty, run.Cancel);  // The repair comes after an hour of copying, and it would have no Linux.
            if (old.InUse == true || work.Connect && work.Step is "check" or "disconnect" or "auto" or "detach" or "names")
            {
                await Leave(run);
                old = Expect(work.Path, work.Image, work.FileId);
            }
            Refusal.Unless(old.InUse == false, Codes.InUse, facts: ("path", work.Path));
            run.Cancel.ThrowIfCancellationRequested();
            if (work.IsHeld && run.IsNew)
            {
                Step(run, "held", now => now with { IsHeld = false, Length = old.Length, Modified = old.Modified });
                return new(End.Done) { Disk = data.Disk(work.Path) };
            }
            // Something used the disk after the others of its set had left too. Then this backup is of a later moment and says so.
            if (work.Set is not null && work.Step == "held" && (old.Length != work.Length || old.Modified != work.Modified)) Step(run, "held", now => now with { Began = DateTimeOffset.UtcNow });
            string hash = work.IsPortable ? await Pack(run, old) : await Duplicate(run, old);
            Name(run, Expect(run.Work.Part, work.Image, null), hash, old.Volume?.Uuid);
        }
        var made = Note(run);
        // The backup is good. What follows is the same record, so a stop in between leaves one question and not two.
        if (work.Next == Next.Repair)
        {
            Step(run, "check", now => now with { Kind = Kind.Repair, Backup = made.Id, To = null, NewId = null, Sha256 = null, Copied = 0 });
            return await Check(run) with { Backup = made };
        }
        if (work.Next is Next.Forget or Next.Leave)
        {
            Step(run, "check", now => now with { Kind = Kind.Disconnect, Auto = false, Connect = false, Backup = made.Id, To = null, NewId = null, Sha256 = null, Copied = 0 });
            return await Disconnect(run) with { Backup = made };
        }
        Result result = new(End.Done) { Disk = data.Disk(work.Path), Distribution = work.Distribution };
        if (work.Connect)
        {
            Step(run, "connect");
            run.Tell("linux");
            await using var linux = await wsl.Open(await Target(run.Work.Distribution!.Value, default), run.Tell, default);
            result = await Return(run, linux, Expect(work.Path, work.Image, work.FileId));
        }
        data.Finish(work.Id);
        return result with { Backup = made };
    }

    /// <summary>A complete backup in one file under the working name, read back from its drive. It always starts from the beginning.</summary>
    private async Task<string> Pack(Run run, DiskFile old)
    {
        var part = files.Read(run.Work.Part);
        if (part.Fault != Codes.FileMissing) files.Delete(part);
        var work = Step(run, "copy", now => now with { Length = old.Length, Modified = old.Modified, Copied = 0, Uuid = old.Volume?.Uuid ?? now.Uuid });
        string sum = await files.Pack(old, work.Part, NoteOf(work with { Sha256 = "" }), done => run.Tell("copy", done, old.Length), run.Cancel);
        Step(run, "compare");
        part = files.Read(work.Part);
        bool isSame = part.Fault is null && part.Image == old.Image && await files.Digest(part, done => run.Tell("compare", done, old.Length), run.Cancel) == sum;
        Refusal.Unless(isSame, Codes.Different, facts: ("path", work.Part));
        var after = Expect(old.Path, work.Image, old.FileId);
        Refusal.Unless(after.InUse == false && after.Length == old.Length && after.Modified == old.Modified, Codes.Changed, facts: ("path", old.Path));
        return sum;
    }

    /// <summary>The compared copy gets its final name. What it is, is written down first.</summary>
    private void Name(Run run, DiskFile made, string hash, Guid? uuid = null)
    {
        Step(run, "name", now => now with { NewId = made.FileId, NewModified = made.Modified, Sha256 = hash, Uuid = uuid ?? now.Uuid });
        if (run.Work is { Kind: Kind.Backup, IsPortable: false }) files.Describe(run.Work.To!, NoteOf(run.Work).Text());
        Refusal.Unless(files.Rename(made, run.Work.To!), Codes.Other);
    }

    private BackupNote NoteOf(Work work) =>
        new(BackupNote.Format, work.Id, work.Began, work.Image, work.Uuid, work.Capacity, work.Length, work.Sha256!, data.Disk(work.Path)?.Title, work.Folder, work.Modified) { Set = work.Set };

    /// <summary>The description beside the finished backup and its row in the list.</summary>
    private BackupRecord Note(Run run)
    {
        var made = Usable(run.Work.To!);
        Refusal.Unless(made.FileId == run.Work.NewId, Codes.Changed, facts: ("path", made.Path));
        var work = Step(run, "save");
        if (!work.IsPortable && BackupNote.Read(files.Description(made.Path))?.Id != work.Id) files.Describe(made.Path, NoteOf(work).Text());
        var row = new BackupRecord(work.IsPortable ? BackupNote.Number(work.Sha256!) : work.Id, work.Set?.Id ?? work.Id, work.Began, work.Path, work.Image, work.Uuid ?? Guid.Empty, made.Path, DateTimeOffset.UtcNow, work.Sha256, Title: data.Disk(work.Path)?.Title, Mount: work.Folder,
            Expected: work.Set?.Disks.Length ?? 1, FileId: made.FileId, Bytes: made.Length, Modified: made.Modified, Status: "Verified", SourceModified: work.Modified) { Set = work.Set };
        data.Save(row);
        return row;
    }

    // The list of backups

    /// <summary>Every known backup with what is true about it now. It only looks at the files and does not read them.</summary>
    public BackupView[] Backups(Guid? image = null)
    {
        var disks = data.Disks;
        return [.. data.Backups.Where(row => image is null || row.Image == image).Select(row =>
        {
            var file = files.Read(row.Output);
            bool isSame = file.FileId == row.FileId && (file.Length == row.Bytes || file.Offset > 0) && file.Modified == row.Modified;
            string code = file.IsUnread ? file.Fault! : row.FileId is null || row.Verified is null ? Codes.Unverified : file.Fault is not null || !isSame ? Codes.Changed : "";
            var disk = disks.Where(item => item.Image == row.Image).Select(item => files.Read(item.Path)).FirstOrDefault(item => item.Image == row.Image);
            return new BackupView(row, code, disk is not { Fault: null, InUse: false } ? null : Covers(row, disk));
        })];
    }

    private static bool Covers(BackupRecord row, DiskFile disk) => row.SourceModified == disk.Modified && row.Bytes == disk.Length && row.Image == disk.Image;

    /// <summary>There is a verified backup of the disk exactly as it is now. Then a repair or a change in the file itself needs no other one.</summary>
    public bool IsCovered(string path) => data.Disk(path) is { } saved && Backups(saved.Image).Any(view => view is { Code: "", Covers: true });

    /// <summary>Backups in a folder that are not in the list yet, for example after a reinstall of Windows or from another PC. Each one has to be verified before it counts.</summary>
    public BackupView[] FindBackups(string folder) => AddBackups(files.Backups(folder));

    /// <summary>Puts backups into the list, for example those that Search found. The answer is what was new.</summary>
    public BackupView[] AddBackups(IEnumerable<string> paths)
    {
        var known = data.Backups;
        var found = new List<BackupRecord>();
        foreach (var path in paths)
        {
            if (BackupNote.Read(files.Description(path)) is not { } note || files.Read(path) is not { Fault: null } file || file.Image != note.Image) continue;
            if (known.Any(row => row.Id == note.Id && Rules.Paths.Equals(row.Output, path))) continue;
            var old = known.FirstOrDefault(row => row.Id == note.Id);  // It was moved to another folder.
            found.Add(new(old is null || files.Read(old.Output).Fault == Codes.FileMissing ? note.Id : Guid.NewGuid(), note.Set?.Id ?? note.Id, note.Created, old?.Source ?? "", note.Image, note.Uuid ?? Guid.Empty, path, null, note.Sha256,
                Title: note.Title, Mount: note.Folder, Expected: note.Set?.Disks.Length ?? 1, Bytes: note.Bytes, Status: "Check required", SourceModified: note.SourceModified) { Set = note.Set });
        }
        foreach (var row in found) data.Save(row);
        return [.. Backups().Where(view => found.Any(row => row.Id == view.Record.Id))];
    }

    private BackupRecord Listed(string path) => data.Backups.FirstOrDefault(row => Rules.Paths.Equals(row.Output, path)) ?? throw new Refusal(Codes.NoBackup, facts: ("path", path));

    /// <summary>Reads the whole backup from its drive and compares it with the sum of the day when it was made.</summary>
    public Task<Result> Verify(string backup, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(backup, null, () =>
    {
        var row = Listed(backup);
        return new(row.Id, Kind.Verify, "read", DateTimeOffset.UtcNow, row.Image, backup, 0);
    }, async run =>
    {
        var row = Listed(backup);
        var file = files.Read(backup);
        bool isRight = file.Fault is null && file.Image == row.Image && await files.Digest(file, done => run.Tell("read", done, file.Length), run.Cancel) == row.Hash;
        if (file.IsUnread) throw new Refusal(file.Fault!, facts: ("path", backup));
        row = isRight ? row with { Verified = DateTimeOffset.UtcNow, LastVerified = null, Reason = null, Status = "Verified", FileId = file.FileId, Bytes = file.Length, Modified = file.Modified }
            : row with { Verified = null, LastVerified = row.Verified ?? row.LastVerified, Status = "Verification failed" };
        data.Save(row);
        Refusal.Unless(isRight, Codes.Different, facts: ("path", backup));
        return new(End.Done) { Backup = row };
    }, progress, cancel);

    /// <summary>Deletes a backup with its description and takes it out of the list.</summary>
    public Task<Result> DeleteBackup(string backup) => Begin(backup, null, () => new(Listed(backup).Id, Kind.Verify, "delete", DateTimeOffset.UtcNow, Listed(backup).Image, backup, 0), run =>
    {
        var row = Listed(backup);
        var file = files.Read(backup);
        Refusal.Unless(file.Fault != Codes.DriveMissing, Codes.DriveMissing, facts: ("path", backup));
        if (file.Fault != Codes.FileMissing)
        {
            Refusal.Unless(row.FileId is null || file.FileId == row.FileId, Codes.Changed, facts: ("path", backup));
            files.Delete(file);
        }
        files.Describe(backup, null);
        data.Remove(row);
        return Task.FromResult(new Result(End.Done));
    }, null, default);

    // Put back

    /// <summary>
    /// The disk is again as in the backup, with its own IDs and its place in the list. A missing file is made again and stays disconnected.
    /// One that is still at this place stays beside the new one until the person decides, and the disk is connected again as before.
    /// While the disk still exists at another place this is refused, because Linux could not tell the two apart.
    /// The backup can also be an ordinary disk file without a description. Then nobody knows what it was before, so it is only compared with its copy.
    /// </summary>
    public Task<Result> PutBack(string backup, string to, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        Away(() => data.Disk(to) is not null && files.Read(to).Fault is not (Codes.FileMissing or Codes.DriveMissing) ? Replace(backup, to, progress, cancel) : MakeAgain(backup, to, progress, cancel));

    private (DiskFile File, BackupNote? Note) Kept(string backup)
    {
        var file = Usable(backup);
        var note = BackupNote.Read(files.Description(backup));
        Refusal.Unless(note is null || file.Image == note.Image && file.Length == note.Bytes, Codes.NoBackup, facts: ("path", backup));
        Refusal.Unless(note is not null || data.Disk(backup) is null, Codes.NoBackup, facts: ("path", backup));
        Refusal.Unless(file.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", file.Volume?.Type));
        return (file, note);
    }

    private Task<Result> MakeAgain(string backup, string to, Action<Progress>? progress, CancellationToken cancel) => Begin(backup, to, () =>
    {
        var (file, note) = Kept(backup);
        foreach (var disk in data.Disks.Where(disk => disk.Image == file.Image && files.Read(disk.Path).Image == file.Image)) throw new Refusal(Codes.Twin, facts: ("path", disk.Path));
        Refusal.Unless(data.Disk(to) is not { } other || other.Image == file.Image, Codes.Exists, facts: ("path", to));
        CheckPlace(to, file.Length + Rules.Reserve);
        return new(Guid.NewGuid(), Kind.PutBack, "check", DateTimeOffset.UtcNow, file.Image!.Value, backup, file.Capacity) { FileId = file.FileId, Uuid = note?.Uuid ?? file.Volume?.Uuid, Folder = note?.Folder, Title = note?.Title, Sha256 = note?.Sha256, To = to };
    }, PutBack, progress, cancel);

    private Task<Result> Replace(string backup, string path, Action<Progress>? progress, CancellationToken cancel) => Begin(path, backup, () =>
    {
        var (source, note) = Kept(backup);
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        Refusal.Unless(saved.Image == source.Image, Codes.Exists, facts: ("path", path));
        var work = new Work(Guid.NewGuid(), Kind.Replace, "check", Began(path), saved.Image, path, saved.Capacity)
        {
            FileId = saved.FileId, Uuid = saved.Uuid, Distribution = saved.DistributionId, Folder = saved.Mount, OnCopy = true, Source = backup, SourceId = source.FileId, Sha256 = note?.Sha256
        };
        var today = Today(work) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        Refusal.Unless(!today.IsProtected, Codes.Protected, facts: ("path", path));
        CheckRoom(path, source.Length + Rules.Reserve);
        return work with { Connect = saved.Connected || today.InUse == true };
    }, Replace, progress, cancel);

    /// <summary>What a damaged disk file looks like. Its content says nothing any more, but Windows still knows which file it is.</summary>
    private static bool IsHarmed(DiskFile file) => file.Fault is Codes.Damaged or Codes.NoDisk;

    /// <summary>The file that the backup replaces. Null when it is gone by now, and then there is nothing to put aside.</summary>
    private DiskFile? Today(Work work)
    {
        var file = files.Read(work.Path);
        if (file.Fault == Codes.FileMissing) return null;
        if (file.Fault is { } fault && !IsHarmed(file)) throw new Refusal(fault, facts: ("path", work.Path));
        Refusal.Unless(file.FileId == work.FileId && (IsHarmed(file) || file.Image == work.Image), Codes.Changed, facts: ("path", work.Path));
        return file;
    }

    /// <summary>The disk stays connected until the copy of the backup is compared. Its file of today is never changed, only its name.</summary>
    private async Task<Result> Replace(Run run)
    {
        if (run.Work.Step == "old") return new(End.Done) { Disk = data.Disk(run.Work.Path) };
        // The file of today steps aside only for a compared copy. So if it stands there, or the new one is in its place, everything before that is done.
        if (files.Read(run.Work.Kept).FileId != run.Work.FileId && (run.Work.NewId is null || files.Read(run.Work.Path).FileId != run.Work.NewId))
        {
            if (run.Work.NewId is null || files.Read(run.Work.Part).FileId != run.Work.NewId)
            {
                var source = Expect(run.Work.Source!, run.Work.Image, run.Work.SourceId);
                Refusal.Unless(source.InUse == false, Codes.InUse, facts: ("path", source.Path));
                await Prove(run, source);
                Step(run, "compared", now => now with { NewId = files.Read(now.Part).FileId });
            }
            run.Cancel.ThrowIfCancellationRequested();
            if (Today(run.Work) is { } today)
            {
                if (today.InUse == true || run.Work.Connect && !IsHarmed(today) && run.Work.Step != "switch")
                {
                    run.Work = run.Work with { Connect = true };  // Somebody may have connected it since.
                    await Leave(run);
                    today = Today(run.Work)!;
                }
                Refusal.Unless(today.InUse != true, Codes.InUse, facts: ("path", today.Path));
                run.Cancel.ThrowIfCancellationRequested();
                Step(run, "switch", now => now with { Length = today.Length, Modified = today.Modified });
                Refusal.Unless(files.Rename(today, run.Work.Kept), Codes.Other);
            }
        }
        if (files.Read(run.Work.Path).Fault == Codes.FileMissing) Refusal.Unless(files.Rename(Expect(run.Work.Part, run.Work.Image, run.Work.NewId), run.Work.Path), Codes.Other);
        var file = Expect(run.Work.Path, run.Work.Image, run.Work.NewId);
        var work = Step(run, "save", now => now with { Capacity = file.Capacity, Uuid = file.Volume?.Uuid ?? now.Uuid });
        data.Save(Entry(work, file, work.Uuid, false));
        Result result = new(End.Done) { Disk = data.Disk(work.Path), Distribution = work.Distribution };
        if (work.Connect)
        {
            Step(run, "connect");
            run.Tell("linux");
            await using var linux = await wsl.Open(await Target(run.Work.Distribution ?? Guid.Empty, default), run.Tell, default);
            result = await Return(run, linux, file);
        }
        if (files.Read(run.Work.Kept).FileId == run.Work.FileId) Step(run, "old", now => now with { Moment = Now });  // Both files are complete. The old one waits for a yes.
        else data.Finish(run.Work.Id);
        return result;
    }

    /// <summary>The disk is as it was. Only the copy of the backup goes.</summary>
    private async Task<Result> UndoReplace(Run run)
    {
        var work = run.Work;
        Discard(run);
        // Until the copy was compared nothing happened to the disk. A damaged one was not connected.
        if (work.Connect && work.Step is not ("check" or "copy" or "compare" or "compared") && Today(work) is { Fault: null }) return await Rejoin(run);
        data.Finish(work.Id);
        return new(End.Done) { Disk = data.Disk(work.Path) };
    }

    private async Task<Result> PutBack(Run run)
    {
        var work = run.Work;
        if (files.Read(work.To!).Fault == Codes.FileMissing)
        {
            var source = Expect(work.Path, work.Image, work.FileId);
            Refusal.Unless(source.InUse == false, Codes.InUse, facts: ("path", work.Path));
            string hash = await Prove(run, source);
            Name(run, Expect(run.Work.Part, work.Image, null), hash);
        }
        var made = Expect(work.To!, work.Image, run.Work.NewId);
        Step(run, "save");
        var saved = PutInList(run.Work, made);
        // Its Linux may still look for it at the old place.
        run.Work = run.Work with { Distribution = saved.DistributionId, Folder = saved.Mount };
        if (saved.DistributionId is not null) await TellNewPlace(run, made.Path);
        data.Finish(work.Id);
        return new(End.Done) { Disk = saved, Distribution = saved.DistributionId };
    }

    /// <summary>A compared copy. When its source is a backup, it must also be what it was on the day when the backup was made.</summary>
    private async Task<string> Prove(Run run, DiskFile source)
    {
        string? expected = run.Work.Sha256;
        string hash = await Duplicate(run, source);
        if (expected is null || hash == expected) return hash;
        if (run.Work.Kind == Kind.Replace) await UndoReplace(run); else await Revert(run);
        throw new Refusal(Codes.Damaged, facts: ("path", source.Path));
    }

    // Clone

    /// <summary>
    /// A second disk with the same files and IDs of its own, so both can be connected at the same time. The source is a disk of the list, a backup or any other disk file.
    /// Until the copy has its own IDs, a source that was connected stays disconnected, because Linux could mix them up.
    /// </summary>
    /// <param name="distribution">The Linux that changes the ID of the filesystem. Null takes the one of the disk.</param>
    public Task<Result> Clone(string source, string to, string? title = null, Guid? distribution = null, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(source, to, () =>
    {
        var file = Usable(source);
        var saved = data.Disk(source);
        var note = BackupNote.Read(files.Description(source));
        Refusal.Unless(file.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", file.Volume?.Type));
        Refusal.Unless(file.Image == (saved?.Image ?? note?.Image ?? file.Image) && (saved is null || file.FileId == saved.FileId), Codes.Changed, facts: ("path", source));
        Rules.CheckFileName(Path.GetFileNameWithoutExtension(Rules.File(to)));
        Refusal.Unless(data.Disk(to) is null, Codes.Exists, facts: ("path", to));
        CheckPlace(to, file.Length + Rules.Reserve);
        return new(Guid.NewGuid(), Kind.Clone, "check", DateTimeOffset.UtcNow, file.Image!.Value, source, file.Capacity)
        {
            FileId = file.FileId, Uuid = saved?.Uuid ?? note?.Uuid ?? file.Volume?.Uuid, Distribution = (saved?.Connected == true ? saved.DistributionId : null) ?? distribution ?? saved?.DistributionId, Folder = saved?.Mount,
            Connect = saved is not null && (saved.Connected || file.InUse == true), Sha256 = note?.Sha256, Title = title, To = to, NewImage = Guid.NewGuid(), NewUuid = Guid.NewGuid()
        };
    }, Clone, progress, cancel);

    private async Task<Result> Clone(Run run)
    {
        var work = run.Work;
        if (files.Read(work.To!).Fault == Codes.FileMissing)
        {
            // The copy gets its new ID only after it was compared. So with that ID everything before is done.
            if (files.Read(work.Part).Image != work.Made)
            {
                await Target(work.Distribution ?? Guid.Empty, run.Cancel);  // Without a Linux for the last step nobody waits for the copy.
                var old = Expect(work.Path, work.Image, work.FileId);
                if (old.InUse == true || work.Connect && work.Step is "check" or "disconnect" or "auto" or "detach" or "names")
                {
                    await Leave(run);
                    old = Expect(work.Path, work.Image, work.FileId);
                }
                Refusal.Unless(old.InUse == false, Codes.InUse, facts: ("path", work.Path));
                run.Cancel.ThrowIfCancellationRequested();
                await Prove(run, old);
                Step(run, "identity");
                files.Renumber(Expect(work.Part, work.Image, null), work.Made);
            }
            try { await GiveUuid(run); }
            catch (Refusal refusal) when (!refusal.IsUncertain && refusal.Code is not (Codes.Cancelled or Codes.List or Codes.Start or Codes.NoLinux))
            {
                // Linux refused it, for example because the filesystem has errors. Then everything goes back by itself.
                try { await Revert(run); }
                catch (Exception error) when (error is Refusal or IOException or OperationCanceledException) { }
                throw;
            }
            Name(run, Expect(work.Part, work.Made, null), "");
        }
        var made = Expect(work.To!, work.Made, run.Work.NewId);
        Step(run, "save");
        var saved = PutInList(run.Work, made);
        if (work.Connect)
        {
            Step(run, "connect");
            run.Tell("linux");
            await using var linux = await wsl.Open(await Target(run.Work.Distribution!.Value, default), run.Tell, default);
            await Return(run, linux, Expect(work.Path, work.Image, work.FileId));
        }
        data.Finish(work.Id);
        return new(End.Done) { Disk = saved };
    }

    private async Task GiveUuid(Run run)
    {
        var work = run.Work;
        Refusal.Unless(await IsFree(run, work.Part), Codes.Held, facts: ("path", work.Part));
        var part = Expect(work.Part, work.Made, null);
        if (part.Volume is not { Type: "ext4", Uuid: { } before }) throw new Refusal(Codes.NotExt4, facts: ("type", part.Volume?.Type));
        if (before == work.NewUuid) return;
        run.Tell("linux");
        await using var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
        using (await wsl.Gate(run.Tell, run.Cancel)) await Attach(run, linux, part);
        run.Tell("identity");
        await linux.Renew(work.Made, part.Capacity, before, work.NewUuid!.Value, run.Tell);
        using (await wsl.Gate(run.Tell, default)) await Detach(run, linux, work.Part, work.Made);
        Refusal.Unless(Expect(work.Part, work.Made, null).Volume?.Uuid == work.NewUuid, Codes.Changed, facts: ("path", work.Part));
    }

    /// <summary>The disk keeps its row, its title and its folder. Without a row the description of the backup gives them.</summary>
    private SavedDisk PutInList(Work work, DiskFile made)
    {
        var old = data.Disks.FirstOrDefault(disk => disk.Image == work.Made);
        var saved = (old ?? new SavedDisk(made.Path, made.FileId!, work.Made, made.Capacity, null, null, Mount: work.Kind == Kind.Clone ? null : work.Folder, Title: work.Title)) with
            { Path = made.Path, FileId = made.FileId!, Capacity = made.Capacity, Uuid = work.NewUuid ?? work.Uuid ?? old?.Uuid, Connected = false };
        data.Save(saved, old?.Path);
        return saved;
    }
}
