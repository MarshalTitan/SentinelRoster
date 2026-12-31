using System.Text.Json;
using Dalamud.Plugin;
using SentinelCore.Ipc;

namespace SentinelRoster;

// Only these fields may cross the local Roster boundary. Never store a raw
// IPC response, route, coordinates, character identity or destination here.
internal sealed record Motion(int Schema,string State,string Provider,string Buffs,string Owner,
    double? Speed,double? Remaining,double? IdleSeconds,bool? Automated,bool? Moving)
{
    private static bool Valid(double? value,double limit) =>
        value is null || value is >=0 && value<=limit;

    private bool Known() => Schema==1 && Automated.HasValue && Moving.HasValue &&
        State is ("Stationary" or "Blocked" or "Walking" or "Running" or "Sprinting" or "Jogging" or
            "Diving" or "Swimming" or "Flying" or "Mounted" or "Teleporting" or "Mounting" or "Landing" or
            "Loading" or "Forced movement" or "Sampling" or "Displacement") &&
        Provider is ("None" or "External" or "MappingTheRealm") &&
        Buffs is ("None" or "Sprint" or "Jog" or "Peloton" or "Sprint + Jog" or "Sprint + Peloton" or
            "Jog + Peloton" or "Sprint + Jog + Peloton") &&
        (Owner=="" || HubDirectory.Find(Owner)!=null) &&
        Valid(Speed,100) && Valid(Remaining,100000) && Valid(IdleSeconds,864000);

    internal static Motion? Parse(string? json)
    {
        if(json is not {Length:>1 and <=2048})return null;
        try
        {
            var row=JsonSerializer.Deserialize<Motion>(json);
            return row?.Known()==true?row:null;
        }
        catch(JsonException){return null;}
    }

    internal static Motion? Read(IDalamudPluginInterface api)
    {
        try
        {
            var gate=api.GetIpcSubscriber<string>("SentinelHub.Movement.Live.v1");
            return gate.HasFunction?Parse(gate.InvokeFunc()):null;
        }
        catch{return null;} // Hub is optional and can unload between calls.
    }

    internal static (string Label,string? Details) Describe(CardState card,DateTimeOffset at,bool masked)
    {
        if(masked)return ("Movement private",null);
        // A heartbeat while zoning must not renew the last valid speed.
        var age=at-card.Data.Seen;
        if(!card.Online(at)||age<TimeSpan.Zero||age>=TimeSpan.FromSeconds(10)||
            card.Data.Live?.Movement is not {} row||!row.Known())
            return ("Movement unavailable",null);
        var speed=row.Speed is {} velocity?$" · {velocity:0.0} y/s":"";
        var mode=row.Automated==true?"Automated":"Manual";
        var label=$"{row.State}{speed} · {mode}";
        var details=label;
        if(HubDirectory.Find(row.Owner) is {} owner)details+=$"\n{owner.Name}";
        if(row.Provider!="None")details+=$" · {row.Provider}";
        if(row.Buffs!="None")details+=$"\n{row.Buffs}";
        if(row.Automated==true&&row.Remaining is {} distance)details+=$"\n{distance:0} y remaining";
        if(row.Moving==false&&row.IdleSeconds is {} seconds)details+=$"\n{seconds:0} s stationary";
        return (label,details);
    }
}
