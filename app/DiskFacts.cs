using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>One disk: what holds now, what is saved for it, whether it comes back, and the file that it is in. What the row says in a narrow list is here in full.</summary>
internal sealed class DiskFacts : SidePanel
{
    private readonly MainWindow window;
    private Row row;
    private DiskView view;
    private string shown = "";
    private LineDisclosure? named, exact;
    private TextBox name = new();

    public DiskFacts(MainWindow window, Row row, DiskView view)
    {
        (this.window, this.row, this.view) = (window, row, view);
        Draw();
        window.Follow(this, Renew);
    }

    /// <summary>Everything here that can change while the panel is open.</summary>
    private string Signature => string.Join('\n', row.Title, row.Linux, row.LinuxDetail, row.Away, row.AwayDetail, window.Drive(row), row.Free, row.Next, view.State, view.Returns, view.NotBack, view.IsOnce, view.IsForeign, view.File.Allocated >> 30, view.Linux?.Errors, view.Linux?.Partial?.Length,
        view.Unfinished?.Id, view.Unfinished?.Step, window.OldFile(row)?.Path, window.LastBackup(row), window.CannotChoose(row), window.CannotCopy(row), window.CannotTake(row));

    /// <summary>The list was read anew. The details of a disk never say something else than its row.</summary>
    private void Renew()
    {
        if (window.Disks.FirstOrDefault(other => other.Path == row.Path) is not { } now || window.View(row.Path) is not { } seen) return;
        string before = row.Title;
        (row, view) = (now, seen);
        if (Signature == shown) return;
        bool isNamed = named?.IsExpanded == true, isExact = exact?.IsExpanded == true;
        var (written, at, isWriting) = (name.Text, name.CaretIndex, name.IsKeyboardFocused);
        Draw();
        if (named is not null) named.IsExpanded = isNamed;
        if (exact is not null) exact.IsExpanded = isExact;
        // Whoever writes another name keeps the letters and the place in them.
        if (written != before) name.Text = written;
        if (isWriting && name.Focus()) name.CaretIndex = at;
    }

    private void Draw()
    {
        shown = Signature;
        (Title, HelpSubject) = (row.Title, view.State == State.LinuxGone ? "connect" : "start");
        Status = new StateLabel(row.Linux, row.Tone);
        Menu = new MenuButton(Lang.Say("row.more", row.Title), () => window.Others(row));
        bool isShown = Rows.IsShown(view), isGone = view.State == State.LinuxGone;
        var file = new Fact(Lang.Say("facts.file"), row.Path);
        file.SetButtons(new CopyButton(Lang.Say("facts.file"), () => row.Path, Lang.Say("facts.copy")));

        var body = new List<UIElement>();
        if (Said() is { } notice) body.Add(notice);
        body.AddRange(Places(isShown, isGone));
        string away = row.AwayDetail.Length > 0 ? Lang.Say("away.why", row.Away, row.AwayDetail) : row.Away;
        if (away.Length > 0 && !isGone) body.Add(new Fact(Lang.Say("column.away"), Lang.Say("facts.sentence", away)));
        body.Add(file);
        if (row.Free.Length > 0) body.Add(new Fact(Lang.Say("column.free"), row.Free));
        if (view.File is { Fault: null, Allocated: > 0 } size) body.Add(new Fact(Lang.Say("facts.windows"), Lang.Size(size.Allocated)));
        if (view.Disk.LastConnected is { } last && row.IsAway) body.Add(new Fact(Lang.Say("facts.last"), Lang.When(last.LocalDateTime, alone: true)));
        body.Add(new Fact(Lang.Say("facts.backed"), window.LastBackup(row) is { } backed ? Lang.When(backed.LocalDateTime, alone: true) : Lang.Say("facts.never")));
        if (row.IsAway && window.Drive(row) is { Length: > 0 } drive) body.Add(Words.Body(drive));
        // The disk is free, but its Linux did not start, so the folder name is still reserved there.
        if (view.Unfinished is { Kind: Kind.Disconnect, Step: "names" } open)
            body.Add(new PanelLine("folder", Lang.Say("facts.name", open.Folder ?? "", open.DistributionName ?? "Linux"), Lang.Say("facts.nameIs"), new Command(Lang.Say("facts.free"), () => window.FreeName(row, open)).Button(Look.Link)) { IsBoxed = true });
        if (view.Linux is { Given: true }) body.Add(new PanelLine("people", Lang.Say("access.given", Rows.Linux(view)), Lang.Say("access.givenIs"), new Command(Lang.Say("access.back"), () => window.Open(new AccessPanel(window, row, false))).Button(Look.Link)) { IsBoxed = true });
        // Whoever closed the question finds it here again.
        if (window.OldFile(row) is { } old) body.Add(window.OldLine(row, old, new Cluster([.. new[] { window.WayBack(row), window.AskOld(row, old)[^1] }.OfType<Command>().Select(command => command.Button(Look.Link))])));
        body.AddRange(Begun());
        if (Ways(isShown) is { Length: > 0 } ways) body.Add(new Cluster(ways));
        body.Add(named = Named());
        exact = view.File.Fault is null ? Exact() : null;
        if (exact is not null) body.Add(exact);
        Body = new Stack([.. body]);

        if (isGone) SetCommands(new Command(Lang.Say("facts.again"), Again), new Command(Lang.Say("do.choose"), () => window.Next(row.Path)));
        else if (row.Next != Do.None) SetButtons(new Command(MainWindow.Way(row.Next), () => window.Next(row.Path)).Button());
        else SetButtons();
    }

    /// <summary>What stands in the way of using this disk, with what helps. A disk that is fine says nothing here.</summary>
    private Notice? Said() => view.State switch
    {
        State.LinuxGone => new() { Outcome = Outcome.Warning, Title = view.LinuxName is { } gone ? Lang.Say("gone.notHere", gone) : Lang.Say("gone.notHereToo"), Message = Lang.Say("gone.safe", row.Title) },
        State.Closed => new() { Outcome = Outcome.Warning, Title = Lang.Say("access.closed", Rows.Linux(view)), Message = Lang.Say("access.closedIs"), Action = new Command(Lang.Say("access.give"), () => window.Open(new AccessPanel(window, row, true))).Button() },
        State.Unsure => new() { Outcome = Outcome.Warning, Title = Lang.Say("access.unsure", Rows.Linux(view)), Message = Lang.Say("access.unsureIs"), Action = new Command(Lang.Say("facts.again"), Again).Button() },
        // Linux itself stops all writing to a disk with errors. A right would change nothing there.
        State.ReadOnly when view.Linux is { Errors: > 0 } => new() { Outcome = Outcome.Warning, Title = Lang.Say("access.read"), Message = Lang.Say("facts.errorsIs"), Action = new Command(Lang.Say("menu.check"), () => window.Check(row)) { Off = window.CannotCopy(row) }.Button() },
        State.ReadOnly => new() { Outcome = Outcome.Warning, Title = Lang.Say("access.read"), Message = Lang.Say("access.readIs"), Action = new Command(Lang.Say("access.give"), () => window.Open(new AccessPanel(window, row, true))).Button() },
        _ when view.NotBack is { } why => new() { Outcome = Outcome.Warning, Title = Lang.Say("notBack.title"), Message = Lang.Say("notBack.is"), Details = why },
        // Linux counts them until a repair. The disk can still work, and only a check says what they mean.
        _ when view.Linux is { Errors: > 0 and var errors } => new() { Outcome = Outcome.Warning, Title = Lang.Count("facts.errors", errors), Message = Lang.Say("facts.errorsIs"), Action = new Command(Lang.Say("menu.check"), () => window.Check(row)) { Off = window.CannotCopy(row) }.Button() },
        _ => null
    };

    /// <summary>Where the disk is, where it belongs, and what a restart does with it.</summary>
    private IEnumerable<Fact> Places(bool isShown, bool isGone)
    {
        bool isApart = view.IsOnce || view.IsForeign;
        Button Change() => new Command(Lang.Say("facts.change"), () => window.How([row.Path])) { Off = window.CannotChoose(row) }.Button(Look.Link);
        if (isShown || view.State is not (State.Off or State.LinuxGone) && row.LinuxDetail.Length > 0)
        {
            var now = new Fact(Lang.Say(isShown && isApart ? "facts.now" : "column.linux"), row.LinuxDetail);
            if (isShown && !isApart) now.SetButtons(Change());
            yield return now;
        }
        if (!isShown || isApart)
        {
            var saved = new Fact(Lang.Say("facts.saved"), Rows.Saved(view) ?? Lang.Say("row.noPlace"));
            // The way to another Linux is the main button of a disk whose Linux is gone.
            if (!isGone && !view.IsForeign) saved.SetButtons(Change());
            yield return saved;
        }
        if (isGone) yield return new(Lang.Say("facts.after"), Lang.Say(view.Returns == true ? "facts.afterGone" : "facts.afterNot"));
        else if (view.IsForeign) yield return new(Lang.Say("facts.after"), Lang.Say("facts.afterForeign"));
        else if (view.IsOnce) yield return new(Lang.Say("facts.after"), Lang.Say(view.Returns == true ? "facts.afterSaved" : "facts.afterNot"));
        else if (view.Home.IsMade) yield return new(Lang.Say("facts.after"), Switch());
        // Without a place nobody can say where it should come back. The same panel asks for all of it.
        else yield return new(Lang.Say("facts.after"), Lang.Say("facts.afterOpen"));
    }

    private FrameworkElement Switch() => Choice.Switch(Lang.Say("new.returns"), Lang.Say(row.IsAway ? "new.returnsLater" : "new.returnsIs"), () => window.View(row.Path)?.Returns == true, async on =>
    {
        // The switch reads again what is true, so after a refusal it goes back.
        var result = await window.Work.SetReturns(row.Path, on);
        await window.Refresh();
        if (!result.Ok) window.Failed(result);
    });

    /// <summary>The name in the list is only a word for the person, so it changes without touching the file or the folder.</summary>
    private LineDisclosure Named()
    {
        var box = name = new TextBox { Text = row.Title };
        var field = new Field(Lang.Say("facts.title"), box, Lang.Say("facts.titleIs"));
        var form = new Form(field);
        form.Check(field, () => box.Text.Trim() is not { Length: > 0 } wanted ? Lang.Say("new.needsName") : window.Called(wanted) is { } other && other.Path != row.Path ? Lang.Say("new.taken", other.Title, other.Drive) : null);
        var save = form.Submit(Lang.Say("facts.saveTitle"), async () =>
        {
            var result = await window.Work.Rename(row.Path, box.Text.Trim());
            if (!result.Ok)
            {
                field.Error = new Problem(result).Message;
                return;
            }
            await window.Refresh();
            window.ShowDisk(row.Path);
        });
        return new LineDisclosure("edit", Lang.Say("facts.rename"), Lang.Say("facts.renameIs"), new Stack(form, save.Button()));
    }

    /// <summary>What only a command or another person asks for: numbers and identifiers, exact and ready to copy.</summary>
    private LineDisclosure Exact()
    {
        var lines = new List<UIElement>();
        void Add(string name, string? value)
        {
            if (value is not { Length: > 0 }) return;
            var fact = new Fact(Lang.Say(name), value);
            fact.SetButtons(new CopyButton(Lang.Say(name), () => value, Lang.Say("facts.copyValue")));
            lines.Add(fact);
        }
        var volume = view.File.Volume;
        Add("exact.label", view.Linux?.Label ?? volume?.Label);
        Add("exact.type", view.Linux?.Filesystem ?? volume?.Type);
        Add("exact.device", view.Linux?.Name);
        Add("exact.uuid", view.Linux?.Uuid ?? (volume?.Uuid ?? view.Disk.Uuid)?.ToString());
        Add("exact.image", view.Disk.Image.ToString());
        Add("exact.account", window.Seen!.Overview.Distributions.FirstOrDefault(one => one.Distribution.Id == view.Distribution?.Id)?.Login is { Length: > 0 } login ? Lang.Say("exact.accountIs", login, view.Distribution!.Name) : null);
        Add("exact.capacity", Bytes(view.File.Capacity));
        Add("exact.used", view.Linux?.Used is { } used ? Bytes(used) : volume is { Total: { } total, Available: { } free } ? Bytes(total - free) : null);
        Add("exact.free", (view.Linux?.Available ?? volume?.Available) is { } left ? Bytes(left) : null);
        Add("exact.file", Bytes(view.File.Allocated));
        lines.Add(new LineButton(new Command(Lang.Say("facts.clone"), () => { window.Open(new MakeDiskPanel(window, Source.Of(row)) { Previous = this }); }, "clone") { Off = window.CannotTake(row) }, Lang.Say("facts.cloneIs")));
        return new LineDisclosure("information", Lang.Say("exact.title"), Lang.Say("exact.titleIs"), new Stack([.. lines]));

        static string Bytes(long count) => Lang.Say("exact.bytes", count.ToString("N0", Lang.Culture), Lang.Size(count));
    }

    /// <summary>A copy that nobody finished lies hidden on this disk and takes room. One that can still go on has its button in the row.</summary>
    private IEnumerable<UIElement> Begun()
    {
        if (view.Unfinished is { Kind: Kind.CopyFiles }) yield break;
        foreach (var part in view.Linux?.Partial ?? [])
        {
            string from = window.Seen!.Overview.Disks.FirstOrDefault(other => other.Disk.Image == part.Source) is { } source ? Rows.Title(source.Disk) : Lang.Say("facts.partOther");
            yield return new PanelLine("partial", Lang.Say("facts.part", from), Lang.Say("facts.partIs"), new Command(Lang.Say("facts.dropPart"), async () =>
            {
                if (await window.Ask(new ConfirmPanel(Lang.Say("facts.partQuestion"), Lang.Say("facts.dropVerb"), Lang.Say("facts.partGoes")).Stays(Lang.Say("facts.partStays", from)))) await window.End(window.Work.DropRest(row.Path, part));
            }) { Off = window.CannotCopy(row) }.Button(Look.Link)) { IsBoxed = true, State = Tone.Caution };
        }
    }

    private Button[] Ways(bool isShown)
    {
        var ways = new List<Button>();
        if (isShown && view.IsForeign) ways.Add(new Command(Lang.Say("facts.keep"), () => window.Keep(row.Path, this)).Button());
        else if (isShown && view.IsOnce) ways.Add(new Command(Lang.Say("facts.keep"), Keep).Button());
        if (isShown) ways.Add(new Command(Lang.Say("facts.open"), () => window.Work.ShowFolder(Rows.Linux(view), window.Folder(row)), "openFolder").Button());
        return [.. ways];
    }

    /// <summary>What was meant for one time becomes the saved choice. The disk stays where it is.</summary>
    private async Task Keep()
    {
        var result = await window.Work.Choose(row.Path, new LinuxPlace(view.Distribution!.Id, window.Folder(row)));
        await window.Refresh();
        if (result.Ok) window.ShowDisk(row.Path);
        else window.Failed(result);
    }

    private async Task Again()
    {
        await window.Refresh();
        window.ShowDisk(row.Path);
    }
}
