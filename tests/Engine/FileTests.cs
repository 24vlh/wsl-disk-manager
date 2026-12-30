using static WslDisks.Tests.Places;
using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>Files inside disks and backups: looking, taking out, copying with an answer for every name, and comparing.</summary>
internal sealed class FileTests
{
    private static readonly string Out = On('D', @"Mine\out"), Backups = On('D', @"Backups"), Plain = On('D', @"Old\old.vhdx");

    private static string Names(Listing listing) => string.Join(' ', listing.Entries.Select(entry => entry.Name + (entry.Kind == EntryKind.Folder ? "/" : "")).Order(StringComparer.Ordinal));
    private static string Files(World world, string path) => string.Join(' ', world.Pc.Files[path].Entries.Order(StringComparer.Ordinal));
    private static World Filled(bool auto = false)
    {
        var world = new World(auto);
        world.Pc.Files[Main].Entries = ["one", "docs/two", "docs/old/three"];
        return world;
    }

    public async Task A_look_inside_a_disk_or_a_backup_changes_nothing()
    {
        using var world = Filled(true);
        world.Add(Plain, [5]).Entries = ["old/a", "older"];
        string backup = (await world.Engine.Backup(Main, Backups)).Backup!.Output, zip = (await world.Engine.Backup(Main, Backups, isPortable: true)).Backup!.Output;
        world.Pc.Did.Clear();
        string attached = string.Join(' ', world.Pc.Attached.Order());
        var before = world.Pc.Files.ToDictionary(file => file.Key, file => file.Value.Modified);
        int disks = world.Engine.Disks.Length;
        foreach (var (path, top) in new[] { (Main, "docs/ one"), (Other, "mine"), (Plain, "old/ older"), (backup, "docs/ one"), (zip, "docs/ one") })
        {
            var result = await world.Engine.LookInside(path);
            Ok(result);
            Same(top, Names(result.Listing!));
        }
        Same("old/ two", Names((await world.Engine.LookInside(backup, "docs")).Listing!));
        Refused(Codes.Gone, await world.Engine.LookInside(backup, "none"));
        Same("3 49", (await world.Engine.CountInside(Main)).Amount is { } all ? $"{all.Files} {all.Bytes}" : "");
        Same(2L, (await world.Engine.CountInside(zip, ["docs"])).Amount!.Files);
        // One file with two names takes its room once.
        world.Pc.Files[Plain].Twins["older"] = "old/a";
        Same((2L, 13L), (await world.Engine.CountInside(Plain)).Amount is { } twins ? (twins.Files, twins.Bytes) : default);
        Same(("", attached, disks), (string.Join(", ", world.Pc.Did), string.Join(' ', world.Pc.Attached.Order()), world.Engine.Disks.Length));
        True(before.All(file => world.Pc.Files[file.Key].Modified == file.Value), "A file was changed by a look.");
        world.Clean();
    }

    public async Task A_disk_that_Windows_uses_is_not_opened()
    {
        using var world = Filled();
        world.Pc.OpenInWindows.Add(Other);
        Refused(Codes.OpenInWindows, await world.Engine.LookInside(Other));
        world.Pc.Files[Plain] = new() { Id = "x", Image = Guid.NewGuid(), Capacity = 1L << 30, Blocks = [1], Blank = false, Type = "ntfs" };
        Refused(Codes.NotExt4, await world.Engine.LookInside(Plain));
        Refused(Codes.NotExt4, await world.Engine.TakeOut(Plain, null, Out));
    }

    public async Task Files_are_taken_out_into_a_new_folder_whole_or_not_at_all()
    {
        foreach (string kind in new[] { "connected", "free", "backup", "zip" })
        {
            using var world = Filled();
            string path = Main;
            if (kind == "free") Ok(await world.Engine.Disconnect(Main));
            if (kind is "backup" or "zip") path = (await world.Engine.Backup(Main, Backups, kind == "zip")).Backup!.Output;
            var result = await world.Engine.TakeOut(path, ["docs"], Out);
            Ok(result);
            Same((2L, 38L), (result.Copied!.Files, result.Copied.Bytes));
            Same((Out + @"\docs\old\three", "text of docs/two"), (world.Pc.Plain.Keys.Order(StringComparer.Ordinal).First(), world.Pc.Plain[Out + @"\docs\two"]));
            Refused(Codes.Exists, await world.Engine.TakeOut(path, null, Out));  // It never writes into a folder of the person.
            string next = On('D', @"Mine\next");
            var direct = On('D', "Straight on the drive");  // The drive itself has no name of its own, and still it is a place.
            Ok(await world.Engine.TakeOut(path, ["docs"], direct));
            Same(true, world.Pc.Plain.ContainsKey(direct + @"\docs\two"));
            foreach (string file in world.Pc.Plain.Keys.Where(file => file.StartsWith(direct)).ToArray()) world.Pc.Plain.Remove(file);
            world.Pc.Folders.RemoveWhere(folder => folder.StartsWith(direct));
            Refused(Codes.Gone, await world.Engine.TakeOut(path, ["none"], next));
            Refused(Codes.DriveMissing, await world.Engine.TakeOut(path, null, On('X', @"Mine\out")));
            Refused(Codes.NotLocal, await world.Engine.TakeOut(path, null, Shared("server", @"Mine\out")));
            world.Pc.WrongSum = true;
            Refused(Codes.Different, await world.Engine.TakeOut(path, null, next));
            world.Pc.WrongSum = false;
            world.Pc.Free['D'] = 10;
            Refused(Codes.NoRoom, await world.Engine.TakeOut(path, null, next));
            world.Pc.Free['D'] = 900L << 30;
            using var stop = new CancellationTokenSource();
            Same(End.Stopped, (await world.Engine.TakeOut(path, null, next, step => { if (step is { Step: "files", Done: > 0 }) stop.Cancel(); }, stop.Token)).End);
            Same((2, true), (world.Pc.Plain.Count, world.Pc.Folders.All(folder => folder.StartsWith(Out))));
            world.Clean();
            world.Healthy();
        }
    }

    public async Task What_cannot_be_taken_out_is_named()
    {
        foreach (bool isFree in new[] { true, false })
        {
            using var world = Filled();
            var disk = world.Pc.Files[Main];
            disk.Entries = ["a:b", "Same", "same", "bad", "link", "good", "con"];
            disk.Links["link"] = "/good";
            disk.Bad.Add("bad");
            if (isFree) Ok(await world.Engine.Disconnect(Main));
            var copied = (await world.Engine.TakeOut(Main, null, Out)).Copied!;
            Same((5L, 2L, "bad unread, link link"), (copied.Files, copied.LeftCount, string.Join(", ", copied.Left.Select(item => $"{item.Path} {item.Why}").Order())));
            Same(3L, copied.RenamedCount);
            True(copied.Renamed.All(item => world.Pc.Plain.ContainsKey(Out + @"\" + item.Name)), "The new names are not the ones on Windows.");
            Same(5, world.Pc.Plain.Count);
            world.Clean();
        }
    }

    // Names that are there already

    private static World Clashing(bool isBackup, out string source)
    {
        var world = Filled();
        source = Main;
        if (isBackup) source = world.Engine.Backup(Main, Backups).GetAwaiter().GetResult().Backup!.Output;
        world.Pc.Files[Other].Entries = ["one", "docs/two", "mine"];
        world.Pc.Files[Other].Texts["one"] = "newer";  // docs/two is the same in both.
        return world;
    }

    public async Task Every_name_that_exists_needs_an_answer()
    {
        foreach (bool isBackup in new[] { false, true })
        {
            using var world = Clashing(isBackup, out string source);
            Refused(Codes.Conflict, await world.Engine.CopyFiles(source, Other));
            var asked = await world.Engine.CopyFiles(source, Other, new(Names: Clash.Ask));
            Refused(Codes.Names, asked);
            Same(("one", 1L, 5L), (asked.Clashes!.Names.Single().Path, asked.Clashes.Same, asked.Clashes.Names[0].Old.Size));
            Same("docs/two mine one", Files(world, Other));
            world.Clean();

            var both = await world.Engine.CopyFiles(source, Other, new(Names: Clash.Both));
            Ok(both);
            Same((2L, 1L, 1L), (both.Copied!.Files, both.Copied.BothCount, both.Copied.Same));
            Same(("newer", "text of one"), (world.Pc.Files[Other].Text("one"), world.Pc.Files[Other].Text(both.Copied.Both[0])));

            // The answers for single names go before the one for all.
            var replaced = await world.Engine.CopyFiles(source, Other, new(Names: Clash.Skip, Answers: new Dictionary<string, Clash> { ["one"] = Clash.Replace }));
            Ok(replaced);
            Same(("text of one", 1L), (world.Pc.Files[Other].Text("one"), replaced.Copied!.ReplacedCount));
            True(world.Pc.Files[Other].Entries.Any(name => name.StartsWith(".replaced/") && world.Pc.Files[Other].Text(name) == "newer"), "The file of today is gone.");
            Same("docs/old/three docs/two one", Files(world, Main));
            world.Clean();
            world.Healthy();
        }
    }

    public async Task Chosen_files_go_into_a_folder_of_their_own()
    {
        foreach (string kind in new[] { "disk", "backup", "zip", "plain" })
        {
            using var world = Filled();
            string source = Main;
            if (kind is "backup" or "zip") source = (await world.Engine.Backup(Main, Backups, kind == "zip")).Backup!.Output;
            if (kind == "plain") world.Pc.Files[source = Plain] = world.Pc.Files[Main].Copy("plain");
            var modified = world.Pc.Files[source].Modified;
            Ok(await world.Engine.CopyFiles(source, Other, new("back", ["docs/two", "docs/old"])));
            Same("back/old/three back/two mine", Files(world, Other));
            Ok(await world.Engine.CopyFiles(source, Other, new(Picks: ["docs/two"])));  // Without a folder it keeps its whole way.
            Same("back/old/three back/two docs/two mine", Files(world, Other));
            Refused(Codes.Gone, await world.Engine.CopyFiles(source, Other, new("again", ["none"])));
            if (source != Main) Same(modified, world.Pc.Files[source].Modified);
            Same((0, 0), (world.Pc.Files[Other].Open.Count, world.Pc.Files[Other].Noted.Count));
            world.Clean();
            world.Healthy();
        }
    }

    public async Task What_a_backup_does_not_give_back_is_named_and_the_rest_arrives()
    {
        using var world = Filled();
        string source = (await world.Engine.Backup(Main, Backups)).Backup!.Output;
        world.Pc.Files[source].Bad.Add("docs/two");
        var result = await world.Engine.CopyFiles(source, Other, new("back"));
        Ok(result);
        Same(("docs/two", 1L), (string.Join(' ', result.Copied!.Unread), result.Copied.UnreadCount));
        Same("back/docs/old/three back/one mine", Files(world, Other));
    }

    public async Task The_rest_of_a_copy_that_nobody_knows_can_be_removed()
    {
        using var world = Filled();
        var rest = new OpenCopy(Guid.NewGuid(), "work");
        world.Pc.Files[Other].Open[(rest.Source, rest.Folder)] = 1;
        Ok(await world.Engine.DropRest(Other, rest));
        Same((0, "mine", Main), (world.Pc.Files[Other].Open.Count, Files(world, Other), string.Join(' ', world.Pc.Attached)));
        world.Clean();
    }

    public async Task A_disk_is_compared_with_a_backup_at_any_time()
    {
        foreach (bool isPortable in new[] { false, true })
        {
            using var world = Filled(true);
            string backup = (await world.Engine.Backup(Main, Backups, isPortable)).Backup!.Output;
            var disk = world.Pc.Files[Main];
            Same(true, (await world.Engine.Compare(Main, backup)).Compared!.IsSame);
            disk.Use("one", "text of one");  // Only Linux wrote something for itself.
            Same((false, true), ((await world.Engine.Compare(Main, backup)).Compared is { } notes ? (notes.IsSame, notes.IsOnlyNotes) : default));
            disk.Use("docs/two", "TEXT of docs/two");
            disk.Use("docs/old/three", null);
            disk.Use("new", "new");
            disk.Use("box/a", "a");
            disk.Use("box/in/b", "b");
            disk.Bad.Add("one");
            var result = await world.Engine.Compare(Main, backup);
            Ok(result);
            var found = result.Compared!;
            // A folder that only one of them has counts with every file inside.
            Same("+box/a box/in/b new -docs/old/three ~docs/two ?one", $"+{string.Join(' ', found.Added)} -{string.Join(' ', found.Gone)} ~{string.Join(' ', found.Changed)} ?{string.Join(' ', found.Unread)}");
            Same((3, 1, 1, 1), (found.AddedCount, found.GoneCount, found.ChangedCount, found.UnreadCount));
            Same(("/data", Main), (world.Ubuntu.Mounts.Values.Single(), world.Ubuntu.Auto.Values.Single()));
            using var stop = new CancellationTokenSource();
            Same(End.Stopped, (await world.Engine.Compare(Main, backup, step => { if (step.Step == "compare") stop.Cancel(); }, stop.Token)).End);
            Same("/data", world.Ubuntu.Mounts.Values.Single());  // Nothing was changed, so nobody has to answer anything.
            world.Clean();
            world.Healthy();
        }
    }

    public async Task Using_a_disk_can_be_tried_as_the_default_account()
    {
        using var world = Filled();
        Same(("", ""), ((await world.Engine.Try(Main)).Trial is { } fine ? (fine.Read, fine.Write) : default));
        world.Ubuntu.Access[world.Pc.Files[Main].Image] = "read";
        Same(("", "rights", "root"), ((await world.Engine.Try(Main)).Trial is { } less ? (less.Read, less.Write, less.Owner) : default));
        Same(End.Refused, (await world.Engine.Try(Other)).End);
        world.Clean();
    }

    public async Task A_check_says_what_is_wrong_and_changes_nothing()
    {
        foreach (bool isDamaged in new[] { false, true })
        {
            using var world = Filled(true);
            world.Pc.Files[Main].Errors = isDamaged;
            var result = await world.Engine.Check(Main);
            Ok(result);
            Same((isDamaged, isDamaged ? 2 : 0), (result.Health!.IsDamaged, result.Health.Faults));
            Same(isDamaged, world.Pc.Files[Main].Errors);
            Same(isDamaged ? "" : "/data", string.Join(' ', world.Ubuntu.Mounts.Values));  // Linux does not go on writing to a damaged disk.
            True(result.Health.Report.Length > 0, "The words of the check are gone.");
            world.Clean();
        }
    }

    public async Task A_file_without_a_description_becomes_a_disk_of_its_own()
    {
        using var world = Filled();
        world.Pc.Files[Plain] = world.Pc.Files[Main].Copy("plain");  // An old copy of a disk of the list, with the same IDs.
        var before = world.Pc.Files[Plain].Modified;
        Ok(await world.Engine.Clone(Plain, Moved, "From before", world.Ubuntu.Info.Id));
        var made = world.Data.Disk(Moved)!;
        True(made.Image != world.Pc.Files[Main].Image && made.Uuid != world.Pc.Files[Main].Uuid, "Two disks have one ID.");
        Same(("From before", before, false), (made.Title, world.Pc.Files[Plain].Modified, made.Connected));
        Same(Files(world, Main), Files(world, Moved));
        Ok(await world.Engine.Connect(Moved, world.Ubuntu.Info.Id, "/before"));  // Beside the one of today.
        Same(2, world.Ubuntu.Mounts.Count);
        world.Clean();
        world.Healthy();
    }

    public void A_disk_gets_another_name_without_its_file()
    {
        using var world = Filled();
        world.Engine.Rename(Main, " Photos ");
        Same(("Photos", Main), (world.Data.Disk(Main)!.Title, world.Data.Disk(Main)!.Path));
        foreach (string bad in new[] { "", "  ", new string('x', 200), "a\nb" })
            try { world.Engine.Rename(Main, bad); True(false, $"The name “{bad}” was taken."); } catch (Refusal refusal) { Same(Codes.Title, refusal.Code); }
        Same("Photos", world.Data.Disk(Main)!.Title);
    }

    public async Task A_new_disk_carries_the_name_of_its_file()
    {
        using var world = new World();
        string path = On('C', @"Disks\My_photos-2026-and-older.vhdx");
        Ok(await world.Engine.Create(world.Choice(path: path)));
        Same("My_photos-2026-a", world.Pc.Files[path].Label);
    }
}
