using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace SentinelRoster;

// Only value snapshots cross the framework / disk boundary. Never cache game pointers,
// account ids, retainer ids or the character's raw content id.
internal sealed record Venture(int Number, int Level, uint Mission, long Finish);
internal sealed record Deadline(string Count, DateTimeOffset Until)
{
    internal string Display(DateTimeOffset now) => now < Until ? Count : "Unconfirmed";
    internal static DateTimeOffset Next(DateTimeOffset now, bool weekly)
    {
        var next = new DateTimeOffset(now.UtcDateTime.Date.AddHours(weekly ? 8 : 15), TimeSpan.Zero);
        if (weekly) next = next.AddDays(((int)DayOfWeek.Tuesday - (int)next.DayOfWeek + 7) % 7);
        return next <= now ? next.AddDays(weekly ? 7 : 1) : next;
    }
}
internal sealed record Unlocks(DateTimeOffset At, uint[] Owned, int Total);
internal sealed record Bags(DateTimeOffset At, int Capacity, int Free, Dictionary<uint, int> Items, Dictionary<uint, int> Currencies, Dictionary<uint,StockPair>? Qualities=null);
internal sealed record Query(uint Item, DateTimeOffset At);
internal sealed record StockRow(string Location, int Count, long ObservedUnix, StockPair? Quality=null,bool Cached=false);
internal sealed record StockRead(DateTimeOffset At, StockRow[] Locations);
internal sealed record UpdateData
{
    public DateTimeOffset Seen { get; init; }
    public string Name { get; init; } = "";
    public string Home { get; init; } = "";
    public string World { get; init; } = "";
    public string Center { get; init; } = "";
    public string Area { get; init; } = "";
    public string Job { get; init; } = "";
    public string Activity { get; init; } = "";
    public Reading? Live {get;init;}
    internal UpdateData WithoutMovement()=>Live is {Movement:not null} live?this with {Live=live with {Movement=null}}:this;
    public uint? Gil { get; init; }
    public int? Condition { get; init; }
    public int? Mgp { get; init; }
    public Deadline? Daily { get; init; }
    public Deadline? Weekly { get; init; }
    public Dictionary<string, int>? Jobs { get; init; }
    public Bags? Bags { get; init; }
    public Venture[]? Ventures { get; init; }
    public DateTimeOffset? VenturesAt { get; init; }
    public Dictionary<uint, StockRead> Storage { get; init; } = [];
    public string[]? Unfinished { get; init; }
    public Dictionary<string, string> Reports { get; init; } = [];
    public Dictionary<string, Unlocks> Unlocked { get; init; } = [];
}

internal sealed record Note(string Nickname = "", string Group = "", int Order = 0, bool Favorite = false, bool Pin = true, string Tasks = "");
internal sealed record Session(string Key, DateTimeOffset Began, Guid Lease)
{
    public static Session Start(ulong content, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfZero(content);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"SentinelRoster/v1/{content:X16}")));
        return new(key, now, Guid.NewGuid());
    }
}
internal sealed record Money(long Gained = 0, long Spent = 0)
{
    public long Net => Gained - Spent;
    internal Money Add(long difference) => difference >= 0 ? this with { Gained = Gained + difference } : this with { Spent = Spent - difference };
}
internal sealed record CardState(string Key)
{
    public Guid Lease { get; init; }
    public bool Connected { get; init; }
    public DateTimeOffset? Pulse { get; init; }
    public Note Note { get; init; } = new();
    public UpdateData Data { get; init; } = new();
    public Dictionary<int, Money> Ledger { get; init; } = [];
    internal bool Online(DateTimeOffset now)
    {
        var seen = Pulse ?? Data.Seen;
        return Connected && seen <= now.AddSeconds(2) && now < seen.AddSeconds(25);
    }

    internal Money Earnings(DateTimeOffset now, int range)
    {
        var date = DateOnly.FromDateTime(now.UtcDateTime);
        int days = range switch { 1 => ((int)date.DayOfWeek + 6) % 7, 2 => date.Day - 1, _ => 0 };
        int start = date.DayNumber - days;
        long gained = 0, spent = 0;
        foreach (var (key, change) in Ledger)
            if (key >= start && key <= date.DayNumber) { gained += change.Gained; spent += change.Spent; }
        return new(gained, spent);
    }

    internal CardState Apply(Session owner, UpdateData next)
    {
        if ((Pulse ?? Data.Seen) > next.Seen || (Lease != owner.Lease && Online(next.Seen))) return this;
        var ledger = Ledger;
        // Never turn a login balance, an observation gap or another client into income.
        if (next.Gil is { } gil && Data.Gil is { } prior && prior != gil && Lease == owner.Lease && Online(next.Seen) && next.Seen - Data.Seen < TimeSpan.FromSeconds(25))
        {
            int day = DateOnly.FromDateTime(next.Seen.UtcDateTime).DayNumber;
            ledger = ledger.Where(p => p.Key > day - 400).ToDictionary();
            ledger[day] = (ledger.GetValueOrDefault(day) ?? new()).Add((long)gil - prior);
        }
        var collection = new Dictionary<string, Unlocks>(Data.Unlocked);
        foreach (var (kind, snapshot) in next.Unlocked) collection[kind] = snapshot;
        var stock = new Dictionary<uint, StockRead>(Data.Storage);
        foreach (var (id, reading) in next.Storage) stock[id] = reading;
        while (stock.Count > 48) stock.Remove(stock.MinBy(pair => pair.Value.At).Key);
        next = next with
        {
            Storage = stock,
            Unlocked = collection, Bags = next.Bags ?? Data.Bags, Jobs = next.Jobs ?? Data.Jobs,
            Ventures = next.Ventures ?? Data.Ventures, VenturesAt = next.VenturesAt ?? Data.VenturesAt,
            Daily = next.Daily ?? Data.Daily, Weekly = next.Weekly ?? Data.Weekly
        };
        return this with { Lease = owner.Lease, Connected = true, Pulse = next.Seen, Ledger = ledger, Data = next };
    }
}

// All disk mutations reload the latest record under the same inter-process lock.
// A torn write leaves only a .tmp file. Readers open committed .json files only.
internal sealed class Store(string root)
{
    private readonly Dictionary<string, (DateTime Stamp, long Length, CardState Card)> cache = [];
    internal bool Unreadable { get; private set; }

    internal static void Replace(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, true);
    }
    internal static FileStream Lock(string path) => new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    private string PathFor(string key)
    {
        if (key.Length != 64 || !key.All(char.IsAsciiHexDigit)) throw new InvalidDataException();
        return Path.Combine(root, key + ".json");
    }
    internal T WithLock<T>(Func<T> operation)
    {
        Directory.CreateDirectory(root);
        // Jitter avoids a convoy when several clients start and compile their
        // serializers at once. Only the worker waits for the shared file lock.
        long deadline = Environment.TickCount64 + 20000;
        while (true)
        {
            FileStream gate;
            try { gate = Lock(Path.Combine(root, "roster.lock")); }
            catch (IOException) when (Environment.TickCount64 < deadline)
            { Thread.Sleep(Random.Shared.Next(3, 23)); continue; }
            using (gate) return operation();
        }
    }
    private CardState? Load(string path, bool allowCached = false)
    {
        var info = new FileInfo(path);
        if (!info.Exists) { cache.Remove(path); return null; }
        if (info.Length > 4 * 1024 * 1024) throw new InvalidDataException();
        if (allowCached && cache.TryGetValue(path, out var saved) &&
            saved.Stamp == info.LastWriteTimeUtc && saved.Length == info.Length) return saved.Card;
        var card = JsonSerializer.Deserialize<CardState>(File.ReadAllBytes(path));
        if (card?.Data == null || card.Note == null || card.Ledger == null || card.Data.Unlocked == null ||
            card.Data.Live is {Others:null} || card.Data.Live?.Others.Any(w=>w==null)==true || card.Data.Live is {Wallet:null} || card.Data.Live?.Wallet.Any(x=>x==null)==true || card.Data.Reports == null || card.Data.Storage == null || card.Note.Tasks == null || card.Note.Group == null ||
            card.Data.Unlocked.Values.Any(v => v?.Owned == null) || card.Ledger.Values.Any(v => v == null) ||
            card.Data.Storage.Values.Any(v => v?.Locations == null || v.Locations.Any(x => x == null || x.ObservedUnix is < 0 or > 253402300799)) ||
            card.Key != Path.GetFileNameWithoutExtension(path) || !card.Key.All(char.IsAsciiHexDigit))
            throw new InvalidDataException();
        cache[path] = (info.LastWriteTimeUtc, info.Length, card);
        return card;
    }
    private void Write(string path, CardState card)
    {
        Replace(path, JsonSerializer.SerializeToUtf8Bytes(card));
        cache.Remove(path);
    }
    internal void Search(Query request) => WithLock(() =>
    {
        Replace(Path.Combine(root, "stock.query"), JsonSerializer.SerializeToUtf8Bytes(request));
        return true;
    });
    internal Query? Pending() => WithLock(() =>
    {
        var path = Path.Combine(root, "stock.query");
        return File.Exists(path) ? JsonSerializer.Deserialize<Query>(File.ReadAllBytes(path)) : null;
    });
    internal CardState[] Read() => WithLock(() =>
    {
        Unreadable = false;
        var list = new List<CardState>();
        foreach (var path in Directory.EnumerateFiles(root, "*.json"))
        {
            if (Path.GetFileNameWithoutExtension(path).Length != 64) continue;
            try { if (Load(path, true) is { } card) list.Add(card); }
            catch (Exception e) when (e is JsonException or InvalidDataException)
            {
                // A single damaged record must neither hide the others nor be silently replaced.
                Unreadable = true;
                cache.Remove(path);
            }
        }
        return list.OrderByDescending(c => c.Note.Favorite).ThenBy(c => c.Note.Order).ThenBy(c => c.Key).ToArray();
    });
    private static bool Deleted(string path, Session s) =>
        File.Exists(path) && s.Began.UtcTicks <= long.Parse(File.ReadAllText(path), System.Globalization.CultureInfo.InvariantCulture);
    private static void Mark(string path, DateTimeOffset now) =>
        Replace(path, Encoding.ASCII.GetBytes(now.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    internal bool Publish(Session s, UpdateData data) => WithLock(() =>
    {
        var path = PathFor(s.Key);
        if (Deleted(path + ".removed", s) || Deleted(Path.Combine(root, "cleared"), s)) return false;
        var record = Load(path) ?? new(s.Key);
        var changed = record.Apply(s, data);
        if (ReferenceEquals(record, changed)) return false;
        Write(path, changed);
        return true;
    });
    internal void Touch(Session s, DateTimeOffset now) => WithLock(() =>
    {
        var path = PathFor(s.Key);
        if (Load(path) is { Connected: true } card && s.Lease == card.Lease && (card.Pulse ?? card.Data.Seen) < now)
            Write(path, card with { Pulse = now, Data=card.Data.WithoutMovement() });
        return 0;
    });
    internal void Logout(Session s) => WithLock(() =>
    {
        var path = PathFor(s.Key);
        if (Load(path) is { } card && s.Lease == card.Lease)
            Write(path, card with { Connected = false, Data=card.Data.WithoutMovement() });
        return 0;
    });
    internal bool Edit(string key, Note previous, Note updated) => WithLock(() =>
    {
        var path = PathFor(key);
        if (Load(path) is not { } card || card.Note != previous) return false;
        Write(path, card with { Note = updated });
        return true;
    });
    internal void Remove(string? key, DateTimeOffset now) => WithLock(() =>
    {
        if (key == null)
        {
            Mark(Path.Combine(root, "cleared"), now);
            foreach (var file in Directory.EnumerateFiles(root))
            {
                var name = Path.GetFileName(file);
                if (name.Length >= 69 && name[..64].All(char.IsAsciiHexDigit) &&
                    name[64..] is ".json" or ".json.removed" or ".json.tmp" or ".json.removed.tmp") File.Delete(file);
            }
            cache.Clear();
            File.Delete(Path.Combine(root, "stock.query"));
        }
        else
        {
            var path = PathFor(key);
            Mark(path + ".removed", now);
            File.Delete(path); File.Delete(path + ".tmp");
            cache.Remove(path);
        }
        return 0;
    });
}

// User interface geometry belongs to a running window slot. Character records
// belong to the local OS user. One client's appearance save cannot replace another's.
internal sealed class LocalSync : IDisposable
{
    private readonly Store store;
    private readonly FileStream slot;
    private readonly string preferences;
    private readonly Task worker;
    private readonly Channel<Action> queue = Channel.CreateUnbounded<Action>(new() { SingleReader = true });
    private int polling;
    internal readonly Settings Options;
    internal volatile CardState[] Cards = [];
    internal volatile string Warning = "";
    internal volatile bool Conflict;
    internal volatile Query? Request;
    internal void Search(Query q) => Enqueue(() => { store.Search(q); Request = q; });

    internal LocalSync(string root)
    {
        Directory.CreateDirectory(root);
        store = new(root);
        for (int index = 1; ; index++)
        {
            preferences = Path.Combine(root, $"screen-{index}.prefs");
            try { slot = Store.Lock(preferences + ".lock"); break; }
            catch (IOException) when (index < 64) { }
        }
        try
        {
            Options = File.Exists(preferences) ? JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(preferences)) ?? new() : new();
        }
        catch { Options = new(); Warning = "Screen preferences could not be restored."; }
        worker = Task.Run(Pump);
        Poll(null, null);
    }
    private async Task Pump()
    {
        try
        {
            await foreach (var job in queue.Reader.ReadAllAsync().ConfigureAwait(false))
                try { job(); }
                catch (Exception) { Warning = "Local storage unavailable. Check folder access and free space."; }
        }
        finally { slot.Dispose(); }
    }
    private void Enqueue(Action action) => queue.Writer.TryWrite(action);
    internal void Save()
    {
        var copy = JsonSerializer.SerializeToUtf8Bytes(Options);
        Enqueue(() => Store.Replace(preferences, copy));
    }
    internal void Poll(Session? session, UpdateData? sample, DateTimeOffset? heartbeat = null)
    {
        if (Interlocked.Exchange(ref polling, 1) != 0) return;
        Enqueue(() =>
        {
            try
            {
                bool damaged = false;
                try
                {
                    if (session != null && sample != null)
                        Conflict = !store.Publish(session, sample);
                    else if (session != null && heartbeat != null)
                        store.Touch(session, heartbeat.Value);
                }
                catch (Exception e) when (e is JsonException or InvalidDataException) { damaged = true; }
                Cards = store.Read();
                if (store.Unreadable || damaged) Warning = "An unreadable record was skipped. Check the local Roster folder.";
                Request = store.Pending();
            }
            finally { Volatile.Write(ref polling, 0); }
        });
    }
    internal void End(Session session) => Enqueue(() => { store.Logout(session); Conflict = false; Cards = store.Read(); });
    internal void Edit(CardState card, Note note) => Enqueue(() =>
    {
        Warning = store.Edit(card.Key, card.Note, note) ? "" : "Another window edited this character. Reopen its details.";
        Cards = store.Read();
    });
    internal void Delete(string? key, DateTimeOffset now) => Enqueue(() => { store.Remove(key, now); Cards = store.Read(); Warning = ""; Request = store.Pending(); });
    public void Dispose()
    {
        queue.Writer.TryComplete();
        worker.Wait(TimeSpan.FromSeconds(2));
    }
}
