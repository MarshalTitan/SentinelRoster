using Dalamud.Bindings.ImGui;
using static SentinelCore.UI.Obsidian;
using Canvas = SentinelCore.UI.ObsidianCanvas;
using Icon = SentinelCore.UI.ObsidianIcon;

namespace SentinelRoster;

internal sealed partial class Feature
{
    private bool clearAll;

    private void CancelEdit()
    {
        editing = nickname = group = "";
        original = null;
        confirm = clearAll = false;
    }
    private void BeginEdit(CardState r)
    {
        if (settings.Private) { Open(9); return; }
        editing = r.Key;
        original = r;
        group = r.Note.Group; nickname = r.Note.Nickname; order = r.Note.Order;
        favorite = r.Note.Favorite; pin = r.Note.Pin;
        confirm = clearAll = false;
        Open(9);
    }
    private static string Clean(string text) => string.Concat(text.Trim().Where(x => !char.IsControl(x)));
    private void Manage(Canvas c)
    {
        Heading(c, "Characters", "Changes apply across local clients. Favorites sort first, then by number.", 151);
        if (c.Button("privacy", settings.Private ? "Reveal" : "Privacy", c.Width-143, 10, 140, 42, Icon.Shield,
            settings.Private ? Mint : Ink)) Privacy(!settings.Private);
        float y = 105;
        if (editing.Length != 0 && !settings.Private && original != null && frame.Any(x => x.Key == editing))
        {
            var edit = Card(c, y, 415, original.Data.Name + "  ·  " + original.Data.Home, Icon.Star, 98);
            if (edit.Button("cancel", "Back", edit.Width-98, 13, 84, 36))
            { CancelEdit(); End(c, y + edit.Height); return; }
            Field(edit, 72, "Private nickname", () => ImGui.InputText("##name", ref nickname, 45));
            Field(edit, 123, "Group", () => ImGui.InputText("##group", ref group, 45));
            Field(edit, 174, "Sort number", () => ImGui.InputInt("##position", ref order, 1, 10));
            if (Toggle(edit, 246, "Favorite", favorite)) favorite = !favorite;
            if (Toggle(edit, 291, "Include on tracker", pin)) pin = !pin;
            edit.Text("Removal clears this record until the next login or plugin reload.", 18, 329, 17, c.Width - 36, Silver);
            float w = (c.Width-48) / 2;
            if (edit.Button("save", confirm ? "Cancel" : "Save changes", 18, 354, w, 42, color:Mint))
            {
                if (confirm) confirm = false;
                else
                {
                    sync?.Edit(original, new(Clean(nickname), Clean(group), Math.Clamp(order,-9999,9999), favorite, pin, original.Note.Tasks));
                    CancelEdit();
                }
            }
            if (edit.Button("remove", confirm ? "Confirm removal" : "Remove", w+30, 354, w, 42, color:Danger))
            {
                if (confirm) { sync?.Delete(editing, now); CancelEdit(); }
                else confirm = true;
            }
            End(c, y + edit.Height); return;
        }
        if (settings.Private)
        {
            c.Text("Turn off privacy to edit names, groups or stored records.", 4, y+22, 20, c.Width-8, Silver);
            End(c,y+60); return;
        }
        if (clearAll)
        {
            var b = Card(c, y, 203, "Clear all records?", Icon.Warning);
            b.Text("Removes all characters, goals, labels and balances on this computer.", 19, 88, 18, c.Width - 38);
            b.Text("Active characters register again on the next login or reload.", 19, 116, 18, c.Width - 38, Silver);
            if (b.Button("cancel", "Cancel", 18, 142, c.Width*.4f, 40)) clearAll = false;
            if (b.Button("erase", "Clear all", c.Width*.56f, 142, c.Width*.44f-18, 40, color:Danger))
            { sync?.Delete(null, now); clearAll = false; }
            End(c,y+b.Height); return;
        }
        var rows = Filter(c,y);
        y += 55;
        Pager(c,ref y,rows.Length,10);
        foreach (var row in rows.Skip(first).Take(10))
        {
            c.Fill(0,y,c.Width,78,Panel,11,passive:true);
            c.Icon(row.Note.Favorite ? Icon.Star : Icon.Shield,34,y+39,28,row.Note.Favorite ? Gold : Silver);
            c.Text(Name(row), 62, y+24, 21, c.Width-183, Ink, true);
            c.Text($"#{row.Note.Order}   ·   {row.Data.Name}   ·   {row.Data.Home}   ·   {row.Note.Group}",62,y+54,17,c.Width-183,Silver);
            if (c.Button("edit"+row.Key, "Edit", c.Width-100, y+20, 83, 38, color:Mint)) BeginEdit(row);
            y += 90;
        }
        if (frame.Length > 0 && c.Button("clear", "Clear all records", 0, y+7, 222, 40, color:Danger)) clearAll = true;
        End(c,y+62);
    }

    private void Tracker(Canvas c)
    {
        Heading(c, "Floating tracker", "These window settings belong to this client. Character pins are shared.");
        var b = Card(c, 104, 339, "Display", Icon.Tune);
        if (Toggle(b, 91, "Show tracker", settings.Overlay)) { settings.Overlay = !settings.Overlay; SaveSoon(); }
        if (Toggle(b, 136, "Lock position and size", settings.Locked)) { settings.Locked = !settings.Locked; SaveSoon(); }
        if (Toggle(b, 181, "Only online characters", settings.OnlineOnly)) { settings.OnlineOnly = !settings.OnlineOnly; SaveSoon(); }
        if (Toggle(b, 226, "Privacy mode", settings.Private)) Privacy(!settings.Private);
        Field(b, 252, "Second line", () =>
        {
            int index = Math.Clamp(settings.Focus,0,Focus.Length-1);
            if (ImGui.Combo("##focus",ref index,Focus, Focus.Length)) { settings.Focus = index; SaveSoon(); }
        });
        b.Text("Drag the title to move. Use its slider for independent opacity.", 17, 313, 17, c.Width-34, Muted);
        float y = 458;
        foreach (var row in frame)
        {
            if (Toggle(c, y + 22, Name(row), row.Note.Pin))
                sync?.Edit(row, row.Note with { Pin = !row.Note.Pin });
            y += 49;
        }
        End(c, y);
    }
    private void VenturesPage(Canvas c)
    {
        Heading(c, "Retainer ventures", "Last recorded assignments. Open a summoning bell to refresh.");
        float y = 105;
        Pager(c,ref y,frame.Length,6);
        foreach (var row in frame.Skip(first).Take(6))
        {
            var d = row.Data;
            var list = d.Ventures ?? [];
            var b = Card(c,y,115 + 42 * list.Length,Name(row),Icon.Clock,169);
            b.Text(Ventures(d,now),c.Width-180,31,18,162,Mint,align:1);
            int i=0;
            foreach(var v in list)
            {
                var left = $"Retainer {v.Number}   ·   Lv. {v.Level}";
                long remain = v.Finish - now.ToUnixTimeSeconds();
                var right = v.Mission == 0 ? "No venture" : v.Finish <= 0 ? "Time unknown" : remain <= 0 ? "Due for collection" :
                    remain >= 3600 ? $"{remain/3600}h {remain%3600/60}m" : $"{Math.Ceiling(remain/60d)} min";
                Pair(b,89+i*42,left,right,v.Mission > 0 && remain <= 0 && v.Finish > 0 ? Mint : Silver); i++;
            }
            b.Text(d.VenturesAt is { } seen ? $"Observed {Time(seen)}" : "No confirmed retainer data yet",18,b.Height - 24,17,c.Width-36,Muted);
            y += b.Height + 15;
        }
        End(c,y);
    }
    internal static DateTimeOffset EarliestReset(DateTimeOffset seen)
    {
        var day = new DateTimeOffset(seen.UtcDateTime.Date, TimeSpan.Zero);
        DateTimeOffset result = Deadline.Next(seen,false);
        var supply = day.AddHours(20);
        if (supply > seen && supply < result) result = supply;
        var weekly = Deadline.Next(seen,true);
        if (weekly < result) result = weekly;
        for (int i=0; i<=1; i++)
        {
            var d = day.AddDays(i);
            foreach (var (weekDay, hour) in Draws)
            {
                var when = d.AddHours(hour);
                if (d.DayOfWeek == weekDay && seen < when && when < result) result = when;
            }
        }
        return result;
    }
    private static readonly (DayOfWeek Day,int Hour)[] Draws = [(DayOfWeek.Saturday,9),(DayOfWeek.Saturday,12),
        (DayOfWeek.Saturday,19),(DayOfWeek.Sunday,2)];
    private void Resets(Canvas c)
    {
        Heading(c,"Resets","Daily roulette flags and weekly tomestones. Times are local.");
        float y=106;
        Pager(c,ref y,frame.Length,6);
        foreach (var row in frame.Skip(first).Take(6))
        {
            var b=Card(c,y,202,Name(row),Icon.Calendar);
            Pair(b,90,"Roulettes",Cycle(row.Data.Daily,now),Mint);
            Pair(b,127,"Weekly tomestones",Cycle(row.Data.Weekly,now),Mint);
            b.Line(17,149,b.Width-17,149);
            string reset = now < EarliestReset(row.Data.Seen)
                ? Report(row,"Reset","No companion reading").Split("   ·   ")[0] : "Unconfirmed";
            Pair(b,174,"Sentinel Reset",reset,Silver);
            y += b.Height+15;
        }
        c.Text($"Next daily reset  {Time(Deadline.Next(now,false))}     ·     Weekly  {Time(Deadline.Next(now,true))}",5,y+20,18,c.Width - 10,Silver);
        End(c,y+52);
    }
    private void Goals(Canvas c)
    {
        Heading(c,"Personal goals","Add a local reminder. Select Done to remove it. Pinned progress comes from Goals.");
        float y=106;
        Pager(c,ref y,frame.Length,6);
        foreach (var r in frame.Skip(first).Take(6))
        {
            var list = r.Note.Tasks.Split('\n',StringSplitOptions.RemoveEmptyEntries);
            bool show = !settings.Private;
            var shared = r.Data.Unfinished;
            var b=Card(c,y,show ? 165+48*list.Length + 35*(shared?.Length ?? 0) : 116,Name(r),Icon.Target);
            b.Text(show ? shared != null ? $"Sentinel Goals   ·   {shared.Length} open   ·   {Time(r.Data.Seen)}" :
                Report(r,"Goals","Pin a goal in Sentinel Goals for progress here.") : $"{list.Length} reminders   ·   Private",
                18,88,18,c.Width-36,Silver);
            if (show)
            {
                float top=111;
                if (shared != null)
                    foreach(var goal in shared)
                    {
                        b.Text(goal,18,top+15,18,c.Width-36,Mint);
                        top+=35;
                    }
                for (int i=0;i<list.Length;i++)
                {
                    b.Text(list[i],18,top+18,18,c.Width-140);
                    if (b.Button("done"+r.Key+i,"Done",b.Width-107,top,89,35,color:Mint))
                        sync?.Edit(r,r.Note with { Tasks=string.Join('\n',list.Where((_,index)=>index!=i)) });
                    top+=48;
                }
                if (adding == r.Key)
                {
                    b.Cursor(16,top); ImGui.SetNextItemWidth((b.Width-144)*b.Scale);
                    ImGui.InputText("##task"+r.Key,ref task,91);
                    if (b.Button("add"+r.Key,"Save",b.Width-108,top,90,37,color:Mint) && Clean(task) is {Length:>0} text && list.Length<12)
                    {
                        sync?.Edit(r,r.Note with {Tasks=string.Join('\n',list.Append(text))});
                        adding=task="";
                    }
                }
                else if (list.Length<12 && b.Button("new"+r.Key,"Add reminder",15,top,186,38,Icon.Plus,Mint))
                { adding = r.Key; task=""; }
            }
            y+=b.Height+15;
        }
        End(c,y);
    }
    private void Companions(Canvas c)
    {
        Heading(c,"Plugins","All integrations are optional. Refresh also requests new character readings.",144);
        if (c.Button("refresh","Refresh",c.Width-138,11,132,41)) Refresh();
        c.Cursor(0,110);
        var live = frame.FirstOrDefault(x=>x.Key == session?.Key);
        foreach (var id in Sources.Peers)
        {
            var installed=source?.Plugins;
            bool active=installed?.GetValueOrDefault(id)==true;
            var label=active?"LOADED":installed==null?"UNCONFIRMED":installed.ContainsKey(id)?"INACTIVE":"MISSING";
            var hint = id switch
            {
                "SentinelInventory" => "Inspect previously observed storage with Check storage in Inventory.",
                "SentinelReset" => "Compare the checklist summary with local reset readings.",
                "SentinelGoals" => "Review pinned progress alongside local reminders.",
                "SentinelWorkshop" => "Display production status when available.",
                _ => "Display exchange activity when available."
            };
            if (active && !settings.Private && live != null && live.Data.Reports.TryGetValue(id,out var message)) hint = message;
            SentinelCore.UI.SentinelStatusCard.DrawPlugin(id,id.Replace("Sentinel","Sentinel "),label,active,false,c.Scale,hint);
        }
        float y=(ImGui.GetCursorScreenPos().Y-c.Origin.Y)/c.Scale+8;
        foreach(var r in frame)
        {
            if (settings.Private) break;
            var b = Card(c,y,181,Name(r),Icon.Layers);
            int i=0;
            foreach (string id in new[]{"Inventory","Workshop","Exchange"})
            {
                b.Text(id,17,87+i*34,18,110,Silver);
                b.Text(Report(r,id),133,87+i*34,18,b.Width-147,Ink,align:1); i++;
            }
            y+=195;
        }
        End(c,y);
    }
}
