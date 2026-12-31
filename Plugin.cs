using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;

namespace SentinelRoster;

public sealed class Settings : SentinelPreferences
{
    public bool AllowFocus {get;set;}
    public bool ShareComparisons {get;set;}
    public bool ShareMovement {get;set;}
    public int Fields {get;set;}=31;
    public int Notifications {get;set;}
    public int BoardVersion {get;set;}
    public bool Private { get; set; }
    public bool Overlay { get; set; }
    public bool Locked { get; set; }
    public bool Mini { get; set; }
    public float? OverlayOpacity { get; set; }
    public float X { get; set; } = 56;
    public float Y { get; set; } = 140;
    public float OverlayWidth { get; set; } = 450;
    public float OverlayHeight { get; set; } = 318;
    public int Focus { get; set; }
    public uint Currency { get; set; }
    public bool OnlineOnly { get; set; }
}

public sealed class Plugin : IDalamudPlugin
{
    private readonly Feature feature;
    private readonly SentinelHost host;
    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework, IClientState client,
        IPlayerState player, IDataManager data, IObjectTable objects, ICondition condition, IUnlockState unlocks, IGameInventory inventory,IDutyState dutyState,INotificationManager manager)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root)) throw new IOException("Local application data unavailable.");
        var sync = new LocalSync(Path.Combine(root, "Sentinel", "Roster", "v1"));
        try
        {
            var source = new Sources(pi, data, client, player, objects, condition, unlocks, inventory,dutyState);
            feature = new Feature(sync.Options, sync, source, framework, client);
        }
        catch { sync.Dispose(); throw; }
        try
        {
            host = new SentinelHost(pi, commands, "SentinelRoster", "Sentinel Roster", "/sroster", sync.Options,
                feature.SaveSoon, feature.Pages, feature.Draw, feature.ExtraDraw, feature.Command, feature.Summary);
            feature.Fonts = host.Fonts;
            feature.Attach(pi,manager,host.Reveal);
        }
        catch { feature.Dispose(); throw; }
    }
    public void Dispose() { try { host.Dispose(); } finally { feature.Dispose(); } }
}

internal sealed partial class Feature : IDisposable
{
    internal readonly Settings settings;
    private readonly LocalSync? sync;
    private readonly Sources? source;
    private readonly IFramework? framework;
    private readonly IClientState? client;
    private Session? session;
    private ulong character;
    private long saveAt, tickAt;
    private bool failed, disposed;
    private volatile string summary = "Waiting for characters";
    internal ObsidianFonts? Fonts { get; set; }
    internal Func<DateTimeOffset> Clock = () => DateTimeOffset.UtcNow;
    internal CardState[] Preview = [];
    internal Func<string, uint, string?>? Lookup;
    private CardState[] Cards => sync?.Cards ?? Preview;

    internal Feature(Settings options, LocalSync? sync = null, Sources? source = null,
        IFramework? framework = null, IClientState? client = null)
    {
        settings = options;
        if(settings.BoardVersion==0&&settings.Page==12)settings.Page=13;
        settings.BoardVersion=1;
        settings.Fields&=63;
        settings.Notifications&=255;
        this.sync = sync;
        this.source = source;
        this.framework = framework;
        this.client = client;
        if (source != null) { source.Subscribe(); Lookup = source.Label; }
        if (client != null) client.Logout += Logout;
        if (framework != null) framework.Update += Update;
    }

    internal void SelectCharacter(ulong id)
    {
        if (id == character) return;
        if (session != null) sync?.End(session);
        alerts.Clear();
        character = id;
        session = id == 0 ? null : Session.Start(id, Clock());
        source?.Clear();
        tickAt = 0;
    }
    private void Logout(int type, int code) => SelectCharacter(0);
    private void Update(IFramework framework)
    {
        if (disposed || source == null || sync == null) return;
        long ms = Environment.TickCount64;
        if (ms >= tickAt)
        {
            var now = Clock();
            UpdateData? sample = null;
            try
            {
                SelectCharacter(source.Character);
                if (session != null && source.Ready)
                {
                    sample = source.Read(now, sync.Request);
                    if(sample?.Live is {} live && settings.ShareMovement && pi!=null && !Withheld)
                        sample=sample with {Live=live with {Movement=Motion.Read(pi)}};
                    if (source.Character != character) { SelectCharacter(0); sample = null; }
                }
                failed = false;
            }
            catch { failed = true; }
            tickAt = ms + 4000;
            sync.Poll(session, sample, failed ? null : now);
            var cards = Cards;
            CheckAlerts(cards,now);
            summary = $"{cards.Count(x => x.Online(now))} online  ·  {cards.Length} characters\n{Total(cards)} observed gil";
        }
        if (character != 0 && source.NeedSlice(ms) && source.Character == character && source.Ready) source.Slice(ms);
        if (saveAt != 0 && ms >= saveAt) Flush();
    }
    public string Summary() => Withheld?"Private":summary;
    public void SaveSoon() { if (saveAt == 0) saveAt = Environment.TickCount64 + 450; }
    private void Flush()
    {
        if (saveAt == 0) return;
        try { sync?.Save(); saveAt = 0; }
        catch { saveAt = Environment.TickCount64 + 3000; }
    }
    public bool Command(string args)
    {
        var command = args.Trim().ToLowerInvariant();
        if (command == "overlay") { settings.Overlay = !settings.Overlay; SaveSoon(); return true; }
        if (command == "privacy") { Privacy(!settings.Private); return true; }
        if (command == "refresh") { Refresh(); return true; }
        int page = Array.IndexOf(new[] { "dashboard", "wealth", "currencies", "inventory", "jobs", "collections",
            "ventures", "resets", "goals", "characters", "tracker", "plugins", "alerts", "appearance" }, command);
        if (command == "achievements") { page = 5; category = 3; }
        if (page >= 0) { settings.Page = page; SaveSoon(); }
        return false;
    }
    private void Refresh() { source?.Refresh(); tickAt = 0; }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;Release();
        if (framework != null) framework.Update -= Update;
        if (client != null) client.Logout -= Logout;
        source?.Dispose();
        if (session != null) sync?.End(session);
        Flush();
        sync?.Dispose();
    }
}
