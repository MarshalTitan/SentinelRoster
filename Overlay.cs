using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelRoster;

internal sealed partial class Feature
{
    private bool overlayFirst = true, lastMini;

    private float lastScale;
    private Vector2 lastExtent;

    public void ExtraDraw()
    {
        if(settings.Overlay)RefreshMask();
        var j = settings;
        if (!j.Overlay)
        {
            overlayFirst = true;
            return;
        }
        using var style = ObsidianStyle.Push(settings.Design, Fonts);
        var scale = Math.Clamp(ObsidianStyle.Scale, .5f, 4f);
        var viewport = ImGui.GetMainViewport();
        var extent = viewport.Size;
        if (extent.X < 1 || extent.Y < 1) extent = ImGui.GetIO().DisplaySize;
        if (extent.X < 1 || extent.Y < 1) return;
        var origin = viewport.Pos;
        bool mini = j.Mini;
        var min = Vector2.Min(extent, new Vector2(342, mini ? SentinelFloating.HeaderHeight : 107) * scale);
        var max = mini ? new Vector2(extent.X, min.Y) : extent;
        var size = Vector2.Clamp(new Vector2(float.IsFinite(j.OverlayWidth) ? j.OverlayWidth : 430,
            float.IsFinite(j.OverlayHeight) ? j.OverlayHeight : 237) * scale, min, max);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, min);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        try
        {
            ImGui.SetNextWindowSizeConstraints(min, max);
            if (overlayFirst || lastScale != scale || lastMini != mini || lastExtent != extent)
            {
                // Preserve the original persisted pixel offset. Store expanded dimensions
                // in logical units and restore them after minimizing or changing scale.
                var pos = new Vector2(float.IsFinite(j.X) ? j.X : 54, float.IsFinite(j.Y) ? j.Y : 136);
                ImGui.SetNextWindowPos(origin + Vector2.Clamp(pos, Vector2.Zero, extent - size), ImGuiCond.Always);
                ImGui.SetNextWindowSize(size, ImGuiCond.Always);
                overlayFirst = false;
                lastScale = scale;
                lastMini = mini;
                lastExtent = extent;
            }

            var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse |
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground |
                ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoMove;
            if (mini || settings.Locked) flags |= ImGuiWindowFlags.NoResize;
            bool visible = ImGui.Begin("##SentinelRosterPins", flags);
            try
            {
                if (!visible) return;
                var opacity = SentinelWindowOpacity.Normalize(j.OverlayOpacity ?? settings.Opacity);
                if (j.OverlayOpacity != opacity) { j.OverlayOpacity = opacity; SaveSoon(); }
                SentinelFloating.Draw("Roster", ObsidianIcon.Grid, scale,
                    new(opacity, value => { j.OverlayOpacity = value; SaveSoon(); }, SaveSoon), mini,
                    () => { j.Mini = !mini; SaveSoon(); },
                    () => { j.Overlay = false; SaveSoon(); },
                    DrawPins, SentinelCore.UI.Appearance.Resolve(settings.Theme) == Theme, settings.Locked);
                var actual = ImGui.GetWindowSize();
                var offset = ImGui.GetWindowPos() - origin;
                var location = Vector2.Clamp(offset, Vector2.Zero, Vector2.Max(Vector2.Zero, extent - actual));
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && location != offset)
                    ImGui.SetWindowPos(origin + location);
                var logical = actual / scale;
                if (j.X != location.X || j.Y != location.Y ||
                    (!mini && (Math.Abs(j.OverlayWidth - logical.X) > 1 / scale ||
                        Math.Abs(j.OverlayHeight - logical.Y) > 1 / scale)))
                {
                    j.X = location.X; j.Y = location.Y;
                    if (!mini) { j.OverlayWidth = logical.X; j.OverlayHeight = logical.Y; }
                    SaveSoon();
                }
            }
            finally { ImGui.End(); }
        }
        finally { ImGui.PopStyleVar(3); }
    }

    internal string TrackerLine(CardState r, DateTimeOffset at) => settings.Focus switch
    {
        1 => Masked ? r.Data.Area : $"{r.Data.World}   ·   {r.Data.Area}",
        2 => $"{Number(r.Data.Gil)} gil   ·   {WalletName} {Wallet(r.Data)}",
        3 => $"{Condition(r.Data)}   ·   {Capacity(r.Data)}",
        4 => Ventures(r.Data,at),
        5 => $"Daily  {Cycle(r.Data.Daily,at)}   ·   Weekly  {Cycle(r.Data.Weekly,at)}",
        _ => $"{r.Data.Job}   ·   {r.Data.Activity}"
    };

    private void DrawPins(ObsidianCanvas c)
    {
        var at = Clock();
        int firstRow = Math.Max(0, (int)(ImGui.GetScrollY() / c.Scale / 66) - 1);
        int end = firstRow + (int)(c.Height / 66) + 4;
        int count = 0;
        foreach (var card in Cards)
        {
            if (!card.Note.Pin || (settings.OnlineOnly && !card.Online(at))) continue;
            int index = count++;
            if (index < firstRow || index >= end) continue;
            float y = 21 + 66 * index;
            if (index > 0) c.Line(14, y - 21, c.Width - 14, y - 21, Rule, 1, .5f);
            bool online = card.Online(at);
            var accent = online ? SentinelCore.UI.Appearance.Resolve(settings.Theme) == Theme ? Mint : Blue : Muted;
            c.Dot(17, y, 4, accent);
            c.Text(Name(card), 31, y, 18, c.Width - 158, Ink, true);
            c.Text(online ? "Online" : "Offline", c.Width-118, y, 16, 101, accent, align:1);
            c.Text(TrackerLine(card, at), 31, y+26, 16, c.Width - 46, Silver);
        }
        if (count == 0) c.Text("No pinned characters", 18, 26, 18, c.Width-36, Silver);
        c.Cursor(0,0);
        ImGui.Dummy(new Vector2(1,(Math.Max(1,count) * 66 + 5)* c.Scale));
    }
}
