using SkiaSharp;

namespace RvStudio.Core;

/// <summary>
/// The carbox: the picture of the car on the selection screen. The car is cut out of the view (once on white, once on
/// black: the difference is how see-through each pixel is, so soft edges and shadows stay soft), then put on a
/// background with its name, as the options say.
/// </summary>
public static class Carbox
{
    public enum Back { Plain, Gradient, Picture }
    public enum NameStyle { Echoes, Plain, Outline, None, Showroom }
    public enum NamePlace { Top, Bottom, Middle }
    /// <summary>Which way the name runs</summary>
    public enum NameWay { Across, Down, Up, UpsideDown, Stacked }
    /// <summary>How long the name is: as wide as the box, smaller only when it would run off, or as it comes</summary>
    public enum NameFit { Box, Shrink, Free }

    public static readonly string[] BackNames = { "One colour", "Two colours, top to bottom", "A picture" };
    public static readonly string[] NameStyleNames = { "Echoes, as the stock cars", "Plain", "Outlined", "No name", "Title on top, second line under the car (as Toyo)" };
    public static readonly string[] NamePlaceNames = { "At the top (or left)", "At the bottom (or right)", "In the middle" };
    public static readonly string[] NameWayNames = { "Across", "Down the side (turned right)", "Up the side (turned left)", "Upside down (180°)", "Letters one under the other" };
    public static readonly string[] NameFitNames = { "As wide as the box", "Smaller only if too long", "As it comes" };

    /// <summary>Where the name goes by itself when it's turned: its feet to the box's edge, its echoes into the box</summary>
    public static NamePlace PlaceFor(NameWay way) => way is NameWay.Across or NameWay.Up ? NamePlace.Bottom : NamePlace.Top;

    /// <summary>
    /// How a carbox looks. The defaults are the game's own: white, the car big and angled in front, its name at the
    /// bottom in heavy capitals as wide as the box, faded copies of it stacked up behind the car.
    /// </summary>
    public sealed record Style(
        Back Background = Back.Plain, SKColor? Colour1 = null, SKColor? Colour2 = null, string? Picture = null,
        string Name = "", NameStyle Text = NameStyle.Echoes, NamePlace Place = NamePlace.Bottom, SKColor? NameColour = null,
        float NameSize = 1.6f, float CarSize = 0.95f, float CarLift = 0.12f, bool Frame = false, bool NameBehind = true, bool Shadow = true, float Tilt = 15,
        NameWay Way = NameWay.Across, NameFit Fit = NameFit.Box, float Spacing = 0, float NameWidth = 1, float NameTilt = 0, float NameShift = 0,
        string Second = "", float LineGap = 0.09f, SKColor? SecondColour = null, float SecondSize = 0.45f);

    /// <summary>
    /// Toyo's carbox: a dark gradient from the car's own colour with a soft light on the floor, the whole car seen
    /// from low in front, not tilted, between its name on top (spaced capitals, a short line under them) and a second
    /// line at the bottom (its year, say)
    /// </summary>
    public static Style Showroom(string name, SKBitmap? texture, string? second = null)
    {
        var (back, accent) = ShowroomColours(texture);
        back.ToHsv(out var h, out var sat, out _);
        return new Style(Back.Gradient, SKColor.FromHsv(h, Math.Min(sat, 85), 50), SKColor.FromHsv(h, Math.Min(sat, 85), 26), null, name, NameStyle.Showroom,
            NamePlace.Top, accent, 1.05f, 1, 0, false, false, true, 0, NameWay.Across, NameFit.Shrink, 0.25f, 1, 0, 0,
            second ?? DateTime.Now.Year.ToString(), 0.2f, new SKColor(236, 240, 242), 0.45f);
    }

    /// <summary>Toyo's view of the car: from the front left, a little above (no tilt in the picture)</summary>
    public const float ShowroomTurn = 38, ShowroomHeight = 16;

    /// <summary>The car's main colour for the background, and a second one that stands out on it for the name (gold-ish when there's none)</summary>
    public static (SKColor Back, SKColor Accent) ShowroomColours(SKBitmap? texture)
    {
        var cols = texture == null ? new List<SKColor>() : CarTools.MainColours(texture).Select(c => c.Sample).Where(c => { c.ToHsv(out _, out var s, out var v); return s > 30 && v > 25; }).ToList();
        var back = cols.Count > 0 ? cols[0] : new SKColor(30, 110, 130);
        back.ToHsv(out var bh, out _, out _);
        foreach (var c in cols.Skip(1))
        {
            c.ToHsv(out var h, out var s, out var v);
            float gap = Math.Abs(((h - bh) % 360 + 540) % 360 - 180);
            if (gap < 140) continue; // too close to the background's colour: it wouldn't read
            return (back, SKColor.FromHsv(h, Math.Clamp(s, 45, 75), Math.Max(v, 80)));
        }
        return (back, new SKColor(214, 166, 72));
    }

    /// <summary>
    /// The name's shape: feet at y = 0 and its middle at x = 0 (letters one under the other: its middle at 0, 0), as high
    /// as asked and as long as the fit says. Spacing is the room between letters, in letter heights (below 0 they close up).
    /// </summary>
    static SKPath NamePath(string name, SKTypeface face, Style s, int size, out float height)
    {
        bool stacked = s.Way == NameWay.Stacked;
        // At 100 first, then scaled: the letters' own outlines, so the measure is exact
        using var p = new SKPaint { Typeface = face, TextSize = 100, IsAntialias = true };
        using var hp = p.GetTextPath("H", 0, 0);
        float cap = Math.Max(1, -hp.TightBounds.Top);
        float gap = Math.Clamp(s.Spacing, -0.4f, 2f) * cap;
        var path = new SKPath();
        float at = 0;
        // Whole letters, also those made of two chars
        var letters = System.Globalization.StringInfo.GetTextElementEnumerator(name);
        while (letters.MoveNext())
        {
            var ch = letters.GetTextElement();
            using var g = p.GetTextPath(ch, 0, 0);
            if (stacked)
            {
                // A column: each letter under the last, its middle on the line
                if (ch.Trim() == "") { at += cap * 0.5f; continue; }
                path.AddPath(g, -g.TightBounds.MidX, at + cap);
                at += cap * (1 + Math.Clamp(s.LineGap, -0.5f, 3f)) + 0.03f * cap + gap;
            }
            else
            {
                path.AddPath(g, at, 0);
                at += p.MeasureText(ch) + gap;
            }
        }
        var b = path.TightBounds;
        if (path.IsEmpty || b.Width < 1 || b.Height < 1) { height = 0; return path; }

        // Its length along the way it runs, and its thickness across
        float length = stacked ? b.Height : b.Width, thick = stacked ? b.Width : cap;
        float scale = size / 6f * Math.Clamp(s.NameSize, 0.2f, 3f) * 0.79f / thick;
        float room = size * 0.96f, span = Math.Clamp(s.NameWidth, 0.2f, 3f);
        float along;
        if (s.Fit == NameFit.Box)
        {
            // Exactly as long as the box. The height gives way first, so the letters keep their shape as far as it
            // reads; the rest is stretch
            along = room / length;
            // As tall as the default height would be (the letters keep their shape as far as it reads), then Height
            // on top of that: so the Height slider makes them taller or flatter in this fit too
            float natural = size / 6f * 1.6f * 0.79f / thick;
            scale = natural * Math.Clamp(along / natural, 0.6f, 1.35f) * Math.Clamp(s.NameSize, 0.2f, 3f) / 1.6f;
            along *= span;
        }
        else
        {
            along = scale * span;
            // Too long: it fits, narrower letters first and lower only part of the way, so the text height still counts
            if (s.Fit == NameFit.Shrink && length * along > room) { float k = room / (length * along); along *= k; scale *= MathF.Sqrt(k); }
        }
        height = thick * scale;
        path.Transform(stacked
            ? SKMatrix.CreateTranslation(-b.MidX, -b.MidY).PostConcat(SKMatrix.CreateScale(scale, along))
            : SKMatrix.CreateTranslation(-b.MidX, 0).PostConcat(SKMatrix.CreateScale(along, scale)));
        return path;
    }

    /// <summary>The stock carboxes' view of the car: nose towards you, turned 25 degrees, seen from 35 degrees above (tilted 15 in the picture)</summary>
    public const float StockTurn = -25, StockHeight = 35;

    /// <summary>The game's own look, the name in the car's main colour</summary>
    public static Style Stock(string name, SKColor? colour = null) => new(Name: name, NameColour: colour);

    /// <summary>A strong colour from the car's texture for its name: the most common colourful one (red when there's none)</summary>
    public static SKColor NameColourFrom(SKBitmap? texture)
    {
        if (texture == null) return new SKColor(0xD0, 0x30, 0x30);
        foreach (var (_, _, c) in CarTools.MainColours(texture))
        {
            c.ToHsv(out _, out var s, out var v);
            if (s > 45 && v > 35)
            {
                // As bright and strong as the stock carboxes' lettering
                c.ToHsv(out var h, out _, out _);
                var col = SKColor.FromHsv(h, Math.Max(s, 75), Math.Max(v, 80));
                // Light colours (yellow, lime, cyan) darkened until they read on white, as the stock lettering does
                for (float vv = Math.Max(v, 80); Luma(col) > 0.58 && vv > 30; vv -= 5) col = SKColor.FromHsv(h, Math.Max(s, 85), vv);
                return col;
            }
        }
        return new SKColor(0xD0, 0x30, 0x30);
    }

    /// <summary>The car on its own: from the same view drawn on white and on black</summary>
    public static SKBitmap Cutout(SKBitmap onWhite, SKBitmap onBlack)
    {
        int w = Math.Min(onWhite.Width, onBlack.Width), h = Math.Min(onWhite.Height, onBlack.Height);
        var o = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var a = onWhite.GetPixel(x, y);
                var b = onBlack.GetPixel(x, y);
                // On white a pixel is c*alpha + (1-alpha), on black c*alpha: the gap is 1 - alpha
                float gap = ((a.Red - b.Red) + (a.Green - b.Green) + (a.Blue - b.Blue)) / (3f * 255);
                float alpha = Math.Clamp(1 - gap, 0, 1);
                if (alpha < 0.004f) { o.SetPixel(x, y, SKColors.Transparent); continue; }
                byte C(byte v) => (byte)Math.Clamp(v / alpha, 0, 255);
                o.SetPixel(x, y, new SKColor(C(b.Red), C(b.Green), C(b.Blue), (byte)(alpha * 255)));
            }
        return o;
    }

    /// <summary>Where the car is in a cutout: the box around what isn't see-through</summary>
    public static SKRectI Bounds(SKBitmap cut)
    {
        int x0 = cut.Width, y0 = cut.Height, x1 = -1, y1 = -1;
        for (int y = 0; y < cut.Height; y++)
            for (int x = 0; x < cut.Width; x++)
                if (cut.GetPixel(x, y).Alpha > 12) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
        return x1 < 0 ? new SKRectI(0, 0, cut.Width, cut.Height) : new SKRectI(x0, y0, x1 + 1, y1 + 1);
    }

    /// <summary>The carbox, size x size (256 as the game's own)</summary>
    public static SKBitmap Compose(SKBitmap cut, Style s, int size = 256)
    {
        if (s.Text == NameStyle.Showroom) return ComposeShowroom(cut, s, size);
        var bmp = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var cv = new SKCanvas(bmp);
        var c1 = s.Colour1 ?? SKColors.White;
        var c2 = s.Colour2 ?? new SKColor(0xB8, 0xC8, 0xE0);

        // Background
        cv.Clear(c1);
        if (s.Background == Back.Gradient)
        {
            using var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, size), new[] { c1, c2 }, SKShaderTileMode.Clamp);
            using var gp = new SKPaint { Shader = sh };
            cv.DrawRect(0, 0, size, size, gp);
        }
        else if (s.Background == Back.Picture && s.Picture != null && Images.Load(s.Picture) is { } pic)
        {
            using (pic)
            {
                // Filled, the middle kept
                float k = Math.Max(size / (float)pic.Width, size / (float)pic.Height);
                float pw = pic.Width * k, ph = pic.Height * k;
                using var pp = new SKPaint { FilterQuality = SKFilterQuality.High };
                cv.DrawBitmap(pic, new SKRect((size - pw) / 2, (size - ph) / 2, (size + pw) / 2, (size + ph) / 2), pp);
            }
        }

        var name = s.Name.Trim().ToUpperInvariant();
        bool named = s.Text != NameStyle.None && name != "";
        var nameColour = s.NameColour ?? new SKColor(0xD0, 0x30, 0x30);
        // Heavy condensed capitals, as the stock carboxes (Impact on Windows; the bold sans elsewhere)
        using var typeface = SKTypeface.FromFamilyName("Impact") is { } imp && imp.FamilyName.Equals("Impact", StringComparison.OrdinalIgnoreCase) ? imp : SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
        using var paint = new SKPaint { IsAntialias = true };
        float nameH = 0;
        using var namePath = named ? NamePath(name, typeface, s, size, out nameH) : new SKPath();
        if (nameH <= 0) named = false;
        float secondH = 0;
        using var secondPath = named && s.Second.Trim() != "" ? SecondPath(s.Second.Trim().ToUpperInvariant(), typeface, s, size, nameH, out secondH) : null;

        void Name()
        {
            if (!named) return;
            // Drawn across, then turned as a whole: so the edge it sits at is worked out the other way round
            bool stacked = s.Way == NameWay.Stacked;
            float turn = s.Way switch { NameWay.Down => 90, NameWay.Up => -90, NameWay.UpsideDown => 180, _ => 0 };
            bool low = s.Way is NameWay.Down or NameWay.UpsideDown ? s.Place == NamePlace.Top : s.Place == NamePlace.Bottom;
            bool mid = s.Place == NamePlace.Middle;
            float edge = size * 0.04f, step = nameH * (1 + Math.Clamp(s.LineGap, -0.5f, 3f));
            // The solid one's middle, across the way it runs; the echoes go from its edge into the box (both ways from the middle)
            float main = mid ? size / 2f : low ? size - edge - nameH / 2 : edge + nameH / 2;
            int dir = low ? -1 : 1;
            main += dir * s.NameShift * size;

            cv.Save();
            cv.RotateDegrees(turn, size / 2f, size / 2f);
            if (Math.Abs(s.NameTilt) > 0.01f)
            {
                if (stacked) cv.RotateDegrees(s.NameTilt, main, size / 2f);
                else cv.RotateDegrees(s.NameTilt, size / 2f, main);
            }
            void One(float at)
            {
                cv.Save();
                if (stacked) cv.Translate(at, size / 2f); else cv.Translate(size / 2f, at + nameH / 2);
                cv.DrawPath(namePath, paint);
                cv.Restore();
            }
            switch (s.Text)
            {
                case NameStyle.Echoes:
                    {
                        // The stock carboxes: the name solid, and paler copies of it stacked away from it (up from the
                        // bottom, down from the top) until the box is full
                        int copies = Math.Clamp((int)(size * 1.2f / step), 1, 40);
                        for (int i = copies; i >= 0; i--)
                        {
                            byte a = (byte)(i == 0 ? 255 : Math.Max(18, 120 - i * 26));
                            paint.Color = nameColour.WithAlpha(a);
                            One(main + dir * i * step);
                            if (mid && i > 0) One(main - dir * i * step);
                        }
                        break;
                    }
                case NameStyle.Outline:
                    paint.Style = SKPaintStyle.Stroke;
                    paint.StrokeJoin = SKStrokeJoin.Round;
                    paint.StrokeWidth = Math.Max(2, nameH / 7);
                    paint.Color = Contrast(nameColour);
                    One(main);
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = nameColour;
                    One(main);
                    break;
                default:
                    paint.Color = nameColour;
                    One(main);
                    break;
            }
            // The second line beside the name, towards the box's middle, the line spacing apart
            if (!stacked && secondPath != null)
            {
                paint.Style = SKPaintStyle.Fill;
                paint.Color = s.SecondColour ?? nameColour;
                float gapL = nameH * Math.Clamp(s.LineGap, -0.5f, 3f);
                float at = main + (low ? -(nameH / 2 + gapL + secondH) : nameH / 2 + gapL);
                cv.Save();
                cv.Translate(size / 2f, at + secondH);
                cv.DrawPath(secondPath, paint);
                cv.Restore();
            }
            cv.Restore();
        }

        // The name behind the car (the stock way), or in front of it
        if (s.NameBehind) Name();

        // The car: fitted into the box (over the name when it's behind, beside it when in front), at the size and height asked
        var b = Bounds(cut);
        bool inFront = named && !s.NameBehind && (s.Way == NameWay.Across || s.Way == NameWay.UpsideDown);
        float roomTop = inFront && s.Place == NamePlace.Top ? size * 0.16f : size * 0.03f;
        float roomBottom = inFront && s.Place == NamePlace.Bottom ? size * 0.2f : size * 0.03f;
        float boxW = size * 0.94f, boxH = size - roomTop - roomBottom;
        float scale = Math.Min(boxW / b.Width, boxH / b.Height) * Math.Clamp(s.CarSize, 0.4f, 1.6f);
        // Bigger may reach past the top and bottom, as the stock ones do, but not off the sides
        scale = Math.Min(scale, size * 0.98f / b.Width);
        float cw = b.Width * scale, ch = b.Height * scale;
        float cx = (size - cw) / 2, cy = roomTop + (boxH - ch) / 2 - s.CarLift * size * 0.25f;
        var dest = new SKRect(cx, cy, cx + cw, cy + ch);
        // Tilted on a diagonal, as the stock carboxes: turned round its middle
        cv.Save();
        if (Math.Abs(s.Tilt) > 0.01f) cv.RotateDegrees(s.Tilt, dest.MidX, dest.MidY);
        // The stock carboxes' soft shadow: the car's own outline, dark and blurred, a little down and to the right
        if (s.Shadow)
        {
            float off = size * 0.03f;
            using var sh = new SKPaint
            {
                FilterQuality = SKFilterQuality.High, IsAntialias = true,
                ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(0, 0, 0, 120), SKBlendMode.SrcIn),
                ImageFilter = SKImageFilter.CreateBlur(size * 0.018f, size * 0.018f)
            };
            var sd = dest;
            sd.Offset(off, off * 1.3f);
            cv.DrawBitmap(cut, new SKRect(b.Left, b.Top, b.Right, b.Bottom), sd, sh);
        }
        using (var cp = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true })
            cv.DrawBitmap(cut, new SKRect(b.Left, b.Top, b.Right, b.Bottom), dest, cp);
        cv.Restore();

        if (!s.NameBehind) Name();

        if (s.Frame)
        {
            using var fp = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = size / 64f, Color = nameColour, IsAntialias = true };
            cv.DrawRect(fp.StrokeWidth / 2, fp.StrokeWidth / 2, size - fp.StrokeWidth, size - fp.StrokeWidth, fp);
        }

        return bmp;
    }

    /// <summary>The second line: as high as SecondSize of the name, smaller only if it would run off</summary>
    static SKPath SecondPath(string text, SKTypeface face, Style s, int size, float nameH, out float height)
    {
        // Free fit at 1: its letters cap-high size/6 * 0.79; scaled to the asked height after
        var t = s with { Way = NameWay.Across, Fit = NameFit.Free, NameSize = 1, NameWidth = 1 };
        var p = NamePath(text, face, t, size, out float h0);
        height = 0;
        if (h0 <= 0) return p;
        float k = nameH * Math.Clamp(s.SecondSize, 0.1f, 2f) / h0;
        var b = p.TightBounds;
        if (b.Width * k > size * 0.92f) k = size * 0.92f / b.Width;
        p.Transform(SKMatrix.CreateScale(k, k));
        height = h0 * k;
        return p;
    }

    /// <summary>The heavy, spaced capitals of Toyo's carbox: Bahnschrift bold on Windows, a bold sans elsewhere</summary>
    static SKTypeface ShowroomFace()
    {
        foreach (var f in new[] { "Bahnschrift", "DIN Alternate", "Segoe UI", "DejaVu Sans" })
            if (SKTypeface.FromFamilyName(f, SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright) is { } t && t.FamilyName.Equals(f, StringComparison.OrdinalIgnoreCase)) return t;
        return SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
    }

    /// <summary>
    /// Toyo's layout: the gradient with a light on the floor, the name on top with a short line under it, the whole car
    /// between it and the second line at the bottom, a soft shadow under the car
    /// </summary>
    static SKBitmap ComposeShowroom(SKBitmap cut, Style s, int size)
    {
        var bmp = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var cv = new SKCanvas(bmp);
        var c1 = s.Colour1 ?? new SKColor(28, 100, 120);
        var c2 = s.Colour2 ?? new SKColor(14, 50, 62);
        if (s.Background == Back.Picture && s.Picture != null && Images.Load(s.Picture) is { } pic)
        {
            using (pic)
            {
                float k = Math.Max(size / (float)pic.Width, size / (float)pic.Height);
                float pw = pic.Width * k, ph = pic.Height * k;
                using var pp = new SKPaint { FilterQuality = SKFilterQuality.High };
                cv.DrawBitmap(pic, new SKRect((size - pw) / 2, (size - ph) / 2, (size + pw) / 2, (size + ph) / 2), pp);
            }
        }
        else if (s.Background == Back.Plain) cv.Clear(c1);
        else
        {
            using var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, size), new[] { c1, c2 }, SKShaderTileMode.Clamp);
            using var gp = new SKPaint { Shader = sh };
            cv.DrawRect(0, 0, size, size, gp);
        }

        var name = s.Name.Trim().ToUpperInvariant();
        using var face = ShowroomFace();
        float nameH = 0, secondH = 0;
        using var namePath = name != "" ? NamePath(name, face, s with { Way = NameWay.Across }, size, out nameH) : new SKPath();
        using var secondPath = s.Second.Trim() != "" ? SecondPath(s.Second.Trim().ToUpperInvariant(), face, s, size, Math.Max(nameH, size * 0.14f), out secondH) : null;
        float gap = Math.Max(nameH, size * 0.1f) * Math.Clamp(s.LineGap, -0.5f, 3f);
        float edge = size * 0.045f;
        float barY = edge + nameH + gap, barH = nameH > 0 ? Math.Max(1.5f, size * 0.009f) : 0;
        float top = nameH > 0 ? barY + barH + size * 0.03f : size * 0.04f;
        float bottom = secondH > 0 ? size - edge - secondH - size * 0.035f : size * 0.96f;
        top += s.NameShift * size * 0.2f;

        // The car: all of it, a margin at the sides, between the name and the second line
        var b = Bounds(cut);
        float boxW = size * 0.868f, boxH = Math.Max(size * 0.2f, bottom - top);
        float scale = Math.Min(boxW / b.Width, boxH / b.Height) * Math.Clamp(s.CarSize, 0.4f, 1.6f);
        float cw = b.Width * scale, ch = b.Height * scale;
        float cx = (size - cw) / 2, cy = top + (boxH - ch) / 2 + size * 0.015f - s.CarLift * size * 0.25f;
        var dest = new SKRect(cx, cy, cx + cw, cy + ch);

        // A soft light on the floor under the car
        using (var glow = SKShader.CreateRadialGradient(new SKPoint(size / 2f, cy + ch * 0.8f), size * 0.45f,
                   new[] { new SKColor(255, 255, 255, 80), new SKColor(255, 255, 255, 0) }, SKShaderTileMode.Clamp))
        using (var gp = new SKPaint { Shader = glow, IsAntialias = true })
        {
            cv.Save();
            cv.Scale(1, 0.45f, size / 2f, cy + ch * 0.8f);
            cv.DrawCircle(size / 2f, cy + ch * 0.8f, size * 0.45f, gp);
            cv.Restore();
        }

        cv.Save();
        if (Math.Abs(s.Tilt) > 0.01f) cv.RotateDegrees(s.Tilt, dest.MidX, dest.MidY);
        if (s.Shadow)
        {
            using var sh = new SKPaint
            {
                FilterQuality = SKFilterQuality.High, IsAntialias = true,
                ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(2, 10, 14, 150), SKBlendMode.SrcIn),
                ImageFilter = SKImageFilter.CreateBlur(size * 0.023f, size * 0.023f)
            };
            var sd = dest;
            sd.Offset(0, size * 0.02f);
            cv.DrawBitmap(cut, new SKRect(b.Left, b.Top, b.Right, b.Bottom), sd, sh);
        }
        using (var cp = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true })
            cv.DrawBitmap(cut, new SKRect(b.Left, b.Top, b.Right, b.Bottom), dest, cp);
        cv.Restore();

        using var paint = new SKPaint { IsAntialias = true };
        var accent = s.NameColour ?? new SKColor(214, 166, 72);
        if (nameH > 0)
        {
            cv.Save();
            if (Math.Abs(s.NameTilt) > 0.01f) cv.RotateDegrees(s.NameTilt, size / 2f, edge + nameH / 2);
            cv.Translate(size / 2f, edge + nameH);
            paint.Color = accent;
            if (s.Text == NameStyle.Showroom) cv.DrawPath(namePath, paint);
            cv.Restore();
            // The short line under the name
            float bw = size * 0.414f;
            cv.DrawRect(size / 2f - bw / 2, barY, bw, barH, paint);
        }
        if (secondPath != null && secondH > 0)
        {
            paint.Color = s.SecondColour ?? new SKColor(236, 240, 242);
            cv.Save();
            cv.Translate(size / 2f, size - edge);
            cv.DrawPath(secondPath, paint);
            cv.Restore();
        }
        if (s.Frame)
        {
            using var fp = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = size / 64f, Color = accent, IsAntialias = true };
            cv.DrawRect(fp.StrokeWidth / 2, fp.StrokeWidth / 2, size - fp.StrokeWidth, size - fp.StrokeWidth, fp);
        }
        return bmp;
    }

    static double Luma(SKColor c) => (0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue) / 255;

    static SKColor Contrast(SKColor c) => (0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue) > 140 ? new SKColor(20, 20, 24) : SKColors.White;
}
