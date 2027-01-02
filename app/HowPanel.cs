using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>
/// Which Linux, which folder, and whether it comes back after a restart. The person saves these choices for the disk, with or without connecting it,
/// or uses others for one time and keeps the saved ones.
/// </summary>
internal sealed class HowPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row row;
    private readonly string[] more;
    private readonly bool isShown;
    private readonly PlaceFields place;
    private readonly Form form;
    private readonly RadioButton keep, once;
    private readonly CheckBox returns, opens;
    private readonly TextBlock saved = Words.Small(""), programs = Words.Small("");
    /// <summary>Where programs know the disk until now. Null for one that was never connected here.</summary>
    private readonly string? before;
    private readonly Command save, connect;

    /// <param name="tried">What did not work, so the person goes on from there.</param>
    /// <param name="more">More disks that wait for the same question. They come one after another.</param>
    public HowPanel(MainWindow window, Row row, DiskView view, LinuxPlace? tried = null, Problem? why = null, string[]? more = null)
    {
        (this.window, this.row, this.more) = (window, row, more ?? []);
        (Title, Detail, HelpSubject) = (Lang.Say("how.title", row.Title), this.more.Length > 0 ? Lang.Count("how.more", this.more.Length) : row.Path, "connect");
        isShown = Rows.IsShown(view);
        before = view.Home.Folder ?? view.Disk.Mount;
        string folder = tried?.Folder ?? view.Home.Folder ?? view.Disk.Mount ?? "/" + EngineWork.Plain(row.Title);
        // A Linux that is gone is never replaced here in silence. One that was never chosen begins with the usual one, and the person sees it.
        var linux = tried?.Linux ?? view.Home.Distribution ?? window.Usual;
        place = new PlaceFields(window, row.Path, linux, why is null ? folder : Next(folder));
        returns = Choice.Switch(Lang.Say("new.returns"), Lang.Say("new.returnsIs"));
        returns.IsChecked = tried?.Returns ?? view.Returns ?? window.Work.Preferences.Returns;
        opens = Choice.Switch(Lang.Say("how.opens"), Lang.Say("how.opensIs"));
        opens.IsChecked = view.Disk.Opens;
        keep = Choice.Pick("how", Lang.Say("how.keep", row.Title), Lang.Say("how.keepIs"));
        once = Choice.Pick("how", Lang.Say("how.once"), Lang.Say("how.onceIs"));
        (keep.IsChecked, once.IsChecked) = (tried?.IsOnce != true || isShown, tried?.IsOnce == true && !isShown);
        if (Rows.Saved(view) is { } known) saved.Text = Lang.Say("how.stays", row.Title, known);

        var taken = why is null ? null : new Notice { Outcome = Outcome.Warning, Title = Lang.Say("connect.taken", folder), Message = why.Message, Details = why.Result.Detail };
        UIElement[] said = taken is null ? [] : [taken, .. Files(why!, linux, folder)];
        if (taken is not null && linux is { } there) Loaded += async (_, _) => await Explain(taken, there, folder);
        // A connected disk stays where it is. There is no second place for one time.
        UIElement[] ways = isShown ? [returns, opens] : [Choice.With(keep, new Stack(returns, opens)), once, saved];
        UIElement[] now = isShown ? [Words.Body(Lang.Say("how.now", row.Title, Lang.Say("row.where", view.Linux?.Folder ?? "", Rows.Linux(view))))] : [];
        form = new Form([.. said, .. now, place.Linux, place.Lacks, place.Folder, programs, .. ways]);
        place.In(form);
        Body = form;

        var keeps = form.Submit(Lang.Say("how.save"), Save);
        save = new Command(Lang.Say("how.save"), async () =>
        {
            place.IsConnecting = false;
            try { await keeps.Run(); }
            finally { place.IsConnecting = true; }
        });
        connect = form.Submit(Lang.Say(isShown ? "how.save" : "how.saveConnect"), isShown ? Save : Connect);
        if (isShown) place.IsConnecting = false;
        SetCommands(isShown ? [connect] : [save, connect]);
        place.Changed += Draw;
        keep.Checked += (_, _) => Draw();
        once.Checked += (_, _) => Draw();
        Draw();
    }

    private bool IsOnce => once.IsChecked == true;
    private LinuxPlace Now => new(place.Chosen!.Value, place.Path, IsOnce ? null : returns.IsChecked == true, IsOnce);

    /// <summary>The next name of the same kind: /photos, /photos-2, /photos-3.</summary>
    private static string Next(string folder) => folder.LastIndexOf('-') is > 0 and var at && int.TryParse(folder[(at + 1)..], out int number) ? $"{folder[..at]}-{number + 1}" : folder + "-2";

    private void Draw()
    {
        save.IsHidden = IsOnce;
        // The folder is an address that programs in Linux have written down.
        bool isOther = before is not null && place.Path.Length > 0 && place.Path != before;
        programs.Text = isOther ? Lang.Say("connect.programs", before!) + "." : "";
        programs.Visibility = isOther ? Visibility.Visible : Visibility.Collapsed;
        saved.Visibility = IsOnce && saved.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!isShown) connect.Words = Lang.Say(IsOnce ? "how.connectOnce" : "how.saveConnect");
    }

    /// <summary>WSL says only that the folder cannot be used. Linux knows by what it is taken.</summary>
    private async Task Explain(Notice said, Guid linux, string folder)
    {
        if (PlaceFields.Words(await window.Work.CheckFolder(row.Path, linux, folder)) is { Length: > 0 } words) said.Message = words;
    }

    /// <summary>What is in a folder that is taken decides whether the person wants it back.</summary>
    private UIElement[] Files(Problem why, Guid? linux, string folder) => why.Result.Code is Codes.Occupied or Codes.FolderFiles && window.Systems.FirstOrDefault(system => system.Id == linux) is { } there
        ? [new Command(Lang.Say("old.files"), () => window.Work.ShowFolder(there.Name, folder), "openFolder").Button(Look.Link)] : [];

    /// <summary>It is a wish of this app alone, so Linux hears nothing of it.</summary>
    private async Task<Result> KeepOpens() => !IsOnce && window.View(row.Path) is { } now && now.Disk.Opens != (opens.IsChecked == true) ? await window.Work.SetOpens(row.Path, opens.IsChecked == true) : new(WslDisks.End.Done);

    private async Task Save()
    {
        if (await KeepOpens() is { Ok: false } refusedToo)
        {
            form.Error = place.AtTheEnd(new Problem(refusedToo));
            return;
        }
        if (await window.Work.Choose(row.Path, Now) is { Ok: false } refused)
        {
            form.Error = place.AtTheEnd(new Problem(refused));
            return;
        }
        await window.Refresh();
        Goes();
    }

    private async Task Connect()
    {
        if (await KeepOpens() is { Ok: false } refused)
        {
            form.Error = place.AtTheEnd(new Problem(refused));
            return;
        }
        // Its row says that it is connected. Whoever opened something else meanwhile keeps that.
        if (await window.Connect(row, Now, more) && more.Length > 0 && window.Panel is null) window.How(more);
    }

    private void Goes()
    {
        if (more.Length > 0) window.How(more);
        else window.ShowDisk(row.Path);
    }
}
