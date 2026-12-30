using System.Reflection;
using System.Runtime.ExceptionServices;

namespace WslDisks.App;

/// <summary>Something that the app needs in a Linux and that is not there, although the app could install it.</summary>
/// <param name="Manager">The program that installs others in this Linux, for example apt.</param>
public sealed record Lack(Guid Linux, string Name, Kit Kit, string Manager)
{
    /// <summary>Null when something else is in the way, and for a Linux whose way to install programs the app does not know. Then the words of the refusal say what to type.</summary>
    public static Lack? Of(Result? result)
    {
        if (result is not { Ok: false, Code: Codes.Python or Codes.Tools, Facts: { } facts }) return null;
        return Guid.TryParse(facts.GetValueOrDefault("linux"), out var linux) && facts.GetValueOrDefault("manager") is { Length: > 0 } manager
            ? new(linux, facts.GetValueOrDefault("name") ?? "Linux", result.Code == Codes.Python ? Kit.Python : Kit.Tools, manager) : null;
    }

    /// <summary>For a person who prefers to do it in a terminal.</summary>
    public string Typed => $"sudo {Manager} install {(Kit == Kit.Python ? "python3" : "e2fsprogs util-linux")}";
}

/// <summary>
/// Stands between the window and the disks. When an operation is refused because a Linux lacks a program, it asks the person. After a yes and a good installation it does the same operation again, with the same values.
/// The job that began it only waits meanwhile, so nobody types anything twice, and no panel and no later operation can forget to offer it.
/// It installs nothing itself. Only the question does that, and only after a press.
/// </summary>
public class AskingWork : DispatchProxy
{
    /// <summary>The window begins these by itself, for example while somebody writes the name of a folder. A question would come out of nothing, so the place that asked shows the reason with its button.</summary>
    private static readonly HashSet<string> Quiet = [nameof(IDiskWork.Look), nameof(IDiskWork.CheckFolder), nameof(IDiskWork.CountInside), nameof(IDiskWork.Since), nameof(IDiskWork.Install)];
    private static readonly MethodInfo Asks = typeof(AskingWork).GetMethod(nameof(Until), BindingFlags.Instance | BindingFlags.NonPublic)!;
    /// <summary>What the person did not want during one piece of work with several disks.</summary>
    private static readonly AsyncLocal<HashSet<(Guid Linux, Kit Kit)>?> Refused = new();
    private static readonly AsyncLocal<Action?> Again = new();

    private IDiskWork work = null!;
    private Func<Lack, CancellationToken, Task<bool>> ask = null!;

    /// <param name="ask">Asks and installs. True only when it is there now.</param>
    public static IDiskWork Around(IDiskWork work, Func<Lack, CancellationToken, Task<bool>> ask)
    {
        var around = Create<IDiskWork, AskingWork>();
        ((AskingWork)around).work = work;
        ((AskingWork)around).ask = ask;
        return around;
    }

    /// <summary>From here to the end of this work one "Not now" counts for every disk of the same Linux.</summary>
    public static void AskOnce() => Refused.Value = [];

    /// <summary>What begins again together with the work after an installation: the clock of its step. The time in which a question stood there or something was installed is no time of the work.</summary>
    public static void WhenItGoesOn(Action again) => Again.Value = again;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        object? Call() => method!.Invoke(work, BindingFlags.DoNotWrapExceptions, null, args, null);
        if (Quiet.Contains(method!.Name) || !method.ReturnType.IsGenericType || !typeof(Task).IsAssignableFrom(method.ReturnType)) return Call();
        return Asks.MakeGenericMethod(method.ReturnType.GenericTypeArguments[0]).Invoke(this, BindingFlags.DoNotWrapExceptions, null, [(Func<object?>)Call, args?.OfType<CancellationToken>().FirstOrDefault() ?? default], null);
    }

    private async Task<T> Until<T>(Func<object?> call, CancellationToken stop)
    {
        var good = new List<(SavedDisk, Result)>();
        while (true)
        {
            T answer = default!;
            Refusal? thrown = null;
            try { answer = await (Task<T>)call()!; }
            catch (Refusal refusal) { thrown = refusal; }
            // The second time only the disks that were still away are brought back. The person hears about all of them.
            if (answer is Returned back)
            {
                good.AddRange(back.Disks.Where(item => item.Result.Ok));
                answer = (T)(object)new Returned([.. good, .. back.Disks.Where(item => !item.Result.Ok)]);
            }
            var lack = thrown is not null ? Lack.Of(Result.Of(thrown, false)) : Missing(answer);
            if (lack is not null && Refused.Value?.Contains((lack.Linux, lack.Kit)) != true)
            {
                if (await ask(lack, stop))
                {
                    Again.Value?.Invoke();
                    continue;
                }
                Refused.Value?.Add((lack.Linux, lack.Kit));
                // Whoever stopped the work while the question stood there did not refuse anything.
                if (stop.IsCancellationRequested && answer is Result waited) return (T)(object)(waited with { End = End.Stopped, Code = Codes.Cancelled });
            }
            if (thrown is not null) ExceptionDispatchInfo.Throw(thrown);
            return answer;
        }
    }

    /// <summary>What an answer waits for. Work with several disks begins again only when nothing of it was done, because a second time would do the good ones twice.</summary>
    private static Lack? Missing(object? answer) => answer switch
    {
        Result result => Lack.Of(result),
        SetResult { Disks: var disks } when disks.All(disk => !disk.Result.Ok) => disks.Select(disk => Lack.Of(disk.Result)).FirstOrDefault(lack => lack is not null),
        Returned { Disks: var disks } => disks.Select(disk => Lack.Of(disk.Result)).FirstOrDefault(lack => lack is not null),
        _ => null
    };
}
