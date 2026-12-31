using System.Diagnostics;
using System.Reflection;
using SentinelRoster;

var now = Demo.Now;
var day = Deadline.Next(now,false);
var week = Deadline.Next(now,true);
var sample = Demo.Make(0).Data with { Seen=now };
const string movementPacket="""{"Schema":1,"State":"Flying","Provider":"MappingTheRealm","Owner":"SentinelLeves","Buffs":"Peloton","Speed":17.5,"Remaining":42.5,"IdleSeconds":0,"Moving":true,"Automated":true,"Destination":"never-share","X":272}""";
var movingReading=new Reading(92,60,30,"",null,[],0,0,0,0,0){Movement=Motion.Parse(movementPacket)};
if (args is ["--writer",var directory,var client])
{
    // A barrier requires all four distinct processes to be running together.
    int number = int.Parse(client);
    using var local = new LocalSync(directory);
    var lease = Session.Start((ulong)(100+number),now);
    local.Options.Left = number;
    local.Save();
    File.WriteAllText(Path.Combine(directory,"ready"+client),"");
    if (!SpinWait.SpinUntil(()=>Directory.GetFiles(directory,"ready*").Length==4,30000)) throw new Exception("Startup barrier");
    var peer = new Store(directory);
    for (int i=0;i<18;i++)
    {
        var observed=sample with { Seen=now.AddSeconds(i), Name=$"Slot {number}", Gil=(uint)(10000*number + i),
            Live=number==1?movingReading:null };
        if (!peer.Publish(lease,observed)) throw new Exception("Cross-process write");
        if (i==5)
        {
            var current=peer.Read().Single(x=>x.Key==lease.Key);
            if (!peer.Edit(lease.Key,current.Note,current.Note with {Nickname="Local "+client})) throw new Exception("Concurrent edit");
        }
        Thread.Sleep(3);
    }
    if (!SpinWait.SpinUntil(()=>peer.Read().Count(x=>x.Data.Seen==now.AddSeconds(17)&&x.Connected)==4,20000))
        throw new Exception("Missing final observations");
    return;
}

int checks = 0;
void Check(bool ok,string name)
{
    if(!ok) throw new InvalidOperationException(name);
    checks++;
    Console.WriteLine("PASS "+name);
}
using(var monitor=Demo.Create(new Settings{Page=12}))
{
    Check(monitor.settings.Page==13,"Preserve legacy appearance selection");
    Check(!monitor.settings.ShareMovement && monitor.settings.Fields==31,"Movement sampling and display require opt-in");
    Check(movingReading.Movement is {Speed:17.5,Moving:true},"Read Hub movement without controlling a route");
    var safePacket=System.Text.Json.JsonSerializer.Serialize(movingReading);
    Check(!safePacket.Contains("never-share")&&!safePacket.Contains("272"),"Exclude destination and coordinates from movement");
    foreach(var bad in new[]{"","{",new string('x',2049),movementPacket.Replace("Schema","Unsupported"),
        movementPacket.Replace("17.5","-1"),movementPacket.Replace("Flying","unknown"),movementPacket.Replace("Peloton","unknown"),
        movementPacket.Replace("SentinelLeves","unknown"),movementPacket.Replace("MappingTheRealm","unknown")})
        Check(Motion.Parse(bad)==null,"Reject unavailable, unknown or invalid movement data");
    var movingCard=monitor.Preview[0] with {Data=sample with {Live=movingReading}};
    Check(Motion.Describe(movingCard,now,false).Details is {} details&&details.Contains("MappingTheRealm")&&details.Contains("Peloton"),"Provider and buff shown on hover");
    Check(Motion.Describe(movingCard,now,true).Details==null&&Motion.Describe(movingCard,now.AddSeconds(10),false).Details==null&&
        Motion.Describe(movingCard,now.AddSeconds(-1),false).Details==null&&Motion.Describe(movingCard with{Connected=false},now,false).Details==null,
        "Hide private, stale, future and offline movement");
    Check(Motion.Parse(movementPacket.Replace("17.5","null"))?.Speed==null&&
        !System.Text.Json.JsonSerializer.Serialize(movingCard.Data.WithoutMovement()).Contains("Movement"),
        "No invented speed or persisted empty movement on legacy clients");
    var jobs=Work.Active([
        ("SentinelWorkshop",new("Running","Production","Crafting",1,4)),
        ("SentinelScheduler",new("Paused","Schedule")),
        ("SentinelExchange",new("Error","Basket",Error:"Review exchange")),
        ("SentinelAzure",new("Idle","Complete Blue Mage")),
        ("SentinelLeves",null)]);
    Check(jobs.Length==3&&jobs[0].Plugin=="SentinelExchange"&&jobs[1].Percent=="25%"&&jobs[1].Task=="Production",
        "Rank concurrent workflows including optional Exchange and ignore idle providers");
    var probe=new PeerAlerts();
    var obs=new Reading(92,60,30,"",null,[],0,0,0,0,0);
    var original=monitor.Preview[0];
    original=original with{Data=original.Data with{Live=obs,Ventures=[]}};
    var paused=original.Data with{Live=obs with{Job=jobs[1],Others=[jobs[2]]}};
    Check(Reading.Warnings(paused,now).HasFlag(Alert.Attention),"Concurrent paused workflow requires attention");
    Check(probe.Observe(original,now)==Alert.None,"Never alert on initial sample");
    var active=original with{Data=original.Data with{Live=obs with{Completed=1,Produced=1,Wallet=[new(20,100,100)]},Condition=14,
        Bags=original.Data.Bags! with{Free=0,Qualities=new(){[100]=new(6,4,0)}}}};
    Check(probe.Observe(active,now)==(Alert.Completed|Alert.Produced|Alert.Cap|Alert.Full|Alert.Repair),"Typed local notifications");
    Check(probe.Observe(active,now)==Alert.None,"Deduplicate warnings");
    Check(probe.Observe(active with{Lease=Guid.NewGuid()},now)==Alert.None,"Restart clears comparisons");
    Check(!ClientFocus.Focus(obs),"Invalid process cannot receive focus");
    monitor.Preview=[active];
    Check(monitor.CompareRow(100)=="","Sharing defaults off");
    monitor.settings.ShareComparisons=true;
    var json=monitor.CompareRow(100);
    Check(json.Contains("\"Nq\":6")&&json.Contains("\"Hq\":4")&&!json.Contains(active.Data.Name)&&!json.Contains(active.Key),"Anonymous quality comparison");
    Check(monitor.Overview().Contains("\"Attention\":1"),"Hub overview counts recent clients");
    monitor.settings.Private=true;
    Check(monitor.CompareRow(100)==""&&monitor.Overview()==""&&monitor.ResetsReading()=="","Privacy wins");
}
var root = Path.Combine(Path.GetTempPath(),"RosterTests-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var clients = Enumerable.Range(1,4).Select(index=>
    {
        var start=new ProcessStartInfo("dotnet") { UseShellExecute=false };
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--writer");start.ArgumentList.Add(root);start.ArgumentList.Add(index.ToString());
        return Process.Start(start)!;
    }).ToArray();
    foreach(var clientProcess in clients)
    {
        using(clientProcess)
        {
            if (!clientProcess.WaitForExit(60000)) { clientProcess.Kill(); throw new TimeoutException(); }
            Check(clientProcess.ExitCode==0, "Separate peer process completed all writes and read all four peers");
        }
    }
    var store = new Store(root);
    var list = store.Read();
    Check(list.Length==4 && list.Sum(x=>(long)x.Data.Gil!)==100068,"All four last snapshots persisted");
    Check(list.Count(x=>x.Data.Live?.Movement is {State:"Flying"})==1,"Only the sharing client supplied movement");
    Check(list.All(x=>x.Earnings(now,0).Net==17&&x.Connected&&x.Note.Nickname.StartsWith("Local ")), "No lost edits or cross-client income");
    var screens = Directory.GetFiles(root,"*.prefs").Select(f=>System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllBytes(f))!.Left);
    Check(screens.Order().SequenceEqual(new float?[]{1,2,3,4}),"Independent window preferences for four clients");
    Check(list.All(x=>x.Online(now.AddSeconds(20))&&!x.Online(now.AddSeconds(42))),"Offline timeout after process exit");
    var s=Session.Start(101,now.AddSeconds(20));
    Check(!store.Publish(s,sample with { Seen=s.Began }),"Duplicate login denied while original still owns slot");
    var newer=sample with { Seen=now.AddSeconds(60), Gil=5000 };
    Check(store.Publish(s,newer),"Expired client reclaimed");
    var card=store.Read().Single(x=>x.Key==s.Key);
    Check(card.Earnings(now,0).Net==17,"Logins establish a new balance baseline");
    store.Logout(s with {Lease=Guid.NewGuid()});
    Check(store.Read().Single(x=>x.Key==s.Key).Connected,"Stale logout cannot close a replacement session");
    Check(store.Edit(s.Key,card.Note,new("Alpha","A",2,true,true,"Craft")),"Edit favorite, order, group and note");
    Check(!store.Edit(s.Key,card.Note,new("Stale")),"Stale edits cannot overwrite newer notes");
    Check(store.Read()[0].Key==s.Key,"Favorites appear first");
    Check(store.Publish(s,newer with {Seen=now.AddSeconds(62),Gil=3982, Ventures=null,Daily=null,Weekly=null,Unlocked=[]}),"Partial update");
    card=store.Read()[0];
    Check(card.Earnings(now,0)==new Money(17,1018),"Observed debit stays separate from earnings");
    Check(card.Data.Ventures?.Length==2 && card.Data.Unlocked.ContainsKey("Mounts"),"Missing source preserves last-known collection and ventures");
    Check(card.Data.Daily?.Display(day)=="Unconfirmed" && card.Data.Weekly?.Display(day)!="Unconfirmed","Daily boundary preserves weekly evidence");
    Check(card.Data.Weekly?.Display(week)=="Unconfirmed","Weekly boundary expires offline progress");
    Check(Deadline.Next(day,false)==day.AddDays(1)&&Deadline.Next(week,true)==week.AddDays(7),"Exact UTC rollover");
    Check(Feature.EarliestReset(now)==new DateTimeOffset(2026,12,19,19,0,0,TimeSpan.Zero),"Independent Jumbo boundary");
    Check(card.Earnings(now.AddDays(1),0).Net==0 && card.Earnings(now.AddDays(1),1).Net==-1001 && card.Earnings(now.AddDays(2),1).Net==0 &&
          card.Earnings(now.AddDays(2),2).Net==-1001 && card.Earnings(now.AddMonths(1),2).Net==0,"UTC day, Monday and month changes");
    Check(Feature.Alias(card,true)!=card.Note.Nickname&&Feature.Alias(card,true)!=card.Data.Name,"Privacy excludes real and custom names");
    var query=new Query(42,now);
    store.Search(query);
    Check(new Store(root).Pending()==query,"Optional stock request visible across clients");
    var storage=new StockRead(now,[new StockRow("Saddlebag 1",4,now.ToUnixTimeSeconds())]);
    store.Publish(s,newer with {Seen=now.AddSeconds(66),Storage=new(){[42]=storage},Live=movingReading});
    Check(store.Read()[0].Data.Storage[42].Locations.Single().Count==4,"Remember last observed item location");
    store.Touch(s,now.AddMinutes(1.8));
    card=store.Read()[0];
    Check(card.Online(now.AddSeconds(110)) && card.Data.Seen == now.AddSeconds(66),"Zone transition heartbeat retains last sample timestamp");
    Check(card.Data.Live is {Movement:null},"Transition heartbeat clears movement");
    store.Publish(s,newer with {Seen=now.AddSeconds(112),Gil=400,Live=movingReading});
    Check(store.Read()[0].Earnings(now,0).Spent==1018,"No earnings inferred across a data gap");
    store.Logout(s);
    Check(!store.Read()[0].Connected,"Immediate offline mark on logout");
    Check(store.Read()[0].Data.Live is {Movement:null},"Logout clears movement");
    store.Remove(s.Key,now.AddMinutes(2));
    Check(!store.Publish(s,newer with {Seen=now.AddMinutes(3)})&&store.Read().Length==3,"Removal resists a delayed older heartbeat");
    var next = Session.Start(101,now.AddMinutes(4));
    Check(store.Publish(next,sample with {Seen=next.Began}) && store.Read().Single(x=>x.Key==next.Key).Note==new Note(),"Removed character re-registers without old notes");
    store.Remove(null,now.AddMinutes(5));
    Check(!store.Publish(next,newer with {Seen=now.AddMinutes(6)}) && store.Read().Length==0 && store.Pending()==null,"Erase blocks pending sessions and removes storage request");
    var failedKey=Session.Start(888,now.AddMinutes(10));
    var goodKey=Session.Start(889,now.AddMinutes(10));
    File.WriteAllText(Path.Combine(root,failedKey.Key+".json"),"{");
    store.Publish(goodKey,sample with {Seen=goodKey.Began});
    Check(store.Read().Single().Key==goodKey.Key && store.Unreadable,"Corrupt peer cannot hide other clients");
    bool refused=false;
    try {store.Publish(failedKey,sample with {Seen=failedKey.Began});} catch(System.Text.Json.JsonException) {refused=true;}
    Check(refused && File.ReadAllText(Path.Combine(root,failedKey.Key+".json"))=="{","Corrupt data is preserved for recovery");
    var settings=new Settings();
    using var demo=Demo.Create(settings);
    Check(settings.Theme==2 && !settings.Overlay,"Obsidian default and tracker hidden");
    Check(demo.Command("overlay")&&settings.Overlay,"Overlay command independent of main window");
    Check(demo.Command("privacy")&&settings.Private,"Privacy command");
    Check(!demo.Command("achievements")&&settings.Page==5,"Jump to achievement comparison");
    Check(demo.TrackerLine(Demo.Make(0),now).Contains("Machinist"),"Live tracker focus");
    settings.Focus=1;
    Check(!demo.TrackerLine(Demo.Make(0),now).Contains(Demo.Make(0).Data.World),"Private tracker hides world");
}
finally { Directory.Delete(root,true); }
Console.WriteLine($"{checks} Roster checks passed.");
if (!args.Contains("--logic-only")) { SurfaceTests.Run(); OverlayTests.Run(); }
