using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.Ipc;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;
using Canvas=SentinelCore.UI.ObsidianCanvas;
using Icon=SentinelCore.UI.ObsidianIcon;

namespace SentinelRoster;

internal sealed partial class Feature
{
    private IDalamudPluginInterface? pi;
    private INotificationManager? notifications;
    private readonly PeerAlerts alerts=new();
    private PlanningPort? planner;
    private Action? releaseStats,releaseQuery,releaseResets;
    private string liveHint="";
    private bool hubMasked;
    private void RefreshMask()
    {
        bool mask=pi!=null&&PlanningPort.Private(pi);
        if(mask&&!hubMasked){filterText=adding=task="";CancelEdit();}
        hubMasked=mask;
    }
    private bool Masked=>settings.Private||hubMasked;
    private static readonly (Alert Kind,string Label)[] AlertKinds=[
        (Alert.Completed,"Workflow completed"),(Alert.Failed,"Workflow error"),(Alert.Full,"No free slots"),
        (Alert.Repair,"Gear at or below 20%"),(Alert.Produced,"Production completed"),(Alert.Cap,"Currency cap"),
        (Alert.Venture,"Venture ready"),(Alert.Attention,"Paused or needs attention")];
    private static readonly string[] DetailsFields=["Health and food","Duty and next fishing window","Plugin and workflow progress","Workflow step","Attention and currency limits","Movement speed and provider"];

    internal void Attach(IDalamudPluginInterface instance,INotificationManager manager,Action reveal)
    {
        pi=instance;notifications=manager;
        planner=new PlanningPort(instance,"SentinelRoster",Recommendations,row=>{
            if(row>=500000||disposed)return false;
            now=Clock();CheckStock(row);Open(3);reveal();return true;
        },()=>JsonSerializer.Serialize(new {settings.Fields,settings.Focus,settings.Mini,settings.OnlineOnly}),Restore);
        try{
            var e=instance.GetIpcProvider<string>("SentinelRoster.Overview.v1");
            e.RegisterFunc(Overview);
            releaseStats=e.UnregisterFunc;
        }catch{}
        try{
            var e=instance.GetIpcProvider<uint,string>("Sentinel.SentinelRoster.Compare.v1");
            e.RegisterFunc(CompareRow);
            releaseQuery=e.UnregisterFunc;
        }catch{}
        try{
            var e=instance.GetIpcProvider<string>("SentinelRoster.Resets.v1");
            e.RegisterFunc(ResetsReading);
            releaseResets=e.UnregisterFunc;
        }catch{}
    }
    private void Release()
    {
        planner?.Dispose();
        foreach(var free in new[]{releaseStats,releaseQuery,releaseResets})try{free?.Invoke();}catch{}
    }
    private bool Restore(string json,bool apply)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);
            var el=doc.RootElement;
            int fields=el.GetProperty("Fields").GetInt32(),focus=el.GetProperty("Focus").GetInt32();
            bool mini=el.GetProperty("Mini").GetBoolean(),online=el.GetProperty("OnlineOnly").GetBoolean();
            if(fields<0||fields>63||focus<0||focus>=Focus.Length)return false;
            if(apply){settings.Fields=fields;settings.Focus=focus;settings.Mini=mini;settings.OnlineOnly=online;SaveSoon();}
            return true;
        }
        catch{return false;}
    }

    private bool Withheld=>disposed||settings.Private||pi!=null&&PlanningPort.Private(pi);
    private static bool Recent(CardState c,DateTimeOffset now)=>c.Online(now)&&now-c.Data.Seen<TimeSpan.FromSeconds(25);
    internal string Overview()
    {
        if(Withheld)return "";
        var at=Clock();
        var peers=Cards.Where(c=>Recent(c,at)).ToArray();
        return JsonSerializer.Serialize(new {Clients=peers.Length,
            Active=peers.Count(c=>c.Data.Live?.Job!=null),Attention=peers.Count(c=>Reading.Warnings(c.Data,at)!=Alert.None),
            ReadyVentures=peers.Any(c=>c.Data.Ventures!=null)?peers.Sum(c=>Reading.Due(c.Data,at)):-1});
    }
    private IEnumerable<ActivityOffer> Recommendations()
    {
        if(Withheld)yield break;
        var at=Clock();
        var current=Cards.FirstOrDefault(x=>x.Key==session?.Key&&Recent(x,at));
        if(current==null)yield break;
        int due=Reading.Due(current.Data,at);
        if(due>0)yield return new("Daily","Review retainer ventures",$"{due} last-seen ventures due","Check rewards at the bell",3,50,35,due);
    }
    private IEnumerable<CardState> Others()=>Cards.Where(x=>x.Key!=session?.Key).OrderBy(x=>x.Key).Take(64);
    internal string ResetsReading()
    {
        if(Withheld||!settings.ShareComparisons)return "";
        var at=Clock();
        return JsonSerializer.Serialize(Others().Select((c,i)=>new{Slot=i+1,Daily=Cycle(c.Data.Daily,at),
            Weekly=Cycle(c.Data.Weekly,at),ObservedUnix=c.Data.Seen.ToUnixTimeSeconds()}));
    }
    internal string CompareRow(uint id)
    {
        if(Withheld||!settings.ShareComparisons||id is 0 or >=500000)return "";
        return JsonSerializer.Serialize(Others().Select((c,i)=>{
            var bags=c.Data.Bags;
            var quality=bags?.Qualities?.GetValueOrDefault(id)??(bags?.Qualities!=null?new(0,0,0):null);
            var wallet=c.Data.Live?.Wallet.FirstOrDefault(x=>x.Item==id);
            return new{Slot=i+1,Nq=quality?.Nq??-1,Hq=quality?.Hq??-1,
                ObservedUnix=(wallet!=null?c.Data.Seen:bags?.At??c.Data.Seen).ToUnixTimeSeconds(),
                Balance=wallet?.Balance??(bags?.Currencies.TryGetValue(id,out var n)==true?n:-1L),Cap=wallet?.Cap??-1};
        }));
    }
    private void CheckAlerts(CardState[] cards, DateTimeOffset at)
    {
        foreach(var card in cards)
        {
            if(card.Key==session?.Key)continue;
            var changed=alerts.Observe(card,at)&(Alert)settings.Notifications;
            if(changed==Alert.None||session==null||Withheld)continue;
            var labels=AlertKinds.Where(pair=>changed.HasFlag(pair.Kind)).Select(pair=>pair.Label);
            var context=card.Data.Live?.Job is {} active?HubDirectory.Find(active.Plugin)?.Name:null;
            var prefix=Alias(card,true)+(string.IsNullOrEmpty(context)?"":" · "+context);
            try { notifications?.AddNotification(new(){Title="Sentinel Roster",Content=prefix+" · "+string.Join(", ",labels)}); }
            catch{}
        }
    }
    private float More(Canvas b,CardState r,bool fresh)
    {
        var d=r.Data;var live=d.Live;
        int y=322;
        void Line(int bit,string line,uint tone=Silver,string? tooltip=null)
        {
            if((settings.Fields&(1<<bit))==0)return;
            b.Text(line,18,y+12,17,b.Width-36,tone);
            b.Hit("detail"+r.Key+bit,16,y,b.Width-32,24,tooltip??line);
            y+=26;
        }
        Line(0,live==null?"Vitals unavailable":$"HP {(live.Hp<0?"unknown":live.Hp+"%")} · Food {(live.Food<0?"unknown":live.Food+"s")}");
        Line(1,(live?.Duty is {Length:>0} duty?duty:d.Area)+" · Fish "+(live?.Fishing>=0?$"{live.Fishing} min":"—"));
        var work=live?.Job;
        Line(2,work==null?"No reported workflow":$"{work.Plugin} · {work.Phase} · {work.Percent}"+(work.Eta>0?$" · ~{(work.Eta+59L)/60} min":""),work?.Error==true?Gold:Silver);
        string? details=null;
        string task="Step unavailable";
        if(!Masked&&work!=null&&live!=null)
        {
            task=(live.Others.Length>0?$"+{live.Others.Length} · ":"")+
                (work.Task is {Length:>0}?work.Task+" · ":"")+(work.Step is {Length:>0}?work.Step:work.Phase);
            details=string.Join("\n",live.Others.Prepend(work).Select(w=>w.Display));
        }
        Line(3,Masked?"Private":task,Silver,details);
        var flags=Reading.Warnings(d,now);
        Line(4,!fresh?"Last observation only":flags==Alert.None?"No observed warnings":string.Join(" · ",AlertKinds.Where(x=>flags.HasFlag(x.Kind)).Select(x=>x.Label)),flags!=0?Gold:Silver);
        if((settings.Fields&32)!=0)
        {
            var movement=Motion.Describe(r,now,Masked);
            Line(5,movement.Label,Silver,movement.Details);
        }
        if(settings.AllowFocus&&fresh&&live is {ProcessId:>0}&&live.ProcessId!=Environment.ProcessId&&
           b.Button("focus"+r.Key,"Bring to front",16,y+4,Math.Min(220,b.Width-32),32))
            liveHint=ClientFocus.Focus(live)?"Activated the selected client.":"Could not activate the window. Check Windows focus restrictions.";
        return y;
    }
    private void Alerts(Canvas c)
    {
        Heading(c,"Client alerts","Local observations only. No controls or gameplay input are sent to other clients.");
        var b=Card(c,112,84+DetailsFields.Length*44,"Dashboard fields",Icon.Grid);
        for(int i=0;i<DetailsFields.Length;i++)
            if(Toggle(b,86+44*i,DetailsFields[i],(settings.Fields&(1<<i))!=0)){settings.Fields^=1<<i;SaveSoon();}
        b=Card(c,126+b.Height,84+44*AlertKinds.Length,"Notify on changes in other clients",Icon.Clock);
        for(int i=0;i<AlertKinds.Length;i++)
            if(Toggle(b,86+44*i,AlertKinds[i].Label,(settings.Notifications&(int)AlertKinds[i].Kind)!=0))
            {settings.Notifications^=(int)AlertKinds[i].Kind;SaveSoon();}
        float y=126+84+DetailsFields.Length*44+b.Height+14;
        b=Card(c,y,326,"Integration",Icon.Plug);
        if(Toggle(b,86,"Show Bring to front",settings.AllowFocus)){settings.AllowFocus=!settings.AllowFocus;SaveSoon();}
        if(Toggle(b,130,"Share anonymous comparisons with local plugins",settings.ShareComparisons))
        {settings.ShareComparisons=!settings.ShareComparisons;SaveSoon();}
        b.Text("Shares other slots’ item counts, currency and reset readings. Private mode blocks this.",16,171,17,b.Width-32,Silver);
        if(Toggle(b,198,"Share movement with local Roster clients",settings.ShareMovement))
        {settings.ShareMovement=!settings.ShareMovement;tickAt=0;SaveSoon();}
        b.Text("Requires Hub diagnostics. Private mode blocks sharing. No coordinates.",16,240,17,b.Width-32,Silver);
        if(b.Button("report","Report Issue",16,274,194,36))liveHint=pi!=null&&PlanningPort.Report(pi,"SentinelRoster")?"Rewind opened.":"Rewind unavailable.";
        End(c,y+b.Height);
    }
}
