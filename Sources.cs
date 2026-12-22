using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using Native = FFXIVClientStructs.FFXIV.Client.Game.UI;
using Item = Lumina.Excel.Sheets.Item;
using ClassJob = Lumina.Excel.Sheets.ClassJob;

namespace SentinelRoster;

// Framework-thread sampling only. The peer summaries are passive and never initiate an action.
internal sealed partial class Sources(IDalamudPluginInterface pi, IDataManager data, IClientState client,
    IPlayerState player, IObjectTable objects, ICondition condition, IUnlockState unlocks, IGameInventory inventory,IDutyState dutyState) : IDisposable
{
    private readonly IDalamudPluginInterface api=pi;
    internal static readonly string[] Peers = ["SentinelInventory", "SentinelReset", "SentinelGoals", "SentinelWorkshop", "SentinelExchange"];
    private static readonly InventoryType[] ExtraBags = [InventoryType.Crystals, InventoryType.EquippedItems,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead,
        InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets,
        InventoryType.ArmoryEar, InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings];
    private static readonly byte[] Recognized = [1,2,3,4,5,6,7,8,9,15,17];
    private byte[]? roulettes;
    private DateTimeOffset dailyBoundary, weeklyBoundary;
    private readonly HashSet<byte> suspended = [], completed = [];
    private int? lastWeekly;
    private bool staleWeekly;
    private bool dirty = true, rescan = true;
    private int? conditionValue;
    private Bags? bags;
    private long scanNext;
    private IEnumerator<int>? scan;
    private readonly Dictionary<string, Unlocks> collected = [];
    private Dictionary<string, int>? levels;
    private long levelsAt;
    private Query? handled;
    private readonly Dictionary<uint, StockRead> storage = [];
    private bool providersDirty = true;
    internal Dictionary<string, bool>? Plugins { get; private set; }

    public void Subscribe()
    {
        listener=SentinelCore.UI.SentinelSignals.Listen(pi,Receive);
        inventory.InventoryChangedRaw += Changed;
        unlocks.Unlock += NewUnlock;
        pi.ActivePluginsChanged += RefreshPlugins;
    }
    public void Dispose()
    {
        listener?.Dispose();
        inventory.InventoryChangedRaw -= Changed;
        unlocks.Unlock -= NewUnlock;
        pi.ActivePluginsChanged -= RefreshPlugins;
        scan?.Dispose();
    }
    private void RefreshPlugins(IActivePluginsChangedEventArgs _) => providersDirty = true;
    private void NewUnlock(Lumina.Excel.RowRef _) => rescan = true;
    private void Changed(IReadOnlyCollection<InventoryEventArgs> _) => dirty = true;
    public void Clear()
    {
        dirty = rescan = true;
        scan?.Dispose();
        scan = null;
        collected.Clear();
        storage.Clear(); handled = null;
        bags = null; levels = null; conditionValue = null;
        dailyBoundary = weeklyBoundary = default;
        suspended.Clear(); completed.Clear();
        lastWeekly = null; staleWeekly = false;
        levelsAt = 0; done=errors=crafts=0; perOrder=0;
    }
    public void Refresh() { dirty = rescan = providersDirty = true; levelsAt = 0; }
    internal ulong Character => client.IsLoggedIn && player.IsLoaded ? player.ContentId : 0;
    internal bool Ready => objects.LocalPlayer != null &&
        !condition[ConditionFlag.BetweenAreas] && !condition[ConditionFlag.BetweenAreas51];

    internal bool NeedSlice(long ms) => rescan || scan != null || ms >= scanNext;
    internal void Slice(long ms)
    {
        if (client.IsPvP || condition[ConditionFlag.InCombat]) return;
        if (scan == null)
        {
            if (!rescan && ms < scanNext) return;
            rescan = false;
            scan = Progress().GetEnumerator();
        }
        try
        {
            // Fixed slice, with a short time budget even on first Excel access.
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < 24; i++)
            {
                if (!scan.MoveNext()) { FinishScan(ms); return; }
                if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds > .3) return;
            }
        }
        catch { FinishScan(ms); }
    }

    private void FinishScan(long ms)
    {
        scan?.Dispose(); scan = null; scanNext = ms + 180000;
    }
    private IEnumerable<int> Progress()
    {
        var ids = new List<uint>();
        int total = 0;
        foreach (var m in data.GetExcelSheet<Mount>())
        {
            if (m.RowId > 0 && m.Icon != 0 && m.ModelChara.RowId != 0 && m.Order >= 0)
            { total++; if (unlocks.IsMountUnlocked(m)) ids.Add(m.RowId); }
            yield return 0;
        }
        Finish("Mounts");
        foreach (var m in data.GetExcelSheet<Companion>())
        {
            if (m.RowId > 0 && m.Icon != 0 && m.Model.RowId != 0 && m.Order != ushort.MaxValue)
            { total++; if (unlocks.IsCompanionUnlocked(m)) ids.Add(m.RowId); }
            yield return 0;
        }
        Finish("Minions");
        foreach (var o in data.GetExcelSheet<Ornament>())
        {
            if (o.RowId is > 0 and not (22 or 25 or 26 or 32) && o.Icon > 0 && o.Model > 0 && o.Order >= 0)
            { total++; if (unlocks.IsOrnamentUnlocked(o)) ids.Add(o.RowId); }
            yield return 0;
        }
        Finish("Accessories");
        if (unlocks.IsAchievementListLoaded)
        {
            foreach (var a in data.GetExcelSheet<Achievement>())
            {
                if (a.RowId > 0 && a.AchievementCategory.RowId > 0)
                { total++; if (unlocks.IsAchievementComplete(a)) ids.Add(a.RowId); }
                yield return 0;
            }
            if (unlocks.IsAchievementListLoaded) Finish("Achievements");
        }
        void Finish(string category)
        {
            if (total > 0) collected[category] = new(DateTimeOffset.UtcNow, ids.ToArray(), total);
            ids.Clear(); total = 0;
        }
    }

    internal string? Label(string kind, uint id) => kind switch
    {
        "Mounts" => data.GetExcelSheet<Mount>().GetRowOrDefault(id)?.Singular.ExtractText(),
        "Minions" => data.GetExcelSheet<Companion>().GetRowOrDefault(id)?.Singular.ExtractText(),
        "Accessories" => data.GetExcelSheet<Ornament>().GetRowOrDefault(id)?.Singular.ExtractText(),
        "Achievements" => data.GetExcelSheet<Achievement>().GetRowOrDefault(id)?.Name.ExtractText(),
        _ => data.GetExcelSheet<Item>().GetRowOrDefault(id)?.Name.ExtractText()
    };

    private unsafe Bags? CopyBags(InventoryManager* manager, DateTimeOffset now)
    {
        var items = new Dictionary<uint, int>();
        var qualities=new Dictionary<uint,StockPair>();
        int capacity = 0, free = 0;
        int? durability = null;
        var sheet = data.GetExcelSheet<Item>();
        for (int i = 0; i < 4 + ExtraBags.Length; i++)
        {
            var type = i < 4 ? (InventoryType)((int)InventoryType.Inventory1 + i) : ExtraBags[i - 4];
            var bag = manager->GetInventoryContainer(type);
            if (bag == null || !bag->IsLoaded || bag->Items == null || bag->Type != type || bag->Size is <= 0 or > 256)
            {
                if (i < 4) return null;
                continue;
            }
            if (i < 4) { if (bag->Size != 35) return null; capacity += 35; }
            for (int k = 0; k < bag->Size; k++)
            {
                var slot = bag->Items[k];
                if (slot.IsSymbolic) continue;
                if (slot.ItemId == 0) { if (i < 4) free++; continue; }
                if (slot.ItemId >= 2000000 || slot.Quantity <= 0) continue;
                var item = slot.ItemId switch { >= 1000000 => slot.ItemId - 1000000, >= 500000 => slot.ItemId - 500000, _ => slot.ItemId };
                if (type == InventoryType.EquippedItems && sheet.GetRowOrDefault(item) is { } gear && gear.ClassJobRepair.RowId != 0)
                    durability = Math.Min(durability ?? 100, slot.Condition == 0 ? 0 : Math.Clamp(slot.Condition / 300, 1, 100));
                var prev=qualities.GetValueOrDefault(item)??new StockPair(0,0,0);
                bool collect=slot.Flags.HasFlag(InventoryItem.ItemFlags.Collectable)||slot.ItemId is >=500000 and <1000000;
                bool high=slot.Flags.HasFlag(InventoryItem.ItemFlags.HighQuality)||slot.ItemId>=1000000;
                qualities[item]=collect?prev with{Collectable=prev.Collectable+slot.Quantity}:
                    high?prev with{Hq=prev.Hq+slot.Quantity}:prev with{Nq=prev.Nq+slot.Quantity};
                items[item] = items.GetValueOrDefault(item) + slot.Quantity;
            }
        }
        var currencies = new Dictionary<uint, int>();
        var wallet = manager->GetInventoryContainer(InventoryType.Currency);
        if (wallet != null && wallet->IsLoaded && wallet->Type == InventoryType.Currency && wallet->Items != null && wallet->Size is > 0 and < 1024)
            for (int i = 0; i < wallet->Size; i++)
            {
                var slot = wallet->Items[i];
                if (slot.ItemId is > 0 and < 500000 && !slot.IsSymbolic && slot.Quantity >= 0)
                    currencies[slot.ItemId] = slot.Quantity;
            }
        conditionValue = durability;
        return new(now, capacity, free, items, currencies,qualities);
    }

    private static unsafe Venture[]? Retainers()
    {
        var roster = RetainerManager.Instance();
        if (roster == null || !roster->IsReady) return null;
        var ventures = new List<Venture>();
        for (int i = 0; i < roster->Retainers.Length; ++i)
        {
            ref var r = ref roster->Retainers[i];
            if (!r.Available || r.RetainerId == 0) continue;
            ventures.Add(new(i + 1, r.Level, r.VentureId, r.VentureComplete));
        }
        return [.. ventures];
    }

    private unsafe Deadline? Daily(DateTimeOffset now)
    {
        var next = Deadline.Next(now, false);
        if (dailyBoundary != default && dailyBoundary != next)
        {
            suspended.UnionWith(completed);
            completed.Clear();
        }
        dailyBoundary = next;
        if (next - now > TimeSpan.FromDays(1) - TimeSpan.FromSeconds(30)) return null;
        var state = Native.InstanceContent.Instance();
        if (state == null) return null;
        roulettes ??= data.GetExcelSheet<ContentRoulette>().Where(r => r.IsInDutyFinder && r.CompletionArrayIndex >= 0)
            .GroupBy(r => r.CompletionArrayIndex).Where(g => g.Count() == 1).Select(g => g.First().RowId)
            .Where(r => r <= byte.MaxValue && Recognized.Contains((byte)r)).Select(r => (byte)r).ToArray();
        foreach (byte id in roulettes)
        {
            if (!state->IsRouletteComplete(id)) { suspended.Remove(id); completed.Remove(id); }
            else if (!suspended.Contains(id)) completed.Add(id);
        }
        return roulettes.Length == 0 || suspended.Count != 0 ? null : new($"{completed.Count}/{roulettes.Length}", next);
    }
    private unsafe Deadline? Weekly(InventoryManager* manager, DateTimeOffset now)
    {
        var next = Deadline.Next(now, true);
        if (weeklyBoundary != default && weeklyBoundary != next && lastWeekly > 0) staleWeekly = true;
        weeklyBoundary = next;
        if (next - now > TimeSpan.FromDays(7) - TimeSpan.FromSeconds(30)) return null;
        int earned = manager->GetWeeklyAcquiredTomestoneCount();
        int cap = InventoryManager.GetLimitedTomestoneWeeklyLimit();
        if (cap <= 0 || earned < 0 || earned > cap) return null;
        if (staleWeekly && earned >= lastWeekly) return null;
        staleWeekly = false; lastWeekly = earned;
        return new($"{earned}/{cap}", next);
    }
    private Dictionary<string, string> Summaries()
    {
        if (providersDirty)
        {
            providersDirty = false;
            try { Plugins = pi.InstalledPlugins.Where(p => Peers.Contains(p.InternalName))
                .GroupBy(p => p.InternalName).ToDictionary(g => g.Key, g => g.Any(p => p.IsLoaded)); }
            catch { Plugins = null; providersDirty = true; }
        }
        var result = new Dictionary<string, string>();
        foreach (string id in Peers)
        {
            if (Plugins?.GetValueOrDefault(id) != true) continue;
            try
            {
                var gate = pi.GetIpcSubscriber<string>($"Sentinel.{id}.Summary.v1");
                if (gate.HasFunction && gate.InvokeFunc() is { Length: > 0 and <= 256 } message && !message.Contains("Waiting for character"))
                    result[id] = string.Join("   ·   ", message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            catch { /* Optional provider unloaded mid-read. */ }
        }
        return result;
    }
    private string[]? Unfinished()
    {
        if (Plugins?.GetValueOrDefault("SentinelGoals") != true) return null;
        try
        {
            var gate = pi.GetIpcSubscriber<string>("Sentinel.SentinelGoals.Roster.v1");
            if (!gate.HasFunction || gate.InvokeFunc() is not { Length: > 0 and <= 16384 } message) return null;
            var list = System.Text.Json.JsonSerializer.Deserialize<string[]>(message);
            return list is { Length: <= 32 } && list.All(x => x is { Length: > 0 and <= 150 } && !x.Any(char.IsControl)) ? list : null;
        }
        catch { return null; }
    }
    private void Answer(Query? q, DateTimeOffset now)
    {
        if (q == null || q.Item is 0 or >= 500000 || q == handled || now < q.At || now > q.At.AddSeconds(45)) return;
        try
        {
            if(ReadStock(q,now))return;
            var gate = pi.GetIpcSubscriber<uint,string>("Sentinel.SentinelInventory.Stock.v1");
            if (!gate.HasFunction || gate.InvokeFunc(q.Item) is not { Length: > 0 and <= 65536 } text) return;
            var rows = System.Text.Json.JsonSerializer.Deserialize<StockRow[]>(text);
            if (rows == null || rows.Length > 256 ||
                rows.Any(x => x.Location is not { Length: > 0 and <= 100 } || x.Location.Any(char.IsControl) ||
                    x.Count < 0 || x.ObservedUnix <= 0 || x.ObservedUnix > now.ToUnixTimeSeconds() + 5)) return;
            storage.Clear();
            storage[q.Item] = new(now, rows);
            handled = q;
        }
        catch { /* Optional provider may become unavailable at any time. */ }
    }
    internal unsafe UpdateData? Read(DateTimeOffset now, Query? query)
    {
        if (objects.LocalPlayer is not { } local || !Ready) return null;
        var zone = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(client.TerritoryType);
        var current = data.GetExcelSheet<World>().GetRowOrDefault(player.CurrentWorld.RowId);
        var home = data.GetExcelSheet<World>().GetRowOrDefault(player.HomeWorld.RowId);
        var role = data.GetExcelSheet<ClassJob>().GetRowOrDefault(player.ClassJob.RowId);
        var activity = client.IsPvP?"PvP": condition[ConditionFlag.InCombat] ? "Combat" :
            condition[ConditionFlag.Crafting] ? "Crafting" : condition[ConditionFlag.Fishing] ? "Fishing" :
            condition[ConditionFlag.Gathering] ? "Gathering" : condition[ConditionFlag.BoundByDuty] ||
            condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95] ? "In duty" : "Exploring";
        if (Environment.TickCount64 >= levelsAt)
        {
            var jobs = new Dictionary<string, int>();
            foreach (var job in data.GetExcelSheet<ClassJob>())
                if (job.RowId > 0 && job.ExpArrayIndex >= 0 && !job.Abbreviation.IsEmpty)
                {
                    int level = player.GetClassJobLevel(job);
                    if (level > 0) jobs[job.Abbreviation.ExtractText()] = level;
                }
            levels = jobs;
            levelsAt = Environment.TickCount64 + 45000;
        }
        uint? gil = null;
        int? mgp = null;
        Deadline? daily = null, weekly = null;
        Venture[]? ventures = null;
        var manager = InventoryManager.Instance();
        if (manager != null)
        {
            if (dirty || bags == null || now - bags.At > TimeSpan.FromSeconds(60))
            {
                bags = CopyBags(manager, now);
                dirty = bags == null;
            }
            if (bags != null) { gil = manager->GetGil(); mgp = (int)manager->GetGoldSaucerCoin(); }
            try { weekly = Weekly(manager, now); } catch { }
        }
        try { daily = Daily(now); } catch { }
        try { ventures = Retainers(); } catch { }
        Answer(query, now);
        int hp=local.MaxHp==0?-1:(int)(local.CurrentHp*100L/local.MaxHp);
        int food=0;
        try{foreach(var st in local.StatusList)if(st.StatusId==48)food=(int)Math.Ceiling(st.RemainingTime);}catch{food=-1;}
        string duty="";
        try{if(dutyState.ContentFinderCondition.RowId!=0)duty=dutyState.ContentFinderCondition.ValueNullable?.Name.ExtractText()??"";}catch{}
        var live=ReadActivity(hp,food,duty);
        return new()
        {
            Live=live, Seen = now, Name = local.Name.TextValue, Home = home?.Name.ExtractText() ?? "—",
            World = current?.Name.ExtractText() ?? "—", Center = current?.DataCenter.ValueNullable?.Name.ExtractText() ?? "—",
            Area = zone?.PlaceName.ValueNullable?.Name.ExtractText() ?? "—", Activity = activity,
            Job = $"{role?.Abbreviation.ExtractText() ?? "—"}  Lv. {player.Level}", Gil = gil, Mgp = mgp,
            Condition = conditionValue, Jobs = levels, Bags = bags, Daily = daily, Weekly = weekly,
            Ventures = ventures, VenturesAt = ventures == null ? null : now,
            Reports = Summaries(), Unfinished = Unfinished(), Unlocked = new(collected), Storage = new(storage)
        };
    }
}
