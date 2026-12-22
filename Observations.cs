using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using SentinelCore.Diagnostics;
using SentinelCore.Ipc;
using SentinelCore.UI;

namespace SentinelRoster;

internal sealed record StockPair(int Nq,int Hq,int Collectable);
internal sealed record QualityRow(uint Item,int Nq,int Hq,int Collectable,string Location,long ObservedUnix,bool Cached);
internal sealed record WalletRow(uint Item,long Balance,long Cap);
internal sealed record Work(string Plugin,string Phase,string Step,int Done,int Total,int Eta,bool Error)
{
    [JsonIgnore] public string Percent=>Total>0?$"{Math.Min(100,Done*100L/Total)}%":"—";
    [JsonIgnore] public string Display=>$"{Plugin} · {Phase} · {Step} · {Percent}"+(Eta>0?$" · ~{(Eta+59L)/60} min":"");
}

[Flags] internal enum Alert
{
    None=0, Completed=1, Failed=2, Full=4, Repair=8, Produced=16, Cap=32, Venture=64, Attention=128
}
internal sealed record Reading(int Hp,int Food,int Fishing,string Duty,Work? Job,WalletRow[] Wallet,
    long Completed,long Failed,long Produced,int ProcessId,long Start)
{
    [JsonIgnore] public bool Capped=>Wallet.Any(w=>w.Cap>0&&w.Balance>=w.Cap);
    internal static int Due(UpdateData d,DateTimeOffset now)=>d.Ventures?.Count(x=>x.Mission!=0&&x.Finish>0&&x.Finish<=now.ToUnixTimeSeconds())??0;
    internal static Alert Warnings(UpdateData d,DateTimeOffset now)
    {
        Alert result=Alert.None;
        if(d.Bags is {Free:0})result|=Alert.Full;
        if(d.Condition<=20)result|=Alert.Repair;
        if(Due(d,now)>0)result|=Alert.Venture;
        if(d.Live?.Capped==true)result|=Alert.Cap;
        if(d.Live?.Job?.Phase=="Paused"||d.Live?.Job?.Error==true)result|=Alert.Attention;
        if(d.Live?.Job?.Error==true)result|=Alert.Failed;
        return result;
    }
}

internal sealed class PeerAlerts
{
    private readonly Dictionary<string,(Guid Lease,Reading Data,Alert Active)> observed=[];
    internal void Clear()=>observed.Clear();
    internal Alert Observe(CardState card,DateTimeOffset now)
    {
        if(!card.Online(now)||card.Data.Live is not {} r||now-card.Data.Seen>TimeSpan.FromSeconds(25))
        {observed.Remove(card.Key);return Alert.None;}
        var flags=Reading.Warnings(card.Data,now);
        var before=observed.GetValueOrDefault(card.Key);
        observed[card.Key]=(card.Lease,r,flags);
        if(before.Data==null||before.Lease!=card.Lease)return Alert.None;
        var changed=flags&~before.Active;
        if(r.Completed>before.Data.Completed)changed|=Alert.Completed;
        if(r.Failed>before.Data.Failed)changed|=Alert.Failed;
        if(r.Produced>before.Data.Produced)changed|=Alert.Produced;
        return changed;
    }
}

internal static class ClientFocus
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    internal static bool Focus(Reading data)
    {
        if(data.ProcessId<=0||data.ProcessId==Environment.ProcessId||!OperatingSystem.IsWindows())return false;
        try
        {
            using var self=Process.GetCurrentProcess();
            using var peer=Process.GetProcessById(data.ProcessId);
            if(peer.StartTime.ToUniversalTime().Ticks!=data.Start||peer.SessionId!=self.SessionId||
               self.MainModule?.FileName is not {} executable||!string.Equals(peer.MainModule?.FileName,executable,StringComparison.OrdinalIgnoreCase))return false;
            var window=peer.MainWindowHandle;
            if(window==0||GetWindowThreadProcessId(window,out var owner)==0||owner!=data.ProcessId)return false;
            return SetForegroundWindow(window);
        }catch{return false;}
    }
    internal static long StartTicks()
    {
        try{using var self=Process.GetCurrentProcess();return self.StartTime.ToUniversalTime().Ticks;}catch{return 0;}
    }
}

internal sealed partial class Sources
{
    private IDisposable? listener;
    private readonly long started=ClientFocus.StartTicks();
    private long done,errors,crafts;
    private void Receive(SentinelSignal signal)
    {
        if(!signal.Valid)return;
        if(signal.Kind is SignalKind.WorkflowFailed or SignalKind.Error or SignalKind.UnexpectedStop)Interlocked.Increment(ref errors);
        if(signal.Kind==SignalKind.ActivityCompleted)
        {
            Interlocked.Increment(ref done);
            if(signal.Source==SignalSource.Workshop)Interlocked.Increment(ref crafts);
        }
    }

    private T[] DataFrom<T>(string endpoint,int limit,int bytes)
    {
        try
        {
            var gate=api.GetIpcSubscriber<string>(endpoint);
            if(gate.HasFunction && gate.InvokeFunc() is {Length:>1} raw && raw.Length<=bytes &&
                JsonSerializer.Deserialize<T[]>(raw) is {} rows && rows.Length<=limit && rows.All(x=>x!=null))return rows;
        }catch{}
        return [];
    }
    private Reading ReadActivity(int hp,int food,string duty)
    {
        int fishing=-1;
        try
        {
            var gate=api.GetIpcSubscriber<int>("Sentinel.SentinelScheduler.Window.v1");
            if(gate.HasFunction)fishing=gate.InvokeFunc();
        }catch{}
        var wallet=DataFrom<WalletRow>("Sentinel.SentinelExchange.Wallet.v1",1024,130000)
            .Where(x=>x.Item is >0 and <500000&&x.Balance>=0).ToArray();
        Work? work=null;
        foreach(var id in new[]{"SentinelWorkshop","SentinelAzure","SentinelLeves","SentinelTrain","SRankSentinel","SentinelScheduler"})
        {
            var row=WorkflowPort.Read(api,id);
            if(row is not {Active:true})continue;
            var candidate=new Work(id,row.Phase,row.Step,row.Done,row.Total,row.RemainingSeconds,row.Error.Length>0||row.Phase=="Error");
            if(work==null||candidate.Error||work.Phase!="Running"&&row.Phase=="Running")work=candidate;
            if(candidate.Error)break;
        }
        return new(hp,food,fishing,duty,work,wallet,Interlocked.Read(ref done),Interlocked.Read(ref errors),Interlocked.Read(ref crafts),Environment.ProcessId,started);
    }
    private bool ReadStock(Query q,DateTimeOffset now)
    {
        var rows=DataFrom<QualityRow>("Sentinel.SentinelInventory.QualityStock.v1",40000,10000000)
            .Where(x=>x.Item==q.Item&&x.Location is {Length:>0 and <=100}&&!x.Location.Any(char.IsControl)
                &&x.ObservedUnix>0&&x.ObservedUnix<=now.ToUnixTimeSeconds()+5&&x.Nq>=0&&x.Hq>=0&&x.Collectable>=0)
            .Take(256).Select(x=>new StockRow(x.Location,x.Nq+x.Hq+x.Collectable,x.ObservedUnix,new(x.Nq,x.Hq,x.Collectable),x.Cached)).ToArray();
        if(rows.Length==0)return false;
        storage.Clear();storage[q.Item]=new(now,rows);handled=q;return true;
    }
}
