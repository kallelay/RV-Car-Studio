using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using RvStudio.Core;

namespace RvStudio.App;

// The Shade tab's own part for painting by hand: colours and see-through on the polygons' corners
public sealed partial class MainWindow
{
    readonly List<RadioButton> brushButtons = new();
    public Slider BrushSizeSlider = null!, BrushStrengthSlider = null!, CornerAlpha = null!;
    public ColourButton CornerInk = null!;
    public ComboBox CornerView = null!;

    void HookBrush()
    {
        Doc.BeforePainting = () =>
        {
            if (shadeBusy || shadeFinal.IsEnabled) return "Auto shade is still working: paint again in a moment";
            // Painting goes on from the new shading. The one before it stays reachable: undo past the painting
            if (shadeOld != null) Doc.KeepForUndo("Auto shade", shadeOld.Select(x => (x.Key, x.Value.Colors, x.Value.Lods)).ToList());
            shadeOld = null;
            return null;
        };
        View.BrushNeedsPermission += async (rel, why) => await AskSharedFiles(new() { (rel, why) });
        Doc.BrushChanged += () =>
        {
            foreach (var b in brushButtons) if (Equals(b.Tag, Doc.Brush)) b.IsChecked = true;
            Say(Doc.Brush is { } on
                ? $"{Viewport.BrushName(on)}: paint on the car. Ctrl: the opposite, Shift: soften, Ctrl+wheel or [ ]: size. Drag beside the car or with the right button to turn the view. Esc: put it down"
                : "Brush put down");
            View.Redraw();
        };
    }

    /// <summary>The brush's own keys. True: the key was one of them</summary>
    bool BrushKey(Avalonia.Input.Key key)
    {
        if (Doc.Brush == null || Doc.Sim != null) return false;
        switch (key)
        {
            case Avalonia.Input.Key.Escape:
                if (View.Painting) { View.CancelStroke(); Say("Stroke taken back"); } else Doc.SetBrush(null);
                return true;
            case Avalonia.Input.Key.OemOpenBrackets: View.BrushResize(1 / 1.15f); return true;
            case Avalonia.Input.Key.OemCloseBrackets: View.BrushResize(1.15f); return true;
        }
        return false;
    }

    Control BrushRow(params (CornerBrush? Brush, string Text, string Tip)[] items)
    {
        var row = new WrapPanel();
        foreach (var (brush, text, tip) in items)
        {
            var r = new RadioButton { Content = text, GroupName = "cornerbrush", Tag = brush, IsChecked = brush == null, Classes = { "seg" }, Margin = new Thickness(0, 0, 2, 2) };
            ToolTip.SetTip(r, tip);
            r.IsCheckedChanged += (_, _) => { if (r.IsChecked == true) Doc.SetBrush(brush); };
            brushButtons.Add(r);
            row.Children.Add(r);
        }
        return row;
    }

    void PaintSections(Page p)
    {
        p.Header("Paint by hand");
        p.Note("Paint on the car in the 3D view. Every polygon has a colour and a see-through amount on each of its corners, and the game blends between them. The yellow dots show which corners the brush reaches. Auto shade writes the colours again, so use it first.");
        p.Add(BrushRow(
            (null, "Off", "Back to picking and moving parts (Esc)"),
            (CornerBrush.Darken, "Darken", "Ctrl: lighten. Shift: soften"),
            (CornerBrush.Lighten, "Lighten", "Up to the texture's own brightness. Ctrl: darken. Shift: soften"),
            (CornerBrush.Tint, "Tint", "Towards the colour below, keeping the light and dark"),
            (CornerBrush.Colour, "Colour", "The colour below as it is"),
            (CornerBrush.Soften, "Soften", "Evens the colours out with the corners around"),
            (CornerBrush.Clearer, "See-through", "Clearer with each stroke. Ctrl: more solid. Shift: soften"),
            (CornerBrush.Solider, "Solid", "Less see-through with each stroke"),
            (CornerBrush.SoftenAlpha, "Soften see-through", "Evens the see-through out with the corners around")));
        BrushSizeSlider = p.Slide("Size", 1, 60, Doc.BrushSize, v => { Doc.BrushSize = (float)v; View.Redraw(); }, "The brush's radius, in the game's units. Also Ctrl+wheel, or [ and ]");
        p.Live(() => { if (Math.Abs(BrushSizeSlider.Value - Doc.BrushSize) > 0.01) BrushSizeSlider.Value = Doc.BrushSize; });
        BrushStrengthSlider = p.Slide("Strength", 0.05, 1, Doc.BrushStrength, v => Doc.BrushStrength = (float)v);
        CornerInk = p.Colour("Colour", Avalonia.Media.Color.FromUInt32(0xFF000000 | Doc.BrushInk), c => Doc.BrushInk = c.ToUInt32() & 0xFFFFFF, "For Tint, Colour, the exact colour and the colour fade");
        var both = new CheckBox { Content = "Both sides of the part, left and right", FontSize = 12, MinHeight = 24 };
        both.IsCheckedChanged += (_, _) => Doc.BrushBothSides = both.IsChecked == true;
        p.Add(both);

        CornerView = new ComboBox { FontSize = 12, MinHeight = 26, HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0, ItemsSource = new[] { "As in the game", "Only the corner colours", "Only the see-through" } };
        p.Live(() =>
        {
            int now = View.Shade switch { ShadeMode.Textured => 0, ShadeMode.VertexColours => 1, ShadeMode.Alpha => 2, _ => -1 };
            if (CornerView.SelectedIndex != now) CornerView.SelectedIndex = now;
        });
        CornerView.SelectionChanged += (_, _) =>
        {
            ShadeMode? to = CornerView.SelectedIndex switch { 0 => ShadeMode.Textured, 1 => ShadeMode.VertexColours, 2 => ShadeMode.Alpha, _ => null };
            if (to is { } m && m != View.Shade) SetShadeView(m);
        };
        p.Labeled("Show", CornerView, "Only the see-through: white is solid, black can't be seen");

        p.Header("Exact colours and fades");
        p.Info(() =>
        {
            if (Doc.Painter(Doc.Sel) is not { } paint) return "Click a part of the car first.";
            var r = paint.Read();
            string what = Doc.VertexMode && Doc.PickedVerts.Count > 0 ? $"the {Doc.PickedVerts.Count} picked vertices of {Doc.VertexPart.Label}" : "all of " + Doc.Sel.Label;
            if (r.Count == 0) return "Changes " + what + ": no polygon has all its corners picked.";
            return $"Changes {what}, {r.Count} corners. Now: " + (r.ColoursDiffer ? "mixed colours, on average " : "colour ") + $"#{r.Colour:X6}" + $", {r.Alpha * 100 / 255}% solid" + (r.AlphasDiffer ? " on average" : "") + ".";
        });
        p.Note("For a few corners only: Tab, then click or box the vertices.");
        var whole = new CheckBox { Content = "Only whole polygons: all their corners picked", FontSize = 12, MinHeight = 24 };
        whole.IsCheckedChanged += (_, _) => { Doc.WholeFacesOnly = whole.IsChecked == true; p.Refresh(); };
        p.Add(whole);
        p.Button("Give them the colour", () => Say(Doc.PaintColour(Doc.BrushInk)), "The colour above, exactly");
        CornerAlpha = p.Slide("How solid, %", 0, 100, 50);
        p.Button("Make them this solid", () => Say(Doc.PaintAlpha((int)Math.Round(CornerAlpha.Value * 2.55))), "100: solid, 0: can't be seen. The polygon's translucent mark is set or taken away to match");

        ComboBox Pick(string label, string[] items, string? tip = null)
        {
            var c = new ComboBox { FontSize = 12, MinHeight = 26, HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0, ItemsSource = items };
            p.Labeled(label, c, tip);
            return c;
        }
        var kind = Pick("Fade", new[] { "Brightness", "Colour", "How solid" }, "Brightness: times what it has. Colour: how much of the colour above. How solid: the see-through");
        var way = Pick("From, to", new[] { "Top to bottom", "Front to back", "Left to right" });
        var a = p.Slide("Start, %", 0, 100, 100);
        var b = p.Slide("End, %", 0, 100, 40);
        p.Button("Fade", () =>
        {
            // Y goes down, the front is +Z, the right +X
            var along = way.SelectedIndex switch { 1 => -Vector3.UnitZ, 2 => Vector3.UnitX, _ => Vector3.UnitY };
            Say(Doc.PaintFade(kind.SelectedIndex switch { 1 => CornerPaint.FadeKind.Colour, 2 => CornerPaint.FadeKind.Alpha, _ => CornerPaint.FadeKind.Shade }, along, (float)a.Value / 100, (float)b.Value / 100, Doc.BrushInk));
        });
        Doc.VerticesChanged += p.Refresh;
        Doc.SelectionChanged += p.Refresh;
    }
}
