namespace WslDisks.App;

/// <summary>
/// Everything that the window asks for. The engine answers it, and in the tests invented disks do. The window knows no other way to a disk.
/// Every call works beside the window and reports its progress from other threads.
/// </summary>
public interface IDiskWork
{
    /// <summary>Reads only and starts no Linux.</summary>
    Task<Seen> Look(CancellationToken cancel = default);

    /// <summary>The programs that have something open on a disk now.</summary>
    Task<Holder[]> Holders(string path, CancellationToken cancel = default);

    /// <summary>Asks programs to end and waits a few seconds. Gives back those that still run.</summary>
    /// <param name="byForce">Ends them without asking. Only after a second yes of the person.</param>
    Task<Holder[]> EndHolders(string path, IReadOnlyCollection<Holder> programs, bool byForce, CancellationToken cancel = default);

    /// <summary>Lets Podman stop its containers and then its helper, which keeps the disk. Only after a yes of the person.</summary>
    /// <param name="podman">As the person saw it. If other containers run by now, nothing is stopped.</param>
    /// <returns>Podman as it is now, or null when it has ended.</returns>
    Task<Holder?> EndPodman(string path, Holder podman, CancellationToken cancel = default);

    /// <param name="place">
    /// Where to, and whether it is only for once. Null takes what was saved for this disk. When nothing was saved the code is <see cref="Codes.NoChoice"/>, and <see cref="Codes.NoLinux"/>
    /// when the saved Linux is gone. No other one is taken then.
    /// </param>
    Task<Result> Connect(string path, LinuxPlace? place = null, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Saves where Connect puts the disk from now on. Nothing is connected or disconnected.</summary>
    Task<Result> Choose(string path, LinuxPlace place);

    /// <summary>Whether a folder can be used. It starts no Linux and changes nothing.</summary>
    /// <param name="path">The disk that it is for. Null for one that does not exist yet.</param>
    Task<FolderAnswer> CheckFolder(string? path, Guid linux, string folder, CancellationToken cancel = default);

    /// <summary>Who still has a disk that cannot be given back to Windows. It only looks.</summary>
    Task<Held> Why(string path, CancellationToken cancel = default);

    /// <summary>Starts one Linux, and with it the disks that come back there.</summary>
    Task<Result> Start(Guid linux, CancellationToken cancel = default);

    /// <summary>Installs what the app needs in one Linux, from the internet. Only after a press that says so. It is done when it really works there, and until the packages are changed it can be stopped.</summary>
    Task<Result> Install(Guid linux, Kit kit, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>While paused nothing comes back after a restart. What is connected stays, and the switches of the disks too.</summary>
    Task<Result> Pause(bool on, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Connects every disk now that comes back after a restart. Each one gets an answer of its own.</summary>
    Task<Returned> BringBack(Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Installs what this PC lacks for its first disk, in a window of WSL itself. It ends when that window is closed.</summary>
    Task<Result> GetWsl();

    /// <summary>Whether WSL keeps running while nobody uses it. This PC has one such setting for every Linux, and other programs change it too. Null when it cannot be read.</summary>
    bool? KeepsRunning { get; }
    /// <summary>It counts from the next start of WSL.</summary>
    Task<Result> SetKeepsRunning(bool on);
    /// <summary>What WSL may take of this PC. Null when its settings cannot be read.</summary>
    Limits? Limits { get; }
    string SettingsFile { get; }
    Task<Result> SetLimits(Limits seen, Limits wanted);
    /// <summary>What this PC has: memory in whole GB, and processors.</summary>
    (int Memory, int Processors) Pc { get; }
    /// <summary>Opens the settings of WSL in the editor of Windows, which offers to make the file when there is none.</summary>
    void OpenSettings();
    /// <summary>A newer version than this one, or null. It asks GitHub.</summary>
    Task<string?> NewerVersion(string mine, CancellationToken cancel);

    /// <summary>The file of a disk that something else connected, when it lies in a folder that the list knows already. Null when the person has to choose it.</summary>
    Task<string?> FileOf(LinuxDisk disk, CancellationToken cancel = default);

    /// <summary>Takes a disk into the list that something else connected. It stays connected.</summary>
    Task<Result> Keep(string path, LinuxDisk disk, LinuxPlace place, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Windows asks once for the right to use this file. The code is <see cref="Codes.Refused"/> when the person says no.</summary>
    Task<Result> Allow(string path);

    /// <summary>Ends everything that runs in Linux and connects every disk again that was connected.</summary>
    Task<Restarted> RestartWsl(Action<Progress>? progress = null);

    /// <summary>What a new disk gets when the person says nothing else. Without a name it gets a free one. Changes nothing.</summary>
    Task<Plan> Plan(string? name = null);
    Task<Result> Create(Plan plan, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>The drives of this PC where a disk file can lie, with their free room.</summary>
    Task<Room[]> Drives();

    /// <summary>Looks where the person said, and only when they said it. It only reads. After a stop it answers with everything that it found until then.</summary>
    /// <param name="goesOn">With the places that the last search did not get to. What it found stays.</param>
    /// <exception cref="Refusal">Nothing could be looked at.</exception>
    Task<Finds> Find(Scope scope, bool goesOn = false, Action<Looking>? looking = null, CancellationToken cancel = default);
    /// <summary>Adds as many as possible. The answer is the first refusal, if there was one.</summary>
    Task<Result> Add(IReadOnlyCollection<Found> disks, IReadOnlyCollection<FoundBackup>? backups = null);

    /// <summary>What these files are. Nothing is changed or added.</summary>
    Task<FileFacts[]> Inspect(IReadOnlyCollection<string> paths);

    /// <summary>Files that the person chose. Every one gets an answer, and it says why it cannot be a disk here.</summary>
    Task<(string Path, Result Result)[]> AddFiles(IReadOnlyCollection<string> paths);

    /// <summary>Shows a file or a folder of Linux in the Explorer of Windows.</summary>
    void ShowFile(string path);
    void ShowFolder(string linux, string folder);
    /// <summary>Opens a terminal of this Linux in a folder.</summary>
    void ShowTerminal(string linux, string folder);

    /// <summary>Afterwards nothing of the disk is left in Linux: no folder, no line and no rule that brings it back.</summary>
    Task<Result> Disconnect(string path, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Where everything of a disk can go. Places without enough room are named with the reason.</summary>
    Task<Places> Places(string path, CancellationToken cancel = default);

    /// <summary>
    /// Disconnects the disk, copies and compares everything, and gives the new place the folder in Linux. The old disk stays complete.
    /// The answer keeps the work open until <see cref="Old"/> says what happens to the old disk.
    /// </summary>
    /// <param name="look">The old disk stays in use after the copy, and the work waits until <see cref="Switch"/> or <see cref="EndLook"/>. Only for a disk that takes over the whole place.</param>
    Task<Result> MoveAll(string path, Destination to, bool look = false, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>The copy that was looked at takes over now, with everything that was written to the old disk since.</summary>
    Task<Result> Switch(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default);
    /// <summary>The copy does not take over. The old disk stays where it is.</summary>
    /// <param name="delete">Only for a disk that was made for this move.</param>
    Task<Result> EndLook(Guid work, bool delete, Action<Progress>? progress = null);
    /// <summary>What was written on a disk since its copy was made, or since the new disk took over.</summary>
    Task<Result> Since(Guid work, CancellationToken cancel = default);
    /// <summary>The old disk or its old file gets its place back. The newer one stays complete, and the question is then about that one.</summary>
    Task<Result> GoBack(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default);

    // What is on a disk

    /// <summary>The names in one folder of a disk, a backup or any other disk file. It only reads and leaves nothing open.</summary>
    /// <param name="folder">From the top of the disk. Empty is the top itself.</param>
    Task<Result> LookInside(string path, string folder, CancellationToken cancel = default);
    /// <param name="picks">Files and folders as <see cref="LookInside"/> names them. Null means everything.</param>
    Task<Result> CountInside(string path, string[]? picks, CancellationToken cancel = default);
    /// <summary>Whether the account of the person can read and write on a connected disk.</summary>
    Task<Result> Try(string path, CancellationToken cancel = default);

    /// <summary>Copies files of a disk or a backup into a new folder on Windows. Nothing there is ever replaced.</summary>
    Task<Result> TakeOut(string path, string[]? picks, string folder, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>
    /// Copies files of a disk or a backup to a disk of the list and compares them. The source stays as it is.
    /// When names are there already and <see cref="CopyChoice.Names"/> asks, the code is <see cref="Codes.Names"/>, the names are in the answer, and nothing was copied.
    /// </summary>
    /// <param name="linux">Only for disks that never had a Linux.</param>
    Task<Result> CopyFiles(string from, string to, CopyChoice choice, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default);
    /// <summary>Removes what a copy that stopped has left on a disk.</summary>
    Task<Result> DropRest(string path, OpenCopy rest, Action<Progress>? progress = null);

    /// <summary>
    /// Makes a disk from another one, from a backup or from any disk file, and compares it. The source stays as it is. While the first disk is in the list, the new one gets identifiers of its own, so both can be connected.
    /// It only comes into the list. Connect puts it into Linux.
    /// </summary>
    Task<Result> MakeDisk(string from, string place, string name, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>The name in the list. The file and the folder keep theirs.</summary>
    Task<Result> Rename(string path, string name);

    /// <summary>Keeps or deletes the old file that a finished move, a new size or a backup in its place left behind.</summary>
    Task<Result> Old(Guid work, bool delete);

    Task<Result> Continue(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default);
    Task<Result> Undo(Guid work, Action<Progress>? progress = null);

    /// <summary>Only when <see cref="Continue"/> cannot do it, because the file, its drive or its Linux is gone. It takes everything as it is now, and the last file with the data stays.</summary>
    Task<Result> Settle(Guid work);

    /// <summary>The backups of this disk, the newest first.</summary>
    Task<Backup[]> Backups(string path, CancellationToken cancel = default);
    /// <summary>Reads the whole backup from its drive. The code is <see cref="Codes.Different"/> when it is not what it was on the day it was made.</summary>
    Task<Result> CheckBackup(Backup backup, Action<Progress>? progress = null, CancellationToken cancel = default);
    /// <summary>Only after a yes of the person.</summary>
    Task<Result> DeleteBackup(Backup backup);
    /// <summary>Only after the person saw what it is and said yes.</summary>
    Task<Result> DeleteRest(Rest rest);
    /// <param name="to">Only for this one backup. Null takes <see cref="BackupsOf"/> and an ordinary disk file.</param>
    /// <param name="leaves">After a good backup the disk goes out of Linux and out of the list. Its file stays. Without a good backup nothing changes.</param>
    Task<Result> BackUp(string path, BackupTo? to = null, bool leaves = false, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>A checked backup of the disk exactly as it is now. Then a repair needs no other one.</summary>
    Task<bool> IsCovered(string path);

    /// <summary>Compares the disk with a backup, byte by byte. When they differ, the answer names the files.</summary>
    Task<Result> Compare(string path, string backup, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Every backup of every disk, also of disks that are not in the list any more. A disk of the list without a backup is there too.</summary>
    Task<BackedUp[]> AllBackups(CancellationToken cancel = default);
    /// <summary>Takes the backups of a folder into the list. The answer is how many were new.</summary>
    Task<int> FindBackups(string folder);

    /// <summary>Backs up several disks as they are at one moment, one after the other. When one of them cannot leave Linux, none is backed up.</summary>
    /// <param name="isLeft">Asked before each copy. A disk that the person leaves out goes back at once.</param>
    Task<SetResult> BackUpSet(string[] paths, string name, BackupTo to, Action<string, Progress>? progress = null, Func<string, bool>? isLeft = null, CancellationToken cancel = default);
    /// <summary>One more try for a disk that is missing in a set.</summary>
    Task<Result> BackUpMissing(Guid set, string path, Action<Progress>? progress = null, CancellationToken cancel = default);
    /// <summary>The sets that were backed up together, the newest first.</summary>
    Task<SetView[]> Sets();

    // Before and after a new WSL

    /// <summary>These disks leave Linux and wait. A list on Windows says where each one belongs.</summary>
    /// <param name="list">The file for that list.</param>
    /// <param name="to">Every disk is backed up before. Null makes no backup.</param>
    Task<SetResult> Prepare(string[] paths, string list, string name, BackupTo? to = null, Action<string, Progress>? progress = null, CancellationToken cancel = default);
    /// <summary>The disks that wait since then. Null when there are none.</summary>
    DiskList? Waiting { get; }
    /// <summary>They stay in the list, and nobody asks about them any more.</summary>
    void EndWaiting();
    /// <summary>Reads such a list, also on another Windows. Its disks come into the list of this app and wait.</summary>
    /// <exception cref="Refusal">It is no such list.</exception>
    Task<DiskList> OpenList(string file);

    /// <summary>Whether the disk is connected when somebody opens the app.</summary>
    Task<Result> SetOpens(string path, bool on);
    /// <summary>The program with this behind it, as somebody types it in a script.</summary>
    string CommandLine(string words);
    /// <summary>Puts a shortcut on the desktop. False when something with this name is there, and then nothing is written.</summary>
    Task<bool> MakeShortcut(string name, string words);
    /// <summary>The app is open and has done what it does then. A window in another language is not a new start.</summary>
    bool HasBegun { get; set; }
    /// <summary>What a shortcut asked for just now. It is given away once. Null when the app was opened as always.</summary>
    StartOrder? Asked();

    /// <summary>Gives a disk the name that it shares with others, so they are connected and disconnected together. Null takes it out.</summary>
    Task<Result> SetGroup(string path, string? name);

    /// <summary>Where the backups of this disk go: to its own folder, or to the one for all disks.</summary>
    string BackupsOf(string path);
    /// <param name="folder">Null gives up its own folder.</param>
    Task<Result> SetBackupsOf(string path, string? folder);
    /// <summary>Backups that are made by themselves, also while the app is closed.</summary>
    /// <param name="folder">Null turns them off. The backups stay.</param>
    Task<Result> SetPlan(string path, string? folder, int days, int keep);

    /// <summary>The disk is again as in the backup. A file that is there stays beside it until <see cref="Old"/> says what happens to it.</summary>
    /// <param name="place">Another folder on Windows, when the drive of the disk is gone.</param>
    Task<Result> PutBack(string path, Backup backup, string? place = null, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <param name="capacity">The new size, larger than now.</param>
    Task<Result> Enlarge(string path, long capacity, Manner? how = null, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>The file becomes as small as its content allows.</summary>
    Task<Result> GiveBack(string path, Manner? how = null, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Reads the whole filesystem and changes nothing. What it found is an answer and no refusal.</summary>
    /// <param name="linux">Only for a disk that never had a Linux.</param>
    Task<Result> Check(string path, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Gives the own account in that Linux the right to use every file on a connected disk, or takes it back.</summary>
    Task<Result> Share(string path, bool on, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Makes and compares a backup first, and then Linux repairs the disk. Until the repair begins it can be stopped.</summary>
    /// <param name="to">Where the backup goes. Null when <see cref="IsCovered"/> says that there is one, or when the person goes on without.</param>
    /// <param name="isAccepted">The person has read what can be lost and wants the repair without a backup.</param>
    Task<Result> Repair(string path, BackupTo? to, bool isAccepted = false, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default);

    /// <summary>Whether the disk is connected again after WSL has restarted. It counts also while the disk is not connected.</summary>
    Task<Result> SetReturns(string path, bool on);

    /// <summary>Takes the disk out of the list. Its file stays.</summary>
    Task<Result> Forget(string path);

    Preferences Preferences { get; set; }

    /// <summary>What counts on this PC until the person chooses something else.</summary>
    Preferences First { get; }

    /// <summary>Folders in Linux that were made for a disk and are left without one. Asking changes nothing.</summary>
    Task<Leftovers> OldNames(CancellationToken cancel = default);

    /// <summary>Any other folder in Linux that the person names, for example one from a script. It can go only when it is empty and no disk uses it.</summary>
    Task<OldName> OldName(Distribution linux, string folder, CancellationToken cancel = default);

    /// <summary>These folders stay on purpose. The first page is quiet about them from now on.</summary>
    Task LeaveNames(IReadOnlyCollection<OldName> names);

    /// <summary>One answer for each folder.</summary>
    Task<OldName[]> FreeNames(IReadOnlyCollection<OldName> names, CancellationToken cancel = default);
}

/// <param name="OldNames">How many old folder names can go. Folders with files and those that the person leaves on purpose do not count.</param>
public sealed record Seen(Overview Overview, int OldNames = 0, Wsl Wsl = Wsl.Ready)
{
    /// <summary>When each disk was backed up last, by the path of its file.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> Backed { get; init; } = new Dictionary<string, DateTimeOffset>();
    /// <summary>Lists of the app that could not be read since it started. Each one has a new name and lies where it was.</summary>
    public string[] PutAside { get; init; } = [];
}

/// <summary>Where a disk belongs in Linux.</summary>
/// <param name="Returns">It is connected again after a restart. Null leaves what was said before.</param>
/// <param name="IsOnce">Only until it is disconnected or WSL restarts. What is saved for the disk stays.</param>
public sealed record LinuxPlace(Guid Linux, string Folder, bool? Returns = null, bool IsOnce = false);

public enum FolderState
{
    Free,
    /// <summary>This disk is connected there.</summary>
    Own,
    /// <summary>Another disk is connected there.</summary>
    Disk,
    /// <summary>It is free now, but another disk of the list has it as its folder too.</summary>
    Saved,
    /// <summary>There are files in it, and a disk would hide them.</summary>
    Files,
    /// <summary>A line in /etc/fstab uses it, or it belongs to Linux itself.</summary>
    Refused,
    /// <summary>Linux takes no such folder for a disk.</summary>
    Wrong,
    /// <summary>This Linux is off. It is asked when the disk is connected.</summary>
    Sleeping,
    Unknown
}

/// <param name="By">The other disk, when it has a name.</param>
/// <param name="Files">How many files there are.</param>
/// <param name="Why">Why this Linux could not say it.</param>
public sealed record FolderAnswer(FolderState State, string? By = null, long Files = 0, Result? Why = null);

public enum Wsl
{
    Ready, Missing, TooOld,
    /// <summary>It was installed, and Windows has to restart once.</summary>
    NeedsRestart,
    /// <summary>WSL is there, but no Linux that could use a disk.</summary>
    NoLinux
}

/// <param name="IsApart">On another drive than the disk, so it survives when that one breaks.</param>
/// <param name="Code">Why it cannot be used now, for example because its drive is not plugged in. Empty when it can.</param>
public sealed record Backup(string Path, DateTimeOffset When, long Bytes, bool IsChecked, bool IsApart, string Code = "")
{
    /// <summary>When the whole backup was read last.</summary>
    public DateTimeOffset? Checked { get; init; }
    /// <summary>The disk is exactly as in this backup. Null when nobody can say it now.</summary>
    public bool? IsToday { get; init; }
    /// <summary>The disks that were backed up at the same moment.</summary>
    public BackupSet? Set { get; init; }
    /// <summary>Everything about the disk is in this one file.</summary>
    public bool IsPortable => Rules.IsZip(Path);
}

/// <summary>One disk with all its backups, the newest first.</summary>
/// <param name="Path">Its row in the list. Null when the disk is not in the list any more.</param>
public sealed record BackedUp(string Name, string? Path, Backup[] Backups);

/// <summary>Where a backup goes, and in which form.</summary>
/// <param name="Folder">Null takes the folder of the disk.</param>
/// <param name="IsPortable">One file that holds the disk and everything about it, for another PC. Otherwise a disk file with its description beside it.</param>
public sealed record BackupTo(string? Folder = null, bool IsPortable = false);

/// <summary>How a disk file gets another size.</summary>
/// <param name="OnCopy">True changes a copy, and the file of today stays until the person decides. False changes the file itself. Null takes a copy when there is room for it.</param>
/// <param name="IsAccepted">The person goes on without a backup. It counts only for a change of the file itself.</param>
/// <param name="Linux">Only for a disk that never had a Linux.</param>
public sealed record Manner(bool? OnCopy = null, bool IsAccepted = false, Guid? Linux = null);

/// <param name="Disks">The folder on Windows for new disks.</param>
/// <param name="Backups">The folder for backups.</param>
/// <param name="Returns">New disks are connected again after a restart. Off until the person says so.</param>
/// <param name="Connects">The last new disk was connected at once, so the next one is proposed like that.</param>
/// <param name="IsCompact">Every disk takes one line in the list.</param>
/// <param name="HasSearch">The list has its search also when it is short.</param>
/// <param name="LooksForVersions">GitHub is asked for a newer version whenever the app opens.</param>
public sealed record Preferences(string Disks, string Backups, bool Returns = false, bool Connects = true, bool IsCompact = false, bool HasSearch = false, bool LooksForVersions = false);

/// <summary>Where and for what a search looks.</summary>
/// <param name="Places">Folders with everything inside, or drives. Null is every drive of this PC.</param>
public sealed record Scope(string[]? Places, bool Disks = true, bool Backups = true);

public enum Way
{
    /// <summary>The same disk on another drive of Windows.</summary>
    Drive,
    /// <summary>A disk without files. It takes the folder in Linux over.</summary>
    EmptyDisk,
    /// <summary>A disk with files. A new folder on it takes everything.</summary>
    UsedDisk,
    NewDisk
}

/// <param name="Path">The drive or the disk file. Empty for a new disk, which has <see cref="Place"/> instead.</param>
/// <param name="Folder">Where the files are in Linux afterwards.</param>
/// <param name="Missing">How many bytes are too few, or 0.</param>
public sealed record Destination(Way Way, string Path, string Name, long Free, string Folder, long Missing = 0, long Capacity = 0)
{
    /// <summary>What the old disk is called afterwards, when its files are on another disk. Two disks with one name could be mixed up.</summary>
    public string? OldName { get; init; }
    /// <summary>A disk that is not connected. Linux knows its room and its files only after that.</summary>
    public bool IsOff { get; init; }
    /// <summary>The folder on Windows for a new disk.</summary>
    public string? Place { get; init; }
}

/// <param name="Place">The folder on Windows for the file.</param>
/// <param name="Folder">Where it is in Linux.</param>
/// <param name="Linux">The one that prepares it, and that has it when it is connected.</param>
/// <param name="Returns">It is connected again after a restart.</param>
/// <param name="Connects">Otherwise it only comes into the list, and the first Connect asks where to.</param>
public sealed record Plan(string Name, string Place, long Capacity, Distribution Linux, string Folder, bool Returns = false, bool Connects = true);

/// <param name="Folder">Where Linux had it the last time, when the file or Linux still knows.</param>
/// <param name="Was">Where the list still has this disk, when somebody moved its file by hand. Adding it corrects the place.</param>
/// <param name="Copies">How many other files are a copy of the same disk. The newest one is offered.</param>
/// <param name="Linux">The Linux of that folder, when it is known.</param>
public sealed record Found(string Path, string Name, long FileBytes, string? Folder = null, bool IsConnected = false, int Copies = 0, string? Was = null, string? Linux = null);

/// <param name="Name">The disk that it was made of.</param>
/// <param name="IsListed">That disk is in the list.</param>
public sealed record FoundBackup(string Path, string Name, DateTimeOffset When, long Bytes, bool IsListed);

/// <param name="Disks">What can come into the list.</param>
/// <param name="Lost">Disks of which only backups are left, for example after Windows was installed anew.</param>
/// <param name="Unclear">Files that may be disks. Nobody could look into them.</param>
/// <param name="Closed">Folders that this account may not open.</param>
/// <param name="Rests">Files of a copy that stopped halfway, which nothing goes on with any more.</param>
public sealed record Finds(Found[] Disks, Lost[] Lost, Unclear[] Unclear, int Closed = 0, Rest[]? Rests = null)
{
    /// <summary>Backups that the app does not know yet, of disks that are in the list or were found too.</summary>
    public FoundBackup[] Backups { get; init; } = [];
    /// <summary>How many folders were looked at.</summary>
    public int Folders { get; init; }
    /// <summary>The person stopped it. These places were not looked at.</summary>
    public string[] Left { get; init; } = [];
    public bool IsStopped { get; init; }
}

/// <param name="Path">Where the disk would be made again. No file has this name yet, unless the disk is in the list.</param>
/// <param name="IsListed">The disk is in the list, so its present file stays beside the new one.</param>
public sealed record Lost(string Name, string Path, Backup Newest, bool IsListed = false);

/// <param name="FileId">The file that the person sees. Another one with this name stays.</param>
/// <param name="Whole">Where the whole disk is.</param>
/// <param name="IsDisk">It has so much of the disk already that Linux could know it. Then the person hears it when no whole file of this disk was found.</param>
public sealed record Rest(string Path, long Bytes, string FileId, string? Whole = null, bool IsDisk = false);

/// <param name="Code">Why nobody could look into it.</param>
public sealed record Unclear(string Path, string Code);

/// <param name="Files">How many files and folders there are. Only a connected disk says it, and also what they take.</param>
/// <param name="Bytes">What the files take.</param>
/// <param name="FileBytes">What the disk file takes on Windows.</param>
public sealed record Places(long? Files, long? Bytes, long FileBytes, Destination[] All);

/// <param name="Disk">The name of the disk that the folder was made for, when it is known.</param>
/// <param name="IsLeft">The person looked at it and leaves it.</param>
public sealed record OldName(Distribution Linux, FolderName Name, string? Disk = null, bool IsLeft = false);

/// <param name="Silent">A Linux of this PC that did not answer. Its folders are not among the names.</param>
public sealed record Leftovers(OldName[] Names, string[] Silent);
