using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using WslDisks;

// Runs one operation of the engine on real disks, for tests in a virtual machine. It prints one line of JSON.
//   Lab [--data FOLDER] [--cut N] [--log] ACTION ...
//   Lab [--data FOLDER] case NAME DISTRIBUTION FOLDER SECOND   a whole situation with its expected outcome, see Cases.cs
// --cut N ends this program at once before the Nth action, as a crash would. --hold TEXT waits for ever at the first action that begins so.
var rest = args.ToList();
string? Take(string name)
{
    int at = rest.IndexOf(name);
    if (at < 0) return null;
    string value = rest[at + 1];
    rest.RemoveRange(at, 2);
    return value;
}
string data = Take("--data") ?? Path.Combine(AppContext.BaseDirectory, "Data");
int cut = int.Parse(Take("--cut") ?? "-1"), seconds = int.Parse(Take("--seconds") ?? "86400");
string? hold = Take("--hold");
bool log = rest.Remove("--log");
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };
var clock = Stopwatch.StartNew();
int actions = 0;
void Act(string what)
{
    if (log) Console.Error.WriteLine($"{clock.Elapsed.TotalSeconds,7:0.00}  {actions,3}  {what}");
    if (actions++ == cut) Process.GetCurrentProcess().Kill();
    if (hold is null || !what.StartsWith(hold)) return;
    Console.Error.WriteLine("holds here");
    Thread.Sleep(Timeout.Infinite);
}
var wsl = new CutWsl(new Wsl(), Act);
var engine = new Engine(new CutFiles(new DiskFiles(), Act), wsl, data);
string last = "";
void Tell(Progress step)
{
    if (log && step.Step != last) Console.Error.WriteLine($"{clock.Elapsed.TotalSeconds,7:0.00}       {last = step.Step}");
}
var systems = await wsl.Distributions(default);
Guid System(string name) => systems.FirstOrDefault(item => item.Name == name)?.Id ?? Guid.Empty;
bool Has(string word) => rest.Contains(word);
void Far(long done, long total) { if (log) Console.Error.WriteLine($"{clock.Elapsed.TotalSeconds,7:0.00}       {done} of {total}"); }
async Task<object> Raw(Func<DiskFile, Task> change)
{
    await change(new DiskFiles().Read(rest[1]));
    return new DiskFiles().Read(rest[1]);
}
async Task<object> Linux(string path, Guid system, string action, long? capacity)
{
    var file = new DiskFiles().Read(path);
    await using var linux = await wsl.Open(systems.First(item => item.Id == system), Tell, default);
    await wsl.Attach(path);
    await linux.Wait(file.Image!.Value);
    try { return await linux.Maintain(file.Image.Value, capacity ?? file.Capacity, file.Volume?.Uuid, action, Tell, default); }
    finally { await linux.Ready(file.Image.Value); await wsl.Detach(path); }
}
if (rest[0] == "hold-lock")
{
    // Only for the case "locks": this program is ended from outside while it holds the file.
    using var held = new FileStream(rest[1], FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1);
    Console.WriteLine("held");
    Thread.Sleep(Timeout.Infinite);
}
if (rest[0] == "case") return await new Cases(data, rest[3], rest[4], systems.First(item => item.Name == rest[2]), seconds).Run(rest[1]);
object answer;
try
{
answer = rest[0] switch
{
    "look" => await engine.Look(),
    "create" => await engine.Create(new(rest[1], long.Parse(rest[2]) << 30, System(rest[3]), rest[4], Has("auto"), !Has("off")), Tell),
    "connect" => await engine.Connect(rest[1], System(rest[2]), rest[3], Has("auto") ? true : null, Tell),
    "add" => engine.Add(rest[1]),
    "disconnect" => await engine.Disconnect(rest[1], Has("stay"), Tell),
    "share" => await engine.Share(rest[1], Has("on"), Tell),
    "auto" => await engine.SetAuto(rest[1], Has("on"), Tell),
    "move" => await engine.Move(rest[1], rest[2], Tell),
    "old" => await engine.Old(engine.Unfinished.First(work => work.Step == "old").Id, Has("delete")),
    "check" => await engine.Check(rest[1], rest.Count > 2 ? System(rest[2]) : null, Tell),
    // With a folder a compared copy comes first. Without one it is the repair that a person has to accept.
    "repair" => await engine.Repair(rest[1], rest.Count > 2 ? rest[2] : null, accepted: rest.Count == 2, progress: Tell),
    "enlarge" => await engine.Enlarge(rest[1], long.Parse(rest[2]) << 20, Has("in-place") ? false : null, Has("in-place"), progress: Tell),
    "compact" => await engine.Compact(rest[1], Has("in-place") ? false : null, Has("in-place"), progress: Tell),
    "backup" => await engine.Backup(rest[1], rest[2], Has("portable"), Has("forget") ? Next.Forget : Next.Return, progress: Tell),
    "set" => await engine.BackUpSet([.. rest[2..]], rest[1], "Set", progress: (_, step) => Tell(step)),
    "covered" => engine.IsCovered(rest[1]),
    "backups" => engine.Backups(),
    "find" => engine.FindBackups(rest[1]),
    "verify" => await engine.Verify(rest[1], Tell),
    "put-back" => await engine.PutBack(rest[1], rest[2], Tell),
    "move-all" => await engine.MoveAll(rest[1], rest[2], rest.Count > 3 ? rest[3] : "", "old", progress: Tell),
    // Makes the copy and waits for an answer. The disk in use stays where it is until then.
    "move-look" => await engine.MoveAll(rest[1], rest[2], "", "old", look: true, progress: Tell),
    "switch" => await engine.Switch(engine.Unfinished.First(work => work.Step == "look").Id, Tell),
    "go-back" => await engine.GoBack(engine.Unfinished.First(work => work.Step == "old").Id, Tell),
    "copy-files" => await engine.CopyFiles(rest[1], rest[2], new(rest[3], Names: Has("both") ? Clash.Both : Has("replace") ? Clash.Replace : Clash.Refuse), progress: Tell),
    "take-out" => await engine.TakeOut(rest[1], null, rest[2], Tell),
    "compare" => await engine.Compare(rest[1], rest[2], Tell),
    "inside" => await engine.LookInside(rest[1], rest.Count > 2 ? rest[2] : ""),
    "allow" => await engine.Allow(rest[1], Tell),
    "clone" => await engine.Clone(rest[1], rest[2], progress: Tell),
    "restart" => (await engine.Restart(Tell)).Result,
    "wsl" => wsl.State.ToString(),
    "places" => await engine.Places(rest[1]),
    "names" => await engine.Names(System(rest[1]), rest[2..]),
    "free" => await engine.FreeNames(System(rest[1]), rest[2..]),
    "unfinished" => engine.Unfinished,
    "continue" => await engine.Continue(engine.Unfinished.First().Id, Tell),
    "undo" => await engine.Undo(engine.Unfinished.First().Id, Tell),
    "settle" => await engine.Settle(engine.Unfinished.First().Id),
    // One step alone, to learn what Windows allows this account.
    "file" => new DiskFiles().Read(rest[1]),
    "raw-enlarge" => await Raw(file => new DiskFiles().Enlarge(file, long.Parse(rest[2]) << 30, Far, default)),
    "raw-compact" => await Raw(file => new DiskFiles().Compact(file, Far, default)),
    "raw-linux" => await Linux(rest[1], System(rest[2]), rest[3], rest.Count > 4 ? long.Parse(rest[4]) << 30 : null),
    _ => throw new ArgumentException(rest[0])
};
}
catch (Refusal refusal) { answer = Result.Of(refusal, false); }
Console.WriteLine(JsonSerializer.Serialize(answer, answer.GetType(), options));
if (log) Console.Error.WriteLine($"{clock.Elapsed.TotalSeconds,7:0.00}       {actions} actions");
return answer is Result { Ok: false } or SetResult { Ok: false } ? 1 : 0;

/// <summary>The real files, with a place to stop before each change.</summary>
internal sealed class CutFiles(IDiskFiles real, Action<string> act) : IDiskFiles
{
    public DiskFile Read(string path) => real.Read(path);
    public Room Room(string folder) => real.Room(folder);
    public Room[] Drives() => real.Drives();
    public string Marker(Guid distribution) => real.Marker(distribution);
    public void Create(string path, Guid image, long capacity) { act("create " + path); real.Create(path, image, capacity); act("created"); }
    public bool Rename(DiskFile file, string path) { act($"rename {file.Path} to {path}"); bool done = real.Rename(file, path); act("renamed"); return done; }
    public Task<Walk> Find(string[]? places, Action<string> found, Action<string, int> looking, CancellationToken cancel) => real.Find(places, found, looking, cancel);
    public void Renumber(DiskFile file, Guid image) { act("renumber " + file.Path); real.Renumber(file, image); act("renumbered"); }
    public void Delete(DiskFile file) { act("delete " + file.Path); real.Delete(file); act("deleted"); }
    public Task Copy(DiskFile file, string copy, long start, Action<long> saved, Action<long> progress, CancellationToken cancel)
    {
        act($"copy from {start}");
        return real.Copy(file, copy, start, done => { act($"copied {done}"); saved(done); act($"saved {done}"); }, progress, cancel);
    }
    public Task<string?> Same(DiskFile file, string copy, Action<long> progress, CancellationToken cancel) { act("compare"); return real.Same(file, copy, progress, cancel); }
    public async Task Enlarge(DiskFile file, long capacity, Action<long, long> progress, CancellationToken cancel)
    { act("enlarge " + file.Path); await real.Enlarge(file, capacity, progress, cancel); act("enlarged"); }
    public async Task Compact(DiskFile file, Action<long, long> progress, CancellationToken cancel) { act("compact " + file.Path); await real.Compact(file, progress, cancel); act("compacted"); }
    public Task<bool> Permit(DiskFile file) { act("permit"); return real.Permit(file); }
    public IDiskReader Open(DiskFile file) => real.Open(file);
    public async Task<string> Pack(DiskFile file, string zip, BackupNote note, Action<long> progress, CancellationToken cancel)
    { act("pack " + zip); string sum = await real.Pack(file, zip, note, progress, cancel); act("packed"); return sum; }
    public bool Exists(string path) => real.Exists(path);
    public void MakeFolder(string path) { act("make folder " + path); real.MakeFolder(path); act("made folder"); }
    public INewFile NewFile(string path) { act("new file"); return real.NewFile(path); }
    public void NameFolder(string from, string to) { act("name folder " + to); real.NameFolder(from, to); act("named folder"); }
    public void DeleteFolder(string path) { act("delete folder " + path); real.DeleteFolder(path); act("deleted folder"); }
    public void Write(string path, string text) { act("write " + path); real.Write(path, text); act("written"); }
    public string? Text(string path) => real.Text(path);
    public Task<string> Digest(DiskFile file, Action<long> progress, CancellationToken cancel) => real.Digest(file, progress, cancel);
    public void Describe(string path, string? text) { act("describe " + path); real.Describe(path, text); act("described"); }
    public string? Description(string path) => real.Description(path);
    public string[] Backups(string folder) => real.Backups(folder);
}

internal sealed class CutWsl(IWsl real, Action<string> act) : IWsl
{
    public Task<Distribution[]> Distributions(CancellationToken cancel) => real.Distributions(cancel);
    public WslState State => real.State;
    public Task<bool> Get() => real.Get();
    public bool? KeepsRunning => real.KeepsRunning;
    public Limits? Limits => real.Limits;
    public string SettingsFile => real.SettingsFile;
    public void SetLimits(Limits seen, Limits wanted) { act("limit WSL"); real.SetLimits(seen, wanted); act("limited WSL"); }
    public void SetKeepsRunning(bool on) { act("keep WSL running " + on); real.SetKeepsRunning(on); act("kept WSL running"); }
    public Task<IDisposable> Gate(Action<Progress> progress, CancellationToken cancel) => real.Gate(progress, cancel);
    public async Task<ILinux> Open(Distribution target, Action<Progress> progress, CancellationToken cancel) { act("open " + target.Name); return new CutLinux(await real.Open(target, progress, cancel), act); }
    public async Task Attach(string path) { act("attach " + path); await real.Attach(path); act("attached"); }
    public async Task Detach(string path) { act("detach " + path); await real.Detach(path); act("detached"); }
    public async Task Stop() { act("stop WSL"); await real.Stop(); act("WSL stopped"); }
    public Task<string> Manager(Distribution target, CancellationToken cancel) => real.Manager(target, cancel);
    public async Task Fetch(Distribution target, Kit kit, CancellationToken cancel) { act("fetch " + kit); await real.Fetch(target, kit, cancel); act("fetched"); }
    public async Task Install(Distribution target, Kit kit) { act("install " + kit); await real.Install(target, kit); act("installed"); }
}

internal sealed class CutLinux(ILinux real, Action<string> act) : ILinux
{
    public Distribution Target => real.Target;
    public ValueTask DisposeAsync() => real.DisposeAsync();
    public Task<string[]> MissingTools(bool again) => real.MissingTools(again);
    public Task<LinuxState> Look(IReadOnlyCollection<Guid> images) => real.Look(images);
    public Task<string> Reach(Guid image) => real.Reach(image);
    public async Task LetGo(Guid image) { await real.LetGo(image); act("let-go"); }
    public Task Wait(Guid image) => real.Wait(image);
    public Task Ready(Guid image) => real.Ready(image);
    public Task<FolderName[]> Names(IReadOnlyCollection<string> folders) => real.Names(folders);
    public Task<FolderName[]> FinishNames(IReadOnlyCollection<string> folders) => real.FinishNames(folders);
    public Task<Answer> Flush(Guid image, Action<Progress> progress, CancellationToken cancel) { act("flush"); return real.Flush(image, progress, cancel); }
    public async Task Format(Guid image, long capacity, string folder, Guid uuid, string? label) { act("format"); await real.Format(image, capacity, folder, uuid, label); act("formatted"); }
    public Task<Holder[]> Holders(Guid image) => real.Holders(image);
    public Task<Holder[]> End(Guid image, IReadOnlyCollection<Holder> programs, bool byForce) => real.End(image, programs, byForce);
    public Task<(Holder? Left, string Said)> EndPodman(Guid image, Holder podman) { act("end Podman"); return real.EndPodman(image, podman); }
    public async Task Guard(DiskPart disk) { act("guard"); await real.Guard(disk); act("guarded"); }
    public async Task<Answer> Connect(Guid image, long capacity, string folder, Guid? uuid, bool? auto, string path)
    { act("mount " + folder); var answer = await real.Connect(image, capacity, folder, uuid, auto, path); act("mounted"); return answer; }
    public async Task<Answer> Disconnect(Guid image, long capacity) { act("unmount"); var answer = await real.Disconnect(image, capacity); act("unmounted"); return answer; }
    public async Task<Answer> Auto(Guid image, bool on, string path) { act("auto " + on); var answer = await real.Auto(image, on, path); act("auto set"); return answer; }
    public Task<Shared> Share(DiskPart disk, bool on, Action<Progress> progress, CancellationToken cancel) { act("share"); return real.Share(disk, on, progress, cancel); }
    public Task Witness(Guid image) { act("witness"); return real.Witness(image); }
    public async Task<Health> Maintain(Guid image, long capacity, Guid? uuid, string action, Action<Progress> progress, CancellationToken cancel)
    { act(action); var health = await real.Maintain(image, capacity, uuid, action, progress, cancel); act("maintained"); return health; }
    public async Task Renew(Guid image, long capacity, Guid uuid, Guid fresh, Action<Progress> progress) { act("renew"); await real.Renew(image, capacity, uuid, fresh, progress); act("renewed"); }
    public Task<CopiedFiles> Transfer(DiskPart source, DiskPart dest, CopyChoice choice, long room, Guid work, Action<Progress> progress, CancellationToken cancel) =>
        Copies(told => real.Transfer(source, dest, choice, room, work, told, cancel), progress);
    public Task<CopiedFiles> Receive(Guid source, DiskPart dest, CopyChoice choice, NamePlan? plan, long bytes, long room, Guid work, Action<IGiver> give, Action<Progress> progress, CancellationToken cancel) =>
        Copies(told => real.Receive(source, dest, choice, plan, bytes, room, work, give, told, cancel), progress);
    private async Task<CopiedFiles> Copies(Func<Action<Progress>, Task<CopiedFiles>> copy, Action<Progress> progress)
    {
        act("copy files");
        bool began = false;
        var copied = await copy(step => { progress(step); if (began || step.Done == 0) return; began = true; act("copying files"); });
        act("copied files");
        return copied;
    }
    public Task<Clashes> Clashes(DiskPart source, DiskPart dest, CopyChoice choice, Action<Progress> progress, CancellationToken cancel) => real.Clashes(source, dest, choice, progress, cancel);
    public Task<Met[]> Meets(DiskPart dest, string folder, IReadOnlyList<DiskEntry> entries, Action<Progress> progress, CancellationToken cancel) => real.Meets(dest, folder, entries, progress, cancel);
    public async Task<long> CloseCopy(Guid source, DiskPart dest, string folder) { act("close copy"); long moment = await real.CloseCopy(source, dest, folder); act("closed copy"); return moment; }
    public async Task<CopiedFiles> Refresh(DiskPart source, DiskPart dest, long moment, Action<Progress> progress, CancellationToken cancel)
    { act("refresh"); var copied = await real.Refresh(source, dest, moment, progress, cancel); act("refreshed"); return copied; }
    public Task<Changes> Since(DiskPart disk, long moment, CancellationToken cancel) => real.Since(disk, moment, cancel);
    public async Task<bool> DropCopy(Guid source, DiskPart dest, string folder, Action<Progress> progress) { act("drop copy"); bool stays = await real.DropCopy(source, dest, folder, progress); act("dropped copy"); return stays; }
    public Task<OpenCopy[]> OpenCopies(DiskPart disk) => real.OpenCopies(disk);
    public Task<bool> IsEmpty(DiskPart disk) => real.IsEmpty(disk);
    public Task<Listing> List(DiskPart disk, string folder, CancellationToken cancel) => real.List(disk, folder, cancel);
    public Task<Amount> Count(DiskPart disk, string[]? picks, CancellationToken cancel) => real.Count(disk, picks, cancel);
    public Task Take(DiskPart disk, string[]? picks, ITaker taker, Action<Progress> progress, CancellationToken cancel) { act("take files"); return real.Take(disk, picks, taker, progress, cancel); }
    public Task<Trial> Try(Guid image) => real.Try(image);
    public Task<FolderName> FreeName(string folder) { act("free " + folder); return real.FreeName(folder); }
}
