using RvStudio.Core;
using SkiaSharp;

namespace RvStudio.App;

// The carbox's name: every direction, length and spacing, drawn where it should be
public static partial class AutoScenario
{
    static SKBitmap EmptyCut()
    {
        var none = new SKBitmap(8, 8, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        none.Erase(SKColors.Transparent);
        return none;
    }

    /// <summary>Rows of a carbox where the name's colour is strong (the echoes count as rows too)</summary>
    static int Rows(SKBitmap b)
    {
        int n = 0;
        for (int y = 0; y < b.Height; y++)
        {
            bool ink = false;
            for (int x = 0; x < b.Width && !ink; x++) { var c = b.GetPixel(x, y); ink = c.Red > 150 && c.Green < 120; }
            if (ink) n++;
        }
        return n;
    }

    /// <summary>Toyo's layout: the name on top, a short line under it, the car between, the second line at the bottom</summary>
    static async Task ShowroomTest(CarboxWindow cw)
    {
        var s = cw.Style;
        Check(s.Second == DateTime.Now.Year.ToString() && s.Tilt == 0, $"Toyo's look: the year as the second line, no tilt: {s.Second}, {s.Tilt}");
        using var box = cw.Result!.Copy();
        // Where the name's colour is, and where the second line's
        int Band(Func<SKColor, bool> ink, int y0, int y1)
        {
            int n = 0;
            for (int y = y0; y < y1; y++) for (int x = 0; x < 256; x++) if (ink(box.GetPixel(x, y))) n++;
            return n;
        }
        var acc = s.NameColour!.Value;
        bool Acc(SKColor c) => Math.Abs(c.Red - acc.Red) + Math.Abs(c.Green - acc.Green) + Math.Abs(c.Blue - acc.Blue) < 60;
        bool Light(SKColor c) => c.Red > 200 && c.Green > 200 && c.Blue > 200;
        Check(Band(Acc, 0, 60) > 300, "the name on top, in its colour: " + Band(Acc, 0, 60));
        Check(Band(Light, 225, 256) > 100, "the second line at the bottom: " + Band(Light, 225, 256));
        // The whole car inside: nothing of it at the edges
        using var cut = EmptyCut();
        var ink = Carbox.Compose(cut, s);
        Check(ink.GetPixel(2, 128) == box.GetPixel(2, 128) && ink.GetPixel(253, 128) == box.GetPixel(253, 128), "the car keeps off the sides");
        ink.Dispose();
        // Text height and line spacing move things in this layout too
        using var taller = Carbox.Compose(cut, s with { NameSize = s.NameSize * 1.5f });
        using var wider = Carbox.Compose(cut, s with { LineGap = s.LineGap + 0.6f });
        int Bar(SKBitmap b) { for (int y = 0; y < 128; y++) { int n = 0; for (int x = 100; x < 156; x++) if (Acc(b.GetPixel(x, y))) n++; if (n == 56) return y; } return -1; }
        using var plain = Carbox.Compose(cut, s);
        Check(Bar(taller) > Bar(plain) && Bar(wider) > Bar(plain) && Bar(plain) > 0, $"the line under the name moves down with text height and line spacing: {Bar(plain)}, {Bar(taller)}, {Bar(wider)}");
        cw.Style = s with { Name = "XM250 Tork Special Edition" };
        await cw.Shoot();
        SavePng(cw.Result!, "carbox_toyo_long");
        cw.Style = s;
        await cw.Shoot();
    }

    static async Task CarboxText(CarboxWindow cw)
    {
        var keep = cw.Style;
        // Only the name, black on white: where its ink is
        SKRectI Ink(Carbox.Style s)
        {
            using var none = new SKBitmap(8, 8, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            none.Erase(SKColors.Transparent);
            using var b = Carbox.Compose(none, s with { Text = Carbox.NameStyle.Plain, Shadow = false, NameColour = SKColors.Black });
            int x0 = 256, y0 = 256, x1 = -1, y1 = -1;
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 256; x++)
                    if (b.GetPixel(x, y).Red < 128) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            return new SKRectI(x0, y0, x1 + 1, y1 + 1);
        }
        foreach (var nm in new[] { "AMW", "RC Bandit", "XM250 Tork Special Edition" })
        {
            var st = Carbox.Stock(nm);
            var a = Ink(st);
            Check(Math.Abs(a.Width - 246) <= 4 && a.Top > 120 && a.Bottom <= 252, $"{nm}: across, as wide as the box, at the bottom: {a}");
            var dn = Ink(st with { Way = Carbox.NameWay.Down, Place = Carbox.NamePlace.Top });
            Check(Math.Abs(dn.Height - 246) <= 4 && dn.Left < 20 && dn.Right < 136, $"{nm}: down the left side: {dn}");
            var up = Ink(st with { Way = Carbox.NameWay.Up });
            Check(Math.Abs(up.Height - 246) <= 4 && up.Right > 236 && up.Left > 120, $"{nm}: up the right side: {up}");
            var ud = Ink(st with { Way = Carbox.NameWay.UpsideDown, Place = Carbox.NamePlace.Top });
            Check(Math.Abs(ud.Width - 246) <= 4 && ud.Top < 20 && ud.Bottom < 136, $"{nm}: upside down at the top: {ud}");
            var sk = Ink(st with { Way = Carbox.NameWay.Stacked, Place = Carbox.NamePlace.Top });
            Check(Math.Abs(sk.Height - 246) <= 4 && sk.Left < 20 && sk.Right < 136, $"{nm}: letters one under the other, at the left: {sk}");
            var md = Ink(st with { Place = Carbox.NamePlace.Middle });
            Check(Math.Abs(md.MidY - 128) <= 4, $"{nm}: in the middle: {md}");
            var sp = Ink(st with { Spacing = 0.5f });
            Check(Math.Abs(sp.Width - 246) <= 4, $"{nm}: kerning keeps it as wide as the box: {sp}");
        }
        var free = Carbox.Stock("AMW") with { Fit = Carbox.NameFit.Free, NameSize = 0.8f };
        Check(Ink(free with { Spacing = 0.4f }).Width > Ink(free).Width + 10, "kerning spreads the letters");
        Check(Ink(free with { Spacing = -0.1f }).Width < Ink(free).Width, "and closes them up");
        Check(Ink(free with { NameWidth = 2 }).Width > Ink(free).Width * 1.8, "width stretches it");
        Check(Ink(free with { NameSize = 1.6f }).Height > Ink(free).Height * 1.8, "height makes it taller");
        Check(Ink(Carbox.Stock("Toyeca") with { NameWidth = 0.5f }).Width is > 115 and < 131, "half the box's width");
        Check(Ink(Carbox.Stock("XM250 Tork Special Edition") with { Fit = Carbox.NameFit.Shrink }).Width <= 248, "smaller only if too long: it fits");
        Check(Ink(free with { NameTilt = 30 }).Height > Ink(free).Height + 10, "slant turns it");
        foreach (var way in Enum.GetValues<Carbox.NameWay>())
            foreach (var nm in new[] { keep.Name, "XM250 Tork SE" })
            {
                cw.Style = keep with { Way = way, Place = Carbox.PlaceFor(way), Name = nm };
                await cw.Shoot();
                SavePng(cw.Result!, "carbox_way_" + way + (nm == keep.Name ? "" : "_long"));
            }
        // Text height in the box fit, and the line spacing of the echoes
        var stockAmw = Carbox.Stock("AMW");
        Check(Ink(stockAmw with { NameSize = 2.4f }).Height > Ink(stockAmw).Height * 1.3, $"text height makes it taller as wide as the box too: {Ink(stockAmw).Height} -> {Ink(stockAmw with { NameSize = 2.4f }).Height}");
        Check(Ink(stockAmw with { NameSize = 0.8f }).Height < Ink(stockAmw).Height * 0.8, "and flatter");
        Check(Math.Abs(Ink(stockAmw with { NameSize = 2.4f }).Width - 246) <= 4, "still as wide as the box");
        // The first echo over the solid name (a third dark) is the highest row that dark: it goes up with more spacing
        int EchoTop(float gap)
        {
            using var b = Carbox.Compose(EmptyCut(), stockAmw with { Shadow = false, NameColour = SKColors.Black, LineGap = gap });
            for (int y = 0; y < 256; y++) for (int x = 0; x < 256; x++) if (b.GetPixel(x, y).Red < 170) return y;
            return 256;
        }
        Check(EchoTop(0.8f) < EchoTop(0.09f) - 20, $"line spacing spreads the echoes: the first one's top {EchoTop(0.09f)} -> {EchoTop(0.8f)}");
        var two = Ink(stockAmw with { Second = "2026" });
        Check(two.Top < Ink(stockAmw).Top - 10, "a second line goes over a name at the bottom: " + two);
        var twoWide = Ink(stockAmw with { Second = "2026", LineGap = 0.8f });
        Check(twoWide.Top < two.Top - 10, $"line spacing moves the second line away: {two.Top} -> {twoWide.Top}");
        cw.Style = keep;
        cw.UseLook(4);
        await Wait(200);
        Check(cw.Style.Way == Carbox.NameWay.Down && cw.Style.Place == Carbox.NamePlace.Top, "the Side look: down the left side");
        SaveWin(cw, "carbox_side");
    }
}
