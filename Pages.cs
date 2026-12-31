using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelRoster;

internal sealed partial class Feature
{
    public ObsidianPage[] Pages { get; } =
    [
        new(0, "Dashboard", Icon.Grid), new(1, "Wealth", Icon.History), new(2, "Currencies", Icon.Layers),
        new(3, "Inventory", Icon.Bag), new(4, "Jobs", Icon.Shield), new(5, "Collections", Icon.Book),
        new(6, "Ventures", Icon.Clock), new(7, "Resets", Icon.Calendar), new(8, "Goals", Icon.Target),
        new(9, "Characters", Icon.Star, true), new(10, "Tracker", Icon.Tune), new(11, "Plugins", Icon.Plug),new(12,"Client alerts",Icon.Clock)
    ];
    private static readonly string[] FilterNames = ["All characters", "Online", "Offline", "Favorites", "On tracker"];
    private static readonly string[] Ranges = ["Today", "This week", "This month"];
    private static readonly string[] Categories = ["Mounts", "Minions", "Accessories", "Achievements"];
    private static readonly string[] Focus = ["Job and activity", "World and area", "Gil and currency", "Gear and bags", "Ventures", "Daily and weekly"];
    private int filter, range, category, first, lastPage = -1;
    private string filterText = "", editing = "", nickname = "", group = "", task = "";
    private int order;
    private bool favorite, pin, confirm;
    private CardState? original;
    private string adding = "";
    private CardState[] frame = [];
    private DateTimeOffset now;
    private readonly Dictionary<(string, uint), string> labels = [];
    private string Label(string kind, uint id)
    {
        if (labels.TryGetValue((kind, id), out var name)) return name;
        try { name = Lookup?.Invoke(kind, id); } catch { name = null; }
        return labels[(kind, id)] = string.IsNullOrWhiteSpace(name) ? $"#{id}" : name;
    }
    internal static string Alias(CardState card, bool privacy) => privacy
        ? $"Character {Convert.ToUInt32(card.Key[..6], 16) % 100000:00000}"
        : string.IsNullOrWhiteSpace(card.Note.Nickname) ? card.Data.Name : card.Note.Nickname;
    private string Name(CardState card) => Alias(card, Masked);
    private static string Time(DateTimeOffset at) => at.LocalDateTime.ToString("MMM d, HH:mm");
    private static string Report(CardState card, string provider, string fallback = "No reading") =>
        card.Data.Reports.GetValueOrDefault("Sentinel" + provider, fallback);
    private static string Number(long? value) => value?.ToString("N0") ?? "—";
    private string WalletName => settings.Currency == 0 ? "MGP" : Label("Item", settings.Currency);
    private string Wallet(UpdateData data) => settings.Currency == 0 ? Number(data.Mgp)
        : data.Bags != null && data.Bags.Currencies.TryGetValue(settings.Currency, out var n) ? Number(n) : "—";
    private static string Capacity(UpdateData data) => data.Bags is { } b ? $"{b.Free}/{b.Capacity} free" : "Bags —";
    private static string Condition(UpdateData data) => data.Condition is { } n ? $"Gear {n}%" : "Gear —";
    private static string Cycle(Deadline? d, DateTimeOffset now) => d?.Display(now) ?? "Unconfirmed";
    private static string Ventures(UpdateData d, DateTimeOffset now)
    {
        if (d.Ventures == null) return "Open a bell";
        int active = d.Ventures.Count(x => x.Mission > 0);
        int ready = d.Ventures.Count(x => x.Mission > 0 && x.Finish > 0 && x.Finish <= now.ToUnixTimeSeconds());
        return ready > 0 ? $"{ready} due" : $"{active}/{d.Ventures.Length} assigned";
    }

    public void Draw(int page, Canvas c)
    {
        RefreshMask();
        if (lastPage != page)
        {
            lastPage = page;
            first = column = 0; confirm = false;
            if (page != 9) CancelEdit();
        }
        frame = Cards;
        now = Clock();
        string issue = sync?.Warning is { Length: > 0 } warning ? warning :
            sync?.Conflict == true ? "Registration paused. A record was removed or belongs to another active client." :
            failed ? "Current character data unavailable. Retrying automatically." : "";
        if(issue.Length==0)issue=liveHint;
        if (issue.Length > 0)
        {
            c.Text(issue, 5, 20, 19, c.Width - 12, Gold);
            c = c.At(0, 43, c.Width, c.Height - 43);
        }
        ImGui.PushID(page);
        try
        {
            switch (page)
            {
                case 0: Dashboard(c); break;
                case 1: Wealth(c); break;
                case 2: Compare(c, "Currencies"); break;
                case 3: Compare(c, "Inventory"); break;
                case 4: Compare(c, "Jobs"); break;
                case 5: Compare(c, "Collections"); break;
                case 6: VenturesPage(c); break;
                case 7: Resets(c); break;
                case 8: Goals(c); break;
                case 9: Manage(c); break;
                case 10: Tracker(c); break;
                case 12: Alerts(c);break;
                case 11: Companions(c); break;
            }
        }
        finally { ImGui.PopID(); }
    }
    private static void End(Canvas c, float y) => c.At(0, 0, c.Width, y + 12).Finish();
    private static void Heading(Canvas c, string title, string subtitle, float reserve = 0)
    {
        c.Text(title, 4, 31, 34, c.Width - reserve - 8, Ink, true);
        c.Text(subtitle, 5, 75, 19, c.Width - 10, Silver);
    }
    private static Canvas Card(Canvas c, float y, float h, string title, Icon icon, float reserve = 0)
    {
        var b = c.At(0, y, c.Width, h);
        b.Card(title, icon, reserve: reserve);
        return b;
    }
    private static void Metric(Canvas c, float y, int i, string label, string value, uint tint = Mint)
    {
        float w = (c.Width - 24) / 3, x = i * (w + 12);
        c.Fill(x, y, w, 96, Panel, 12, passive: true);
        c.Edge(x, y, w, 96, Rule, 12);
        c.Text(label, x + 16, y + 26, 18, w - 32, Silver);
        c.Text(value, x + 16, y + 64, 28, w - 32, tint, true);
    }
    private static void Field(Canvas c, float y, string title, Action editor)
    {
        float at = Math.Min(250, c.Width * .37f);
        c.Text(title, 17, y + 21, 19, at - 25, Silver);
        c.Cursor(at, y + Math.Max(1, (42 - ImGui.GetFrameHeight() / c.Scale) / 2));
        ImGui.SetNextItemWidth((c.Width - at - 17) * c.Scale);
        ImGui.PushID(title);
        try { editor(); } finally { ImGui.PopID(); }
    }
    private static bool Toggle(Canvas c, float y, string label, bool value)
    {
        c.Text(label, 18, y, 20, c.Width - 101);
        c.Toggle(c.Width - 68, y, value);
        return c.Hit(label, 13, y - 20, c.Width - 28, 40);
    }
    private static bool Combo(Canvas c, float x, float y, float w, string id, ref int index, string[] values)
    {
        c.Cursor(x, y); ImGui.SetNextItemWidth(w * c.Scale);
        return ImGui.Combo(id, ref index, values, values.Length);
    }
    private static void Pair(Canvas c, float y, string left, string right, uint tint = Ink)
    {
        c.Text(left, 18, y, 19, c.Width * .53f - 24, Silver);
        c.Text(right, c.Width * .53f, y, 19, c.Width * .47f - 18, tint, align: 1);
    }
    private void Pager(Canvas c, ref float y, int count, int size)
    {
        first = Math.Clamp(first, 0, Math.Max(0, (count - 1) / size * size));
        if (count <= size) return;
        if (first > 0 && c.Button("prev", "Previous", 0, y, 105, 38)) first -= size;
        c.Text($"{first+1}–{Math.Min(count, first + size)} of {count}", 108, y+19, 18, c.Width-216, Silver, align:.5f);
        if (first + size < count && c.Button("next", "Next", c.Width - 105, y, 105, 38)) first += size;
        y += 50;
    }
    private void Privacy(bool value)
    {
        if(hubMasked)return;
        settings.Private = value;
        tickAt = 0;
        filterText = ""; adding = task = ""; CancelEdit();
        SaveSoon();
    }
    private void Open(int id) { settings.Page = id; SaveSoon(); }
    private CardState[] Filter(Canvas c, float y)
    {
        float w = Math.Min(222, c.Width * .4f);
        if (Combo(c, 0, y, w, "##filter", ref filter, FilterNames)) first = 0;
        c.Cursor(w + 12, y);
        ImGui.SetNextItemWidth((c.Width - w - 12) * c.Scale);
        if (ImGui.InputTextWithHint("##search", Masked ? "Search job or area" : "Search name, job, group or world", ref filterText, 70)) first = 0;
        return frame.Where(r => filter switch { 1 => r.Online(now), 2 => !r.Online(now), 3 => r.Note.Favorite, 4 => r.Note.Pin, _ => true })
            .Where(r => string.IsNullOrWhiteSpace(filterText) ||
                $"{Name(r)} {r.Data.Job} {r.Data.Area} {(Masked ? "" : r.Note.Group + " " + r.Data.Name + " " + r.Data.World + " " + r.Data.Home)}"
                    .Contains(filterText.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    private static string Total(CardState[] list) => list.Any(r => r.Data.Gil.HasValue) ? Number(list.Sum(r => (long?)r.Data.Gil ?? 0)) : "—";
    private void Dashboard(Canvas c)
    {
        var tool = Math.Min(c.Width * .27f, 156);
        Heading(c, "Roster", Masked ? "Privacy mode   ·   Names and worlds hidden on this screen" :
            "This computer   ·   Offline cards show the last observation", 2 * tool + 20);
        if (c.Button("privacy", Masked ? "Reveal" : "Privacy", c.Width - 2 * tool - 12, 9, tool, 43, Icon.Shield,
            Masked ? Mint : Ink)) Privacy(!Masked);
        if (c.Button("tracker", settings.Overlay ? "Hide tracker" : "Tracker", c.Width - tool, 9, tool, 43, Icon.Layers))
        { settings.Overlay = !settings.Overlay; SaveSoon(); }
        Metric(c, 103, 0, "Online", $"{frame.Count(x => x.Online(now))} / {frame.Length}");
        Metric(c, 103, 1, "Observed gil", Total(frame), Gold);
        Metric(c, 103, 2, "Ventures due", frame.Any(r => r.Data.Ventures != null)
            ? frame.Sum(r => r.Data.Ventures?.Count(v => v.Mission != 0 && v.Finish > 0 && v.Finish <= now.ToUnixTimeSeconds()) ?? 0).ToString() : "—");
        var rows = Filter(c, 216);
        float y = 271;
        if (rows.Length == 0)
        {
            var blank = Card(c, y, 157, frame.Length > 0 ? "No matches" : "Your characters", Icon.Grid);
            blank.Text(frame.Length > 0 ? "Change the filter or clear the search." : "Log in on a character to register it here.", 20, 90, 21, c.Width - 40);
            blank.Text("Enable Roster in each game client under the same Windows user.", 20, 124, 18, c.Width - 40, Silver);
            End(c, y + 157); return;
        }
        int columns = c.Width >= 880 ? 2 : 1;
        float width = (c.Width - (columns - 1) * 16) / columns;
        Pager(c, ref y, rows.Length, 8);
        int n = Math.Min(8, rows.Length - first);
        int stride=337+26*System.Numerics.BitOperations.PopCount((uint)settings.Fields)+(settings.AllowFocus?40:0);
        for (int i = 0; i < n; i++)
        {
            var r = rows[first+i]; var d = r.Data;
            bool online = r.Online(now);
            uint accent = online ? Mint : Muted;
            var b = c.At((i % columns) * (width + 16), y + (i / columns) * stride, width, stride-15);
            b.Card(Name(r), r.Note.Favorite ? Icon.Star : Icon.Shield, reserve: 120);
            b.Pill(online ? "Online" : "Offline", width - 125, 13, 109, 34, accent, true);
            if (b.Hit("edit" + r.Key, 1, 1, width - 2, 58, "Manage character")) BeginEdit(r);
            b.Text(d.Job, 18, 88, 21, width * .52f - 21, accent, true);
            b.Text(d.Activity, width * .52f, 88, 19, width * .48f - 18, Ink, align:1);
            b.Text(Masked ? d.Area : $"{d.Area}   ·   {d.World} / {d.Center}", 18, 118, 18, width - 36, Silver);
            Pair(b, 149, Number(d.Gil) + " gil", $"{WalletName}  {Wallet(d)}", Gold);
            Pair(b, 179, Condition(d), Capacity(d), d.Condition < 25 ? Gold : Ink);
            Pair(b, 209, "Daily  " + Cycle(d.Daily, now), "Weekly  " + Cycle(d.Weekly, now));
            Pair(b, 239, "Ventures", Ventures(d, now));
            b.Line(17, 259, width - 17, 259);
            string active = Masked ? "" : d.Reports.GetValueOrDefault("SentinelWorkshop") ?? d.Reports.GetValueOrDefault("SentinelExchange") ?? "";
            b.Text(active.Length != 0 ? active : Masked ? "Private" : "Home  " + d.Home +
                (r.Note.Group.Length == 0 ? "" : "   ·   " + r.Note.Group), 18, 282, 17, width - 36, Silver);
            More(b,r,Recent(r,now));
            b.Text((Recent(r,now) ? "Updated  " : "Last seen  ") + Time(d.Seen), 18, 305, 16, width - 36, Muted);
        }
        End(c, y + ((n+columns-1) / columns) * stride);
    }
    private void Wealth(Canvas c)
    {
        Heading(c, "Wealth", "Observed changes in carried gil   ·   UTC days, Monday weeks", 182);
        Combo(c, c.Width - 176, 14, 170, "##period", ref range, Ranges);
        var changes = frame.Select(r => r.Earnings(now, range)).ToArray();
        Metric(c, 104, 0, "Observed gil", Total(frame), Gold);
        Metric(c, 104, 1, "Gained", Number(changes.Sum(x => x.Gained)));
        Metric(c, 104, 2, "Spent", Number(changes.Sum(x => x.Spent)), Silver);
        float y = 216;
        Pager(c, ref y, frame.Length, 10);
        int n = Math.Min(10, frame.Length - first);
        var b = Card(c, y, 111 + n * 68, "Balances", Icon.Bag);
        for (int i = 0; i < n; i++)
        {
            var row = frame[first+i]; var delta = changes[first+i]; float top = 84 + i * 68;
            Pair(b, top, Name(row), $"{Number(row.Data.Gil)} gil", Gold);
            b.Text($"+{delta.Gained:N0}    /    −{delta.Spent:N0}    ·    Net {delta.Net:+#,0;-#,0;0}", 17, top+27, 18, b.Width-34, delta.Net >= 0 ? Mint : Silver);
            if (i+1<n) b.Line(17, top+46, b.Width - 17, top+46);
        }
        b.Text("Transfers affect these changes. Gaps and initial balances do not count as earnings.", 17, b.Height - 22, 17, b.Width - 34, Muted);
        End(c, y + b.Height);
    }
}
