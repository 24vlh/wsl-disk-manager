using System.Collections;

namespace WslDisks.App.Tests;

/// <summary>
/// The window looks at the invented PC from one thread while a work changes it from another. Each change makes a new list, so a look sees a whole one.
/// With an ordinary list one of 2712 pictures failed on a row that had just gone.
/// </summary>
internal sealed class Steady<T> : IEnumerable<T>
{
    private readonly System.Threading.Lock turn = new();
    private volatile T[] all = [];

    public int Count => all.Length;
    public T this[int at] { get => all[at]; set => Change(now => [.. now[..at], value, .. now[(at + 1)..]]); }
    public void Add(T one) => Change(now => [.. now, one]);
    public void Insert(int at, T one) => Change(now => [.. now[..at], one, .. now[at..]]);
    public void AddRange(IEnumerable<T> more) => Change(now => [.. now, .. more]);
    public void Remove(T one) => Change(now => Array.IndexOf(now, one) is >= 0 and var at ? [.. now[..at], .. now[(at + 1)..]] : now);
    public void RemoveAll(Predicate<T> which) => Change(now => Array.FindAll(now, one => !which(one)));
    public void Clear() => Change(_ => []);
    public T? Find(Predicate<T> which) => Array.Find(all, which);
    public int FindIndex(Predicate<T> which) => Array.FindIndex(all, which);
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)all).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private void Change(Func<T[], T[]> next) { lock (turn) all = next(all); }
}

/// <summary>The same for what has a name. A look at the backups failed once when a work had just made another one.</summary>
internal sealed class SteadyMap<TKey, TValue> : IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private readonly System.Threading.Lock turn = new();
    private volatile Dictionary<TKey, TValue> all = [];

    public TValue this[TKey key] { get => all[key]; set => Change(now => now[key] = value); }
    public int Count => all.Count;
    public IEnumerable<TKey> Keys => all.Keys;
    public IEnumerable<TValue> Values => all.Values;
    public bool ContainsKey(TKey key) => all.ContainsKey(key);
    public bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out TValue value) => all.TryGetValue(key, out value);
    public void Remove(TKey key) => Change(now => now.Remove(key));
    public void Clear() => Change(now => now.Clear());
    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => all.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private void Change(Action<Dictionary<TKey, TValue>> change)
    {
        lock (turn)
        {
            var next = new Dictionary<TKey, TValue>(all);
            change(next);
            all = next;
        }
    }
}
