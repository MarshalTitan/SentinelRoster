namespace SentinelRoster;

// Fixture-only input. The production DLL never references this assembly.
internal static class Demo
{
    internal static readonly DateTimeOffset Now = new(2026,12,19,18,36,0, TimeSpan.Zero);
    private static readonly string[] Jobs = ["Machinist", "Miner", "Paladin", "Alchemist"];
    private static readonly string[] Areas = ["Western Thanalan","Kozama’uka","Old Sharlayan","The Crystarium"];
    private static readonly string[] Tasks = ["Exploring","Gathering","In duty","Crafting"];
    private static readonly string[] Worlds = ["Gilgamesh","Sargatanas","Faerie","Siren"];
    private static readonly uint[] Balances = [18_242_610, 8_826_104, 26_317_704, 5_430_609];
    internal static Feature Create(Settings settings)
    {
        var f = new Feature(settings) { Clock = () => Now, Lookup = Label };
        f.Preview = Enumerable.Range(0,4).Select(Make).ToArray();
        return f;
    }
    private static string? Label(string type, uint id) => type switch
    {
        "Mounts" => id switch { 1=>"Chocobo", 2=>"Magitek Armor", 3=>"Black Chocobo", 4=>"Aithon", 5=>"Unicorn", _ => null },
        "Minions" => id switch { 1=>"Wind-up Airship", 2=>"Mammet #001", _=>null },
        "Achievements" => id switch { 1=>"Tank You, Warrior I", 2=>"Out of the Dark", _=>null },
        _ => id switch { 1=>"Gil", 20=>"Company Seals", 21=>"Wolf Marks", 22=>"Bicolor Gemstone", 23=>"Allied Seals",
            100=>"Copper Ore",101=>"Dark Matter",102=>"Maple Log",103=>"Wind Shard",104=>"Iron Ingot",105=>"Steel Ingot",_=>null }
    };
    internal static CardState Make(int i)
    {
        var time = i<3 ? Now.AddSeconds(-i-1) : Now.AddHours(-2);
        var s = Session.Start((ulong)(i+1),time);
        var row = new UpdateData
        {
            Name = $"Character {i+1}", Seen=time, Home = Worlds[i], World=Worlds[i], Center="Aether",
            Area=Areas[i], Job=$"{Jobs[i]}  Lv. 100", Activity=Tasks[i], Gil=Balances[i],
            Condition=95-i*17, Mgp=212520+i*2150,
            Daily=new($"{3+i}/11",Deadline.Next(time,false)), Weekly=new($"{160+75*i}/450",Deadline.Next(time,true)),
            Jobs=new() { ["MCH"]=100,["WAR"]=100-i*6,["DRK"]=87-i*3,["PLD"]=90+i*3,["FSH"]=70+i*10,["MIN"]=100 },
            Bags=new(time,140,41-9*i,new(){[100]=8+i*4,[101]=30+i*2,[102]=16-i,[103]=1020+300*i,[104]=20+i,[105]=120-19*i},
                new(){[20]=52540+i,[21]=1100+2000*i,[22]=300+i*175,[23]=87+28*i}),
            Ventures=[new(1,100,42,time.AddMinutes(-12+12*i).ToUnixTimeSeconds()),new(2,100,99,time.AddMinutes(75).ToUnixTimeSeconds())],
            VenturesAt=time, Unlocked=new()
            {
                ["Mounts"]=new(time,Enumerable.Range(1,5-i).Select(x=>(uint)x).ToArray(),5),
                ["Minions"]=new(time,[1,2],2),["Achievements"]=new(time,[1],2)
            },
            Reports=new() {["SentinelGoals"]=$"Mounts  {5-i}/5", ["SentinelReset"]=$"{3+i}/22 confirmed",
                ["SentinelWorkshop"]=i==3 ? "Production paused" : "No active orders", ["SentinelInventory"]=$"{41-9*i} free slots"}
        };
        int day = DateOnly.FromDateTime(time.UtcDateTime).DayNumber;
        return new CardState(s.Key) { Data=row, Connected=i<3, Lease=s.Lease,
            Ledger=new(){[day]=new(45620+i*17000, 2830+i*3400)},
            Note=new(new[] {"Adventurer","Gatherer","Vanguard","Artisan"}[i],i%2==0?"Duties":"Production",i,i==0,true,
                     i%2==0?"Finish the weekly journal":"Restock gathering food") };
    }
}
