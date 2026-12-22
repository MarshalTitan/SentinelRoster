using Dalamud.Bindings.ImGui;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;
namespace SentinelRoster;

internal sealed partial class Feature
{
    private int column, position, itemId;
    private string query = "", groupKind = "";
    private bool differences;
    private uint stockItem;
    private DateTimeOffset requested;
    private string stamp = "";
    private Dictionary<string, HashSet<uint>> found = [];
    private uint[] ids = [];
    private string[] jobs = [];
    private readonly List<(uint Id, string Name)> results = [];
    private const int PageSize = 10;
    private static Dictionary<uint, int>? Counts(CardState row, string kind) => kind == "Currencies"
        ? row.Data.Bags?.Currencies : row.Data.Bags?.Items;

    private void Index(string kind)
    {
        bool catalog = Categories.Contains(kind);
        var revision = string.Join(";", frame.Select(x => x.Key + (catalog ? x.Data.Unlocked.GetValueOrDefault(kind)?.At.UtcTicks :
            kind == "Jobs" ? x.Data.Jobs?.Count : x.Data.Bags?.At.UtcTicks)));
        if (groupKind != kind || revision != stamp)
        {
            if (groupKind != kind) { first = column = 0; query = ""; }
            stamp = revision; groupKind = kind;
            found.Clear();
            var union = new HashSet<uint>();
            var classes = new SortedSet<string>();
            foreach (var r in frame)
            {
                if (kind == "Jobs" && r.Data.Jobs != null) classes.UnionWith(r.Data.Jobs.Keys);
                else if (catalog)
                {
                    if (r.Data.Unlocked.TryGetValue(kind, out var list))
                    {
                        found[r.Key] = new(list.Owned);
                        union.UnionWith(list.Owned);
                    }
                }
                else if (Counts(r, kind) is { } stocks) union.UnionWith(stocks.Keys);
            }
            jobs = classes.ToArray();
            ids = union.Order().ToArray();
            results.Clear(); position = 0;
        }
        // Resolve local sheet labels in slices. A collection of thousands of achievements
        // must not trigger a synchronous sheet scan while moving or opening the panel.
        var at = System.Diagnostics.Stopwatch.GetTimestamp();
        int end = Math.Min(position + 48, kind == "Jobs" ? jobs.Length : ids.Length);
        while (position < end)
        {
            var id = kind == "Jobs" ? 0 : ids[position];
            string name = kind == "Jobs" ? jobs[position] : Label(kind, id);
            ++position;
            if ((name.Contains(query, StringComparison.OrdinalIgnoreCase) || id.ToString().Contains(query, StringComparison.Ordinal)) &&
                (!catalog || !differences || found.Values.Any(list => !list.Contains(id))))
                results.Add((id, name));
            if (System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds > .5) break;
        }
    }
    internal string Figure(CardState r, string kind, uint id, string name)
    {
        if (kind == "Jobs") return r.Data.Jobs?.TryGetValue(name, out var level) == true ? level.ToString() : "—";
        if (Categories.Contains(kind)) return found.TryGetValue(r.Key, out var list) ? list.Contains(id) ? "Owned" : "Missing" : "—";
        return Counts(r, kind)?.TryGetValue(id, out var n) == true ? Number(n) : "—";
    }
    private void CheckStock(uint id)
    {
        stockItem = id;
        itemId = (int)id;
        requested = now;
        sync?.Search(new(id, now));
        tickAt = 0;
    }
    private void Compare(Canvas c, string page)
    {
        var collections = page == "Collections";
        var stock = page == "Inventory";
        var wallet = page == "Currencies";
        string subtitle = page switch
        {
            "Collections" => "Unlocked by at least one character. Open the native achievement log to refresh.",
            "Inventory" => "Bags, crystals, equipment and armoury. Select an item for a storage check.",
            "Currencies" => "Select a currency to show it on the dashboard. A dash means no reading.",
            _ => "Class and job levels by character. A dash means no recorded level."
        };
        Heading(c, page, subtitle, wallet ? 163 : 0);
        if (wallet && c.Button("mgp", "Show MGP", c.Width - 155, 10, 152, 42, color:settings.Currency == 0 ? Mint : Ink))
        { settings.Currency = 0; SaveSoon(); }
        float y = 107;
        if (collections)
        {
            float w = c.Width * .48f;
            if (Combo(c, 0, y, w, "##which", ref category, Categories)) stamp = "";
            if (c.Button("diff", differences ? "Differences only" : "All observed", w + 12, y, c.Width - w - 12, 38, color:differences ? Mint : Ink))
            { differences = !differences; results.Clear(); position = first = 0; }
            y += 51;
        }
        string kind = collections ? Categories[category] : page;
        if (stock)
        {
            c.Text("Item ID", 0, y + 18, 18, 74, Silver);
            c.Cursor(82, y); ImGui.SetNextItemWidth(Math.Max(65, c.Width - 267) * c.Scale);
            ImGui.InputInt("##item", ref itemId, 0, 0);
            if (c.Button("check", "Check storage", c.Width - 170, y, 170, 37) && itemId is > 0 and < 500000) CheckStock((uint)itemId);
            y += 52;
            if (stockItem > 0) y = Details(c, y);
        }
        c.Cursor(0, y); ImGui.SetNextItemWidth(c.Width * c.Scale);
        if (ImGui.InputTextWithHint("##find", "Search these characters' records", ref query, 80))
        { results.Clear(); position = first = 0; }
        Index(kind);
        y += 49;
        int columns = Math.Clamp((int)((c.Width - 170) / 150), 1, 4);
        column = Math.Clamp(column, 0, Math.Max(0, frame.Length - columns));
        int count = Math.Min(frame.Length, columns);
        float left = c.Width * (count > 2 ? .32f : .47f);
        float width = (c.Width - left - 8) / Math.Max(1, count);
        if (frame.Length > columns)
        {
            if (c.Button("back", "Earlier", 0, y, 100, 36)) column = Math.Max(0, column - columns);
            c.Text($"Characters {column + 1}–{column + count} of {frame.Length}", 106, y + 18, 17, c.Width - 212, Silver, align: .5f);
            if (c.Button("later", "Later", c.Width-100, y, 100, 36)) column = Math.Min(frame.Length - columns, column + columns);
            y += 48;
        }
        Pager(c, ref y, results.Count, PageSize);
        int visible = Math.Min(results.Count-first, PageSize);
        float height = 92 + Math.Max(visible,1)*48;
        var b = c.At(0,y,c.Width,height);
        b.Fill(0,0,b.Width,height,Panel,12,passive:true);
        b.Edge(0,0,b.Width,height);
        b.Text(kind,16,27,21,left-24,Ink,true);
        b.Text($"{results.Count} matches" + (position < ids.Length ? "   ·   Reading" : ""), 16, 58, 16, left-24, Silver);
        for(int i = 0; i < count; i++)
        {
            var r = frame[column+i];
            float x = left + width * i;
            b.Text(Name(r),x,27,18,width-4,r.Online(now) ? Mint : Silver,true,.5f);
            string summary = collections ? r.Data.Unlocked.TryGetValue(kind, out var set) ? $"{set.Owned.Length:N0} / {set.Total:N0}" : "Unknown"
                : page == "Jobs" ? Time(r.Data.Seen) : r.Data.Bags is { } bag ? Time(bag.At) : "Unknown";
            b.Text(summary,x,58,16,width-4,Muted,align:.5f);
        }
        if (visible == 0) b.Text("No matching records yet. Try Refresh on Plugins.", 16, 105, 18, b.Width-32, Silver);
        for(int n = 0; n < visible; n++)
        {
            var (id, name) = results[first + n];
            float mid = 102 + 48*n;
            b.Line(13,mid-24,b.Width-13,mid-24);
            b.Text(name,16,mid,19,left-24, wallet && settings.Currency == id ? Mint : Ink);
            for (int j = 0; j < count; j++)
            {
                var value = Figure(frame[column+j],kind,id,name);
                b.Text(value,left+j*width,mid,18,width-3,value is "—" or "Missing" ? Muted : Mint,align:.5f);
            }
            if ((wallet || stock) && b.Hit("stock"+id,5,mid-23,b.Width-10,46, (wallet ? "Display " : "Look up ") + name))
            {
                if (wallet) { settings.Currency = id; SaveSoon(); }
                else CheckStock(id);
            }
        }
        End(c,y + height);
    }
    private float Details(Canvas c, float y)
    {
        var lines = new List<(string Who,string Detail)>();
        foreach (var card in frame)
        {
            if(card.Data.Bags is {} bag && bag.Qualities?.GetValueOrDefault(stockItem) is {} local)
                lines.Add((Name(card),$"{local.Nq} NQ · {local.Hq} HQ · {local.Collectable} collectible · {Time(bag.At)}"));
            if (!card.Data.Storage.TryGetValue(stockItem, out var result))
            {
                lines.Add((Name(card), card.Online(now) && now < requested.AddSeconds(10) ? "Checking…" : "No Inventory reading")); continue;
            }
            if (result.Locations.Length == 0) lines.Add((Name(card), "No observed locations"));
            foreach (var loc in result.Locations)
            {
                var at = DateTimeOffset.FromUnixTimeSeconds(loc.ObservedUnix);
                string amount=loc.Quality is {} q?$"{q.Nq} NQ · {q.Hq} HQ · {q.Collectable} C":loc.Count.ToString("N0");
                lines.Add((Name(card), $"{amount} · {(Masked?"Storage":loc.Location)} · {Time(at)}{(loc.Cached?" cached":"")}"));
            }
        }
        float h = 116 + lines.Count * 34;
        var box = Card(c, y, h, Label("Item", stockItem), Icon.Bag, 100);
        if (box.Button("hide", "Close", c.Width-99, 12, 84, 36)) stockItem = 0;
        box.Text("Last observed by Sentinel Inventory. Recheck storage in game.", 16, 84, 17, c.Width-32, Muted);
        int i = 0;
        foreach (var (name, detail) in lines)
        {
            box.Text(name, 17, 119+i*34, 18, c.Width*.3f-20);
            box.Hit("sr"+i,0,104+i*34,box.Width,32,detail);
            box.Text(detail, c.Width*.3f, 119+i*34, 18, c.Width*.7f-16, Silver, align:1); i++;
        }
        return y+h+16;
    }
}
