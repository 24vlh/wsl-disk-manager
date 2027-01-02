namespace WslDisks;

/// <summary>Disk files and drives of Windows. Each change checks the file again on the handle that it changes. Whatever makes a file also makes its folder.</summary>
public interface IDiskFiles
{
    /// <summary>Looks at a file without attaching it. A file that is missing or no disk is an answer with a fault, not an exception.</summary>
    DiskFile Read(string path);
    Room Room(string folder);
    /// <summary>The first folder of every drive of this PC where a disk file can lie, with its room.</summary>
    Room[] Drives();
    /// <summary>Makes a new disk that grows, with this ID. Never replaces a file.</summary>
    void Create(string path, Guid image, long capacity);
    /// <summary>Another name on the same drive. False when it is another drive. Never replaces a file.</summary>
    bool Rename(DiskFile file, string path);
    void Delete(DiskFile file);
    /// <summary>Gives a new copy an ID of its own.</summary>
    void Renumber(DiskFile file, Guid image);
    /// <summary>Copies from a byte position on. Nobody can change the source meanwhile. saved says up to where the copy is safe on the drive.</summary>
    Task Copy(DiskFile file, string copy, long start, Action<long> saved, Action<long> progress, CancellationToken cancel);
    /// <summary>Reads both files from the drive, not from memory, and compares every byte. The answer is the SHA-256 of both, or null when they differ.</summary>
    Task<string?> Same(DiskFile file, string copy, Action<long> progress, CancellationToken cancel);
    /// <summary>The SHA-256 of a file, read from the drive.</summary>
    Task<string> Digest(DiskFile file, Action<long> progress, CancellationToken cancel);
    /// <summary>Writes the description beside a backup, as a whole and flushed. Null deletes it. A file with a description is never connected.</summary>
    void Describe(string path, string? text);
    /// <summary>Null when there is none. A ZIP backup of an earlier version has its description inside.</summary>
    string? Description(string path);
    /// <summary>All files with a description in this folder and the folders below it.</summary>
    string[] Backups(string folder);
    /// <summary>
    /// Walks through these places with all folders inside and names every file that could be a disk or a backup. It follows no link and leaves out the folder of Windows.
    /// After a stop it answers too, and says where it did not get to.
    /// </summary>
    /// <param name="places">Folders and drives. Null means every drive of this PC.</param>
    /// <param name="looking">The folder where it is and the number of folders until then, a few times a second.</param>
    Task<Walk> Find(string[]? places, Action<string> found, Action<string, int> looking, CancellationToken cancel);
    /// <summary>Changes the size of a free disk file itself. It is valid after any stop. Never makes it smaller.</summary>
    Task Enlarge(DiskFile file, long capacity, Action<long, long> progress, CancellationToken cancel);
    /// <summary>Gives the room back that Linux marked as unused.</summary>
    Task Compact(DiskFile file, Action<long, long> progress, CancellationToken cancel);
    /// <summary>Reads the files on a disk that nobody uses, also on a backup and inside a ZIP. Nobody can change it until the reader is closed.</summary>
    IDiskReader Open(DiskFile file);
    /// <summary>
    /// Writes a disk and its description into one new file that needs nothing beside it. The answer is the SHA-256 of the disk, and the description holds it too.
    /// </summary>
    Task<string> Pack(DiskFile file, string zip, BackupNote note, Action<long> progress, CancellationToken cancel);
    /// <summary>A file or a folder has this name.</summary>
    bool Exists(string path);
    /// <summary>Makes a folder that is not there yet.</summary>
    void MakeFolder(string path);
    /// <summary>A new file in a folder of this work. Never replaces one.</summary>
    INewFile NewFile(string path);
    /// <summary>Gives a folder of this work its real name. Never replaces anything.</summary>
    void NameFolder(string from, string to);
    /// <summary>Deletes a folder that still has its working name, with everything inside. It follows no link.</summary>
    void DeleteFolder(string path);
    /// <summary>Writes a small text file as a whole and flushed. An earlier one is replaced.</summary>
    void Write(string path, string text);
    /// <summary>A small text file, or null when it is not there or no text.</summary>
    string? Text(string path);
    /// <summary>Asks Windows for full control of one file for this account, also when it could not even read it until now. Windows shows its own question. False when the person said no.</summary>
    Task<bool> Permit(DiskFile file);
    /// <summary>The place of a small disk that tells an idle WSL from one that really started again.</summary>
    string Marker(Guid distribution);
}

/// <param name="Folders">How many folders it looked into.</param>
/// <param name="Closed">How many folders this account may not open.</param>
/// <param name="Left">What a stop left out. Another search can begin with these places.</param>
public sealed record Walk(int Folders, int Closed, string[] Left);

/// <summary>What the app needs in a Linux and can install there: Python 3, or the programs for disks.</summary>
public enum Kit { Python, Tools }

/// <summary>What WSL may take of this PC, as it stands in its settings. Null where nobody wrote anything, so that WSL decides.</summary>
public sealed partial record Limits(string? Memory = null, string? Processors = null, string? Swap = null, string? Network = null)
{
    /// <summary>A size in whole GB, or null when it is written in another way.</summary>
    public static int? Whole(string? size) =>
        size is not null && Size().Match(size) is { Success: true } read && long.TryParse(read.Groups[1].ValueSpan, out long count) ? read.Groups[2].Value.ToUpperInvariant() switch
        {
            "GB" or "G" when count <= int.MaxValue => (int)count,
            "MB" or "M" when count % 1024 == 0 && count / 1024 <= int.MaxValue => (int)(count / 1024),
            "" when count == 0 => 0,
            _ => null
        } : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"\A\s*([0-9]+)\s*([GgMm][Bb]?)?\s*\z")] private static partial System.Text.RegularExpressions.Regex Size();
}

/// <summary>WSL as a program of Windows.</summary>
public interface IWsl
{
    Task<Distribution[]> Distributions(CancellationToken cancel);
    /// <summary>Whether this PC has a WSL that can connect disks. It asks Windows only.</summary>
    WslState State { get; }
    /// <summary>Installs what this PC lacks: WSL with a first Linux, a newer WSL or only the Linux. WSL does it in a window of its own, where the person follows it and answers. Returns when that window is closed.</summary>
    /// <returns>Whether WSL says that it worked.</returns>
    Task<bool> Get();
    /// <summary>Whether WSL keeps running while nothing uses it. It is one setting for the whole PC, and every program that changes it changes the same one. Null when nobody can say it.</summary>
    bool? KeepsRunning { get; }
    /// <summary>It counts from the next start of WSL.</summary>
    void SetKeepsRunning(bool on);
    /// <summary>What WSL may take of this PC, in the same file. Null when it cannot be read.</summary>
    Limits? Limits { get; }
    string SettingsFile { get; }
    /// <summary>Writes only what differs between the two. It counts from the next start of WSL.</summary>
    void SetLimits(Limits seen, Limits wanted);
    /// <summary>Starts the distribution when it is stopped.</summary>
    Task<ILinux> Open(Distribution target, Action<Progress> progress, CancellationToken cancel);
    /// <summary>Gives the file to WSL. A refusal with the code access means that this account needs a right.</summary>
    Task Attach(string path);
    Task Detach(string path);
    /// <summary>Ends WSL with everything that runs in it. Only after a second yes of the person.</summary>
    Task Stop();
    /// <summary>How this Linux installs programs: apt, dnf, or nothing when nobody knows it. It changes nothing there.</summary>
    Task<string> Manager(Distribution target, CancellationToken cancel);
    /// <summary>Downloads what the app lacks in this Linux, from the package source that this Linux has. Nothing has changed after a stop.</summary>
    Task Fetch(Distribution target, Kit kit, CancellationToken cancel);
    /// <summary>Installs what was downloaded, and finishes an installation that was cut off before. It always goes to its end.</summary>
    Task Install(Distribution target, Kit kit);
    /// <summary>One change of connections at a time, together with the disk scripts.</summary>
    Task<IDisposable> Gate(Action<Progress> progress, CancellationToken cancel);
}

/// <param name="Began">When WSL started, in seconds since 1970.</param>
public sealed record LinuxState(LinuxDisk[] Disks, string Boot = "", string Login = "", long? Began = null)
{
    public DateTimeOffset? Started => Began is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
}

/// <summary>What a change in Linux answers.</summary>
/// <param name="Lines">Numbers of lines in /etc/fstab that somebody else wrote for this disk.</param>
/// <param name="Notes">Sentences of Linux that the person should read.</param>
public sealed record Answer(string? State = null, string? Folder = null, Guid? Uuid = null, bool Auto = false, string[]? Notes = null, string[]? Kept = null, int[]? Lines = null,
    FolderName[]? Names = null);

/// <param name="Outcome">checked, clean, repaired, expanded, trimmed or unsupported. A check that only looks says healthy or damaged.</param>
public sealed record Health(string Outcome, long Total, long Free, long Available)
{
    /// <summary>How many things a repair would correct.</summary>
    public int Faults { get; init; }
    /// <summary>How many errors Linux wrote down while the disk was used.</summary>
    public long Noted { get; init; }
    /// <summary>The files that the report speaks of, as far as their names can still be read.</summary>
    public string[] Files { get; init; } = [];
    /// <summary>The words of the check, for a person who knows them.</summary>
    public string Report { get; init; } = "";
    public bool IsDamaged => Outcome == "damaged";
}

/// <summary>What the default account could do on a connected disk. Both are empty when it worked, otherwise rights, readonly, full or disk.</summary>
/// <param name="Account">The name of that account, and Owner the one that the first folder belongs to.</param>
public sealed record Trial(string Read, string Write, string Account, string Owner, string Folder);

/// <summary>What was written on a disk after a moment. Names holds the first ones.</summary>
public sealed record Changes(long Files, long Folders, string[] Names);

/// <summary>A name that a disk has already, as an answer to the question which of these it has.</summary>
/// <param name="Sha256">The sum of a file that could be the same, because it has the same size.</param>
/// <param name="Target">Where a link leads.</param>
public sealed record Met(string Path, EntryFacts Old, string? Sha256 = null, string? Target = null);

/// <summary>What happens with names that the disk has already. The helper writes it down before anything gets its place.</summary>
public sealed record NamePlan(string Stamp, IReadOnlyDictionary<string, string> Decided, long Same, long Skipped);

/// <summary>A file on Windows that is being written. Without its seal it does not stay.</summary>
public interface INewFile : IDisposable
{
    void Write(long at, ReadOnlyMemory<byte> part);
    /// <summary>Everything is written. The file gets its length and the time of its original, and the answer is the SHA-256 of what the drive has.</summary>
    string Seal(long length, DateTimeOffset time);
}

/// <summary>Takes the files of a disk one after the other: a name, its content in parts, and its end.</summary>
public interface ITaker
{
    void Folder(string path);
    void File(string path, long size, DateTimeOffset time);
    /// <summary>The next part of the file. What lies before it and was not given holds only zeros.</summary>
    void Data(long at, ReadOnlyMemory<byte> part);
    /// <summary>The file is complete. A program may have written to it meanwhile, so only now its length is certain.</summary>
    void End(string sha256, long length);
    /// <summary>This one does not come. Why is link, other, unread or gone. A file that was begun ends here too.</summary>
    void Left(string path, string why);
}

/// <summary>Sends files that Windows read from a disk file to the helper, which puts them on a disk.</summary>
public interface IGiver
{
    /// <param name="same">The path of a file that was sent already and is the same one under another name.</param>
    void Entry(string path, DiskEntry entry, string? same = null);
    void Data(long at, ReadOnlyMemory<byte> part);
    void End(string sha256);
    void Unread(string path);
}

/// <summary>The helper inside one distribution. It ends with Dispose and never keeps Linux awake after that.</summary>
/// <param name="Changed">Files and folders whose rights changed.</param>
/// <param name="Left">Those that Linux protects from every change.</param>
public sealed record Shared(long Changed, long Left);

public interface ILinux : IAsyncDisposable
{
    Distribution Target { get; }
    /// <param name="all">Also those that only some operations need.</param>
    Task<string[]> MissingTools(bool all = false);
    Task<LinuxState> Look(IReadOnlyCollection<Guid> images);
    /// <summary>
    /// Whether anything is behind a disk that Linux shows. It reads from the disk itself and not from memory. The answer is a state: attached when something can be read, cut-off when nothing can be read any more
    /// because the drive of its file went away, detached when Linux does not show it now, and unclear when Linux cannot tell. It changes nothing.
    /// </summary>
    Task<string> Reach(Guid image);
    /// <summary>Takes a disk away of which <see cref="Reach"/> says that nothing is behind it. Otherwise it refuses.</summary>
    Task LetGo(Guid image);
    /// <summary>Waits until Linux shows the disk that WSL attached.</summary>
    Task Wait(Guid image);
    /// <summary>Refuses with busy while a program or a mount uses the disk.</summary>
    Task Ready(Guid image);
    /// <summary>Every program that has something open on the disk. Looking changes nothing.</summary>
    Task<Holder[]> Holders(Guid image);
    /// <summary>Asks programs to end, waits up to ten seconds and answers with those that still run.</summary>
    /// <param name="byForce">Ends them without asking.</param>
    Task<Holder[]> End(Guid image, IReadOnlyCollection<Holder> programs, bool byForce);
    /// <summary>Lets Podman end its containers and its helper. Nothing happens when it is not the one that the person saw, or when other containers run by now.</summary>
    /// <returns>The helper as it is afterwards, or null when it has ended, and what Podman said.</returns>
    Task<(Holder? Left, string Said)> EndPodman(Guid image, Holder podman);
    /// <summary>Writes out what is still in memory. After a large copy this takes minutes.</summary>
    Task<Answer> Flush(Guid image, Action<Progress> progress, CancellationToken cancel);
    /// <param name="label">The name on the disk itself. Null takes the last part of the folder.</param>
    Task Format(Guid image, long capacity, string folder, Guid uuid, string? label);
    /// <summary>From now on the disk becomes read-only as soon as Linux finds an error on it. Otherwise Linux goes on writing to a damaged disk.</summary>
    Task Guard(DiskPart disk);
    Task<Answer> Connect(Guid image, long capacity, string folder, Guid? uuid, bool? auto, string path);
    Task<Answer> Disconnect(Guid image, long capacity);
    Task<Answer> Auto(Guid image, bool on, string path);
    Task Witness(Guid image);
    /// <summary>Lets the default account read and change every file that is on the disk now, or takes that back. The owner and the rights of others stay. A stop leaves a part, and the same call goes on.</summary>
    Task<Shared> Share(DiskPart disk, bool on, Action<Progress> progress, CancellationToken cancel);
    Task<Health> Maintain(Guid image, long capacity, Guid? uuid, string action, Action<Progress> progress, CancellationToken cancel);
    /// <summary>Gives the filesystem of a new copy an ID of its own.</summary>
    Task Renew(Guid image, long capacity, Guid uuid, Guid fresh, Action<Progress> progress);
    /// <summary>
    /// Copies every file and compares it. An interrupted copy goes on where it was. The same work gets the same answer again until CloseCopy, also when nobody heard of the end.
    /// </summary>
    /// <param name="room">What the file of the destination may still grow on its Windows drive. 0 when it does not grow.</param>
    Task<CopiedFiles> Transfer(DiskPart source, DiskPart dest, CopyChoice choice, long room, Guid work, Action<Progress> progress, CancellationToken cancel);
    /// <summary>The same for files that no Linux can see, because they lie in a backup. give sends them.</summary>
    /// <param name="bytes">How much will come, for the progress and for the room on the disk.</param>
    Task<CopiedFiles> Receive(Guid source, DiskPart dest, CopyChoice choice, NamePlan? plan, long bytes, long room, Guid work, Action<IGiver> give, Action<Progress> progress, CancellationToken cancel);
    /// <summary>The names that need a decision before a copy.</summary>
    Task<Clashes> Clashes(DiskPart source, DiskPart dest, CopyChoice choice, Action<Progress> progress, CancellationToken cancel);
    /// <summary>Which of these names the disk has already.</summary>
    Task<Met[]> Meets(DiskPart dest, string folder, IReadOnlyList<DiskEntry> entries, Action<Progress> progress, CancellationToken cancel);
    /// <summary>Forgets the note about a finished copy. The answer is the time in Linux. What is written later counts as a change.</summary>
    Task<long> CloseCopy(Guid source, DiskPart dest, string folder);
    /// <summary>Brings a finished copy of a whole disk up to date. The original is not used any more by now.</summary>
    /// <param name="moment">Refuses with used when somebody wrote to the copy since then. 0 does not look.</param>
    Task<CopiedFiles> Refresh(DiskPart source, DiskPart dest, long moment, Action<Progress> progress, CancellationToken cancel);
    Task<Changes> Since(DiskPart disk, long moment, CancellationToken cancel);
    /// <summary>Removes the hidden part of an interrupted copy.</summary>
    /// <returns>True when the copy had finished. Its files have their place then and stay.</returns>
    Task<bool> DropCopy(Guid source, DiskPart dest, string folder, Action<Progress> progress);
    Task<OpenCopy[]> OpenCopies(DiskPart disk);
    /// <summary>Nothing at all is on the disk, also nothing that the default account may not see.</summary>
    Task<bool> IsEmpty(DiskPart disk);
    Task<Listing> List(DiskPart disk, string folder, CancellationToken cancel);
    Task<Amount> Count(DiskPart disk, string[]? picks, CancellationToken cancel);
    /// <summary>Sends files to Windows. No link is followed.</summary>
    Task Take(DiskPart disk, string[]? picks, ITaker taker, Action<Progress> progress, CancellationToken cancel);
    /// <summary>Reads and writes on a connected disk as the default account. Nothing of it stays.</summary>
    Task<Trial> Try(Guid image);
    Task<FolderName[]> Names(IReadOnlyCollection<string> folders);
    Task<FolderName[]> FinishNames(IReadOnlyCollection<string> folders);
    Task<FolderName> FreeName(string folder);
}
