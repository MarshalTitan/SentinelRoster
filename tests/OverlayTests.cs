using Dalamud.Bindings.ImGui;
using System.Text.Json;
using System.Numerics;

namespace SentinelRoster;

internal static class OverlayTests
{
    public static unsafe void Run()
    {
        int combinations = 0;
        foreach (var (display, dpi) in new[] { (new Vector2(1920, 1080), 1f),
            (new Vector2(2560, 1440), 1.25f), (new Vector2(3840, 2160), 2f) })
        {
            var ctx = ImGui.CreateContext();
            try
            {
                var io = ImGui.GetIO();
                io.IniFilename = null;
                io.LogFilename = null;
                io.DeltaTime = 1 / 60f;
                io.DisplaySize = display;
                io.FontGlobalScale = dpi;
                io.Fonts.AddFontDefault();
                if (!io.Fonts.Build()) throw new InvalidOperationException("Atlas");
                foreach (var theme in new[] { 2, 1, 2 })
                foreach (var text in new[] { .85f, 1f, 1.35f })
                {
                    var settings = new Settings { Theme = theme, Opacity = .86f };
                    settings.Design.TextScale = text;
                    using var feature = Demo.Create(settings);
                    var book = settings;
                    book.Overlay = true;
                    book.OverlayWidth = 456;
                    book.OverlayHeight = 282;
                    book.X=54; book.Y=136;
                    var pins = feature.Preview.Count(x => x.Note.Pin);
                    var scale = dpi * text;
                    void Check(bool ok, string label)
                    {
                        if (!ok) throw new InvalidOperationException($"Overlay {label}, DPI {dpi}, text {text}, theme {theme}");
                    }
                    void Frame()
                    {
                        ImGui.NewFrame();
                        var before = (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size);
                        feature.ExtraDraw();
                        Check(before == (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size), "style scopes");
                        ImGui.Render();
                        if (book.Overlay) Check(ImGui.GetDrawData().TotalVtxCount > 10, "vertices");
                    }
                    void Click(float fromRight)
                    {
                        io.AddMousePosEvent(book.X + (book.OverlayWidth - fromRight) * scale, book.Y + 21 * scale);
                        Frame(); io.AddMouseButtonEvent(0, true); Frame(); io.AddMouseButtonEvent(0, false); Frame();
                    }
                    void Drag(float x, float y)
                    {
                        io.AddMousePosEvent(x, y);
                        Frame(); io.AddMouseButtonEvent(0, true); Frame();
                        io.AddMousePosEvent(x + 50 * scale, y + 30 * scale);
                        Frame(); Frame(); io.AddMouseButtonEvent(0, false); Frame();
                    }
                    Frame(); Frame();
                    Check(book.OverlayOpacity == settings.Opacity, "inherit starting opacity");
                    Drag(book.X + 60 * scale, book.Y + 20 * scale);
                    Check(book.X > 54 + 35 * scale && book.Y > 136 + 20 * scale, "move by title");
                    Drag(book.X + book.OverlayWidth * scale - 3, book.Y + book.OverlayHeight * scale - 3);
                    Check(book.OverlayWidth > 490 && book.OverlayHeight > 299, "resize lower corner");
                    var height = book.OverlayHeight;
                    book.Locked = true;
                    var anchored = book.X;
                    Drag(book.X + 60 * scale, book.Y + 20 * scale);
                    Check(Math.Abs(book.X - anchored) < 2, "locked position");
                    Click(140);
                    Check(book.OverlayOpacity is >= .2f and < .8f && settings.Opacity == .86f, "independent slider");
                    Click(60);
                    Frame();
                    Check(book.Mini && Math.Abs(book.OverlayHeight - height) <= 2, "minimized height");
                    var restored = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings))!;
                    Check(restored.Mini && restored.Overlay && restored.OverlayOpacity == book.OverlayOpacity &&
                        restored.X == book.X && restored.Y == book.Y && restored.OverlayWidth == book.OverlayWidth &&
                        restored.OverlayHeight == book.OverlayHeight, "persistent geometry and state");
                    Click(60); Frame();
                    Check(!book.Mini && feature.Preview.Count(x => x.Note.Pin) == pins, "restored pins");
                    Click(23);
                    Check(!book.Overlay && feature.Preview.Length == 4, "close keeps tracking");
                    combinations++;
                }
            }
            finally { ImGui.DestroyContext(ctx); }
        }
        Console.WriteLine($"PASS {combinations} native pinned overlay drag, resize, slider, collapse, restore, close and reload combinations.");
    }
}
