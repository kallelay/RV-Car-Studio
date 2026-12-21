using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using RvStudio.Core;

namespace RvStudio.App;

// RvCarStudio -rvpath COPY --corners SHOTS   Only painting corner colours and see-through by hand, with the mouse on the view
public static partial class AutoScenario
{
    public static async Task RunCorners(MainWindow w, string shotDir)
    {
        Running = true;
        shots = shotDir;
        Directory.CreateDirectory(shots);
        log = new StreamWriter(Path.Combine(shots, "corners.txt"));
        try
        {
            await Wait(1500);
            await CornersTest(w);
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        Log($"passed {pass}, failed {fail}");
        log.Dispose();
        Environment.Exit(fail == 0 ? 0 : 1);
    }

    static (uint[] C, FaceFlags[] F) Corners(Prm m) => (m.Faces.SelectMany(f => f.Colors).ToArray(), m.Faces.Select(f => f.Flags).ToArray());
    static bool Same((uint[] C, FaceFlags[] F) a, (uint[] C, FaceFlags[] F) b) => a.C.SequenceEqual(b.C) && a.F.SequenceEqual(b.F);
    static float Bright(uint c) => (((c >> 16) & 255) + ((c >> 8) & 255) + (c & 255)) / 765f;
    static float Bright(Prm m) => m.Faces.SelectMany(f => f.Colors.Take(f.Corners)).Average(Bright);
    static int Clear(Prm m) => m.Faces.Sum(f => Enumerable.Range(0, f.Corners).Count(k => CornerPaint.AlphaOf(f, k) < 255));

    static async Task CornersTest(MainWindow w)
    {
        var d = w.Doc;
        // A car of one's own: the stock one stays, and nothing asks
        var folder = "cornertest";
        var src = new Car(d.Game!, "rc");
        if (Directory.Exists(Path.Combine(d.Game!.Root, "cars", folder))) Directory.Delete(Path.Combine(d.Game.Root, "cars", folder), true);
        src.Fork(folder, "Corner Test");
        w.PickCar(folder);
        await Wait(600);
        Check(d.Car?.Folder == folder, "the test car is open: " + d.Car?.Folder);
        // Models shared with the stock car become this car's own
        d.Select(new Selection(SelKind.Body));
        if (d.PaintShared(d.Sel) is { } shared) d.MakeOwn(shared.Rel);
        Check(d.PaintShared(d.Sel) == null, "the body is this car's own file");
        var body = d.Model(d.D!.BodyModel)!;
        w.Tabs.SelectedIndex = w.ShadeTabIndex;
        w.View.SetView(ViewMode.Perspective);
        w.View.Yaw = 0.8f; w.View.Pitch = 0.6f;
        w.View.FrameCar();
        await Wait(300);
        var first = Corners(body);
        int depth = d.UndoDepth;

        // Where the body shows: the middle of its top
        var top = new Vector3(0, body.Min.Y, (body.Min.Z + body.Max.Z) / 2) + d.D.BodyOffset;
        var on = w.View.ScreenOf(top)!.Value;
        async Task Stroke(Point a, Point b, KeyModifiers mods = KeyModifiers.None)
        {
            w.View.pressMods = mods;
            w.View.MoveTo(a);
            w.View.PressLeft(a);
            for (int i = 1; i <= 8; i++) { w.View.MoveTo(new Point(a.X + (b.X - a.X) * i / 8, a.Y + (b.Y - a.Y) * i / 8)); await Wait(10); }
            w.View.ReleaseAt(b);
            w.View.pressMods = KeyModifiers.None;
        }
        var from = new Point(on.X - 60, on.Y); var to = new Point(on.X + 60, on.Y + 20);

        // With the real mouse messages first
        d.SetBrush(CornerBrush.Darken);
        w.BrushSizeSlider.Value = 14; w.BrushStrengthSlider.Value = 0.5;
        await Wait(100);
        Check(d.BrushSize == 14 && d.BrushStrength == 0.5f, "the sliders set the brush");
        float b0 = Bright(body);
        await DragWith(w, LDOWN, LUP, 1, from, to);
        await Wait(100);
        Check(Bright(body) < b0 - 0.002f, $"a stroke with the mouse darkens the body: {b0:0.000} to {Bright(body):0.000}");
        Check(d.UndoDepth == depth + 1 && d.DirtyModels.Contains(body), $"one undo step, and it waits for Save: {d.UndoDepth - depth}");
        Check(Corners(body).F.SequenceEqual(first.F), "colours leave the polygons' marks alone");
        var dark = Corners(body);
        Check(dark.C.Zip(first.C).All(x => x.First >> 24 == x.Second >> 24), "and the alpha in the file as it was");
        d.Undo();
        Check(Same(Corners(body), first), "undo: every corner as it was");
        d.Redo();
        Check(Same(Corners(body), dark), "redo: the stroke again");
        d.Undo();

        // Ctrl is the opposite, Shift softens, and Esc takes a stroke back while it's being made
        await Stroke(from, to);
        float b1 = Bright(body);
        await Stroke(from, to, KeyModifiers.Control);
        Check(Bright(body) > b1, "Ctrl with Darken lightens");
        d.Undo(); d.Undo();
        Check(Same(Corners(body), first), "two steps back");
        w.View.MoveTo(from); w.View.PressLeft(from); w.View.MoveTo(to);
        Check(w.View.Painting && !Same(Corners(body), first), "a stroke under way");
        w.View.CancelStroke();
        Check(!d.Stroking && Same(Corners(body), first) && d.UndoDepth == depth && !d.CanRedo, "Esc: as if it never was");
        w.View.ReleaseAt(to);

        // See-through: the mark comes with it, and goes when all is solid again
        int clear0 = Clear(body);
        d.SetBrush(CornerBrush.Clearer);
        for (int i = 0; i < 4; i++) await Stroke(from, to);
        Check(Clear(body) > clear0, $"the see-through brush: {Clear(body) - clear0} corners clearer");
        Check(body.Faces.All(f => (f.Flags & FaceFlags.Translucent) != 0 || Enumerable.Range(0, f.Corners).All(k => CornerPaint.AlphaOf(f, k) == 255)), "only marked polygons are see-through");
        w.SetShadeView(ShadeMode.Textured); await GlShot(w, "corners_clear", 640);
        w.SetShadeView(ShadeMode.Alpha); await Wait(60);
        Check(w.View.Shade == ShadeMode.Alpha, "the see-through view");
        await GlShot(w, "corners_alpha_view", 640);
        Check(w.CornerView.SelectedIndex == 2 || d.Car == null, "the Show box says so: " + w.CornerView.SelectedIndex);
        w.SetShadeView(ShadeMode.Textured);
        d.SetBrush(CornerBrush.Solider);
        w.BrushStrengthSlider.Value = 1;
        for (int i = 0; i < 10; i++) await Stroke(from, to);
        Check(Clear(body) == clear0, $"the solid brush over the same place: all solid again ({Clear(body) - clear0} left)");
        while (d.UndoDepth > depth) d.Undo();
        Check(Same(Corners(body), first), "all the way back, marks too");

        // Solid by value: the mark is gone from polygons that only had it for their corners
        Log(d.PaintAlpha(128));
        Check(body.Faces.All(f => (f.Flags & FaceFlags.Translucent) != 0) && Enumerable.Range(0, 3).All(k => CornerPaint.AlphaOf(body.Faces[0], k) == 128), "all of the body half see-through");
        await GlShot(w, "corners_half", 640);
        d.PaintAlpha(255);
        Check(body.Faces.All(f => (f.Flags & FaceFlags.Translucent) == 0 || (f.Flags & FaceFlags.Additive) != 0), "all solid: no mark left");
        d.Undo(); d.Undo();
        Check(Same(Corners(body), first), "and back");

        // A fade, top light to bottom dark; then one of see-through
        d.PaintColour(0xFFFFFF);
        d.PaintFade(CornerPaint.FadeKind.Shade, Vector3.UnitY, 1, 0.2f, 0);
        var hi = body.Faces.SelectMany(f => Enumerable.Range(0, f.Corners).Select(k => (Y: body.Verts[f.Index(k)].Pos.Y, B: Bright(f.Colors[k])))).OrderBy(x => x.Y).ToList();
        Check(hi[0].B > 0.98f && Math.Abs(hi[^1].B - 0.2f) < 0.02f, $"top to bottom: {hi[0].B:0.00} to {hi[^1].B:0.00}");
        w.SetShadeView(ShadeMode.VertexColours); await GlShot(w, "corners_fade", 640); w.SetShadeView(ShadeMode.Textured);
        d.PaintFade(CornerPaint.FadeKind.Alpha, -Vector3.UnitZ, 1, 0, 0);
        var front = body.Faces.SelectMany(f => Enumerable.Range(0, f.Corners).Select(k => (Z: body.Verts[f.Index(k)].Pos.Z, A: CornerPaint.AlphaOf(f, k)))).OrderByDescending(x => x.Z).ToList();
        Check(front[0].A == 255 && front[^1].A == 0, $"front solid, back gone: {front[0].A} to {front[^1].A}");
        while (d.UndoDepth > depth) d.Undo();
        Check(Same(Corners(body), first), "fades undone");

        // Tint keeps the light and dark
        d.SetBrush(CornerBrush.Tint);
        d.BrushInk = 0xFF0000;
        await Stroke(from, to);
        var red = body.Faces.SelectMany((f, i) => Enumerable.Range(0, f.Corners).Select(k => (Now: f.Colors[k], Was: first.C[i * 4 + k]))).Where(x => x.Now != x.Was).ToList();
        static uint Max(uint c) => Math.Max((c >> 16) & 255, Math.Max((c >> 8) & 255, c & 255));
        Check(red.Count > 0 && red.All(x => Math.Abs((int)Max(x.Now) - (int)Max(x.Was)) <= 1) && red.Any(x => ((x.Now >> 8) & 255) < ((x.Was >> 8) & 255)), $"tint: {red.Count} corners redder, as bright as before");
        w.SetShadeView(ShadeMode.VertexColours);
        w.View.MoveTo(from);
        Check(w.View.BrushReach > 0, "dots on the corners under the brush: " + w.View.BrushReach);
        await GlShot(w, "corners_brush_ring", 640);
        w.SetShadeView(ShadeMode.Textured);
        w.CornerView.BringIntoView();
        await Wait(200);
        WindowShot(w, "corners_window");
        w.CornerAlpha.BringIntoView();
        await Wait(200);
        WindowShot(w, "corners_window2");
        d.Undo();

        // Both sides
        d.SetBrush(CornerBrush.Darken);
        d.BrushBothSides = true;
        var sideAt = w.View.ScreenOf(new Vector3(body.Max.X * 0.6f, body.Min.Y * 0.6f, body.Max.Z * 0.5f) + d.D.BodyOffset)!.Value;
        await Stroke(sideAt, sideAt);
        float Lost(bool right) => body.Faces.SelectMany((f, i) => Enumerable.Range(0, f.Corners).Where(k => right ? body.Verts[f.Index(k)].Pos.X > 1 : body.Verts[f.Index(k)].Pos.X < -1).Select(k => Bright(first.C[i * 4 + k]) - Bright(f.Colors[k]))).Sum();
        Check(Lost(true) > 0.01f && Lost(false) > 0.01f, $"both sides painted: right {Lost(true):0.00}, left {Lost(false):0.00}");
        d.BrushBothSides = false;
        d.Undo();

        // Only the picked vertices
        w.ToggleVertexMode();
        int one = Enumerable.Range(0, body.Verts.Length).OrderBy(i => body.Verts[i].Pos.Y).First();
        d.PickVertices(new[] { one }, false);
        Check(d.Brush != null, "the brush stays in hand while vertices are picked");
        Log(d.PaintColour(0x00FF00));
        int changed = 0, wrong = 0;
        for (int i = 0; i < body.Faces.Length; i++)
            for (int k = 0; k < body.Faces[i].Corners; k++)
                if (body.Faces[i].Colors[k] != first.C[i * 4 + k]) { changed++; if ((body.Verts[body.Faces[i].Index(k)].Pos - body.Verts[one].Pos).Length() > 0.05f) wrong++; }
        Check(changed > 0 && wrong == 0, $"an exact colour on one picked vertex: {changed} corners, {wrong} elsewhere");
        d.Undo();
        await Stroke(from, to);
        wrong = 0;
        for (int i = 0; i < body.Faces.Length; i++)
            for (int k = 0; k < body.Faces[i].Corners; k++)
                if (body.Faces[i].Colors[k] != first.C[i * 4 + k] && (body.Verts[body.Faces[i].Index(k)].Pos - body.Verts[one].Pos).Length() > 0.05f) wrong++;
        Check(wrong == 0, "the brush keeps to the picked vertices too");
        d.Undo();
        d.SetBrush(null);
        w.ToggleVertexMode();
        Check(Same(Corners(body), first), "nothing left behind");

        // Auto shade, then paint: undo goes back over both
        w.ShadeSliderDepth.Value = 0.4;
        await Wait(50);
        d.SetBrush(CornerBrush.Darken);
        await Stroke(from, to);
        await Wait(1500);
        var shaded = Corners(body);
        Check(!Same(shaded, first), "auto shade in place");
        await Stroke(from, to);
        Check(!Same(Corners(body), shaded), "painted over it");
        d.Undo();
        Check(Same(Corners(body), shaded), "undo: the painting");
        d.Undo();
        Check(Same(Corners(body), first), "undo again: the shading");
        d.SetBrush(null);

        // Saved, read again
        d.SetBrush(CornerBrush.Clearer);
        await Stroke(from, to); await Stroke(from, to);
        d.SetBrush(null);
        var want = Corners(body);
        var file = body.FilePath!;
        d.Save();
        file = d.Model(d.D.BodyModel)!.FilePath!;
        var again = Prm.Load(file);
        Check(Same(Corners(again), want) && again.Verts.Length == body.Verts.Length, "saved and read again: the same corners and marks");
        Check(File.Exists(file + ".bak") || Directory.GetFiles(Path.GetDirectoryName(file)!, "*.bak").Length > 0, "the first version is kept as .bak");

        // A wheel: its farther LODs get the strokes too
        d.Select(new Selection(SelKind.Wheel, 0));
        if (d.PaintShared(d.Sel) is { } ws) d.MakeOwn(ws.Rel);
        var wheel = d.Model(d.D.Wheels[0].Model)!;
        Log($"wheel: {wheel.OtherLods?.Length ?? 0} bytes of farther LODs");
        if (wheel.OtherLods != null)
        {
            var lods0 = (byte[])wheel.OtherLods.Clone();
            var was = Corners(wheel);
            d.PaintColour(0x808080);
            var okLods = true;
            wheel.ForOtherLods(l => okLods &= l.Faces.All(f => Enumerable.Range(0, f.Corners).All(k => (f.Colors[k] & 0xFFFFFF) == 0x808080)));
            Check(okLods, "an exact colour reaches the farther LODs");
            d.Undo();
            Check(Same(Corners(wheel), was) && wheel.OtherLods.SequenceEqual(lods0), "undo, LODs too");
            d.SetBrush(CornerBrush.Darken);
            if (w.View.ScreenOf(d.D.Wheels[0].Offset1) is { } wp)
            {
                w.View.FramePart(d.Sel);
                wp = w.View.ScreenOf(w.View.Target)!.Value;
                await Stroke(wp, new Point(wp.X + 20, wp.Y));
                Log("stroke near the wheel went to " + d.Sel.Label);
                if (d.Sel.Kind == SelKind.Wheel && !Same(Corners(wheel), was)) Check(!wheel.OtherLods.SequenceEqual(lods0), "a stroke reaches the farther LODs");
            }
            d.SetBrush(null);
        }

        // Another car's file is asked about, and not touched before the answer
        w.PickCar("rc");
        await Wait(400);
        Check(d.Brush == null, "another car: no brush in hand");
        Check(d.PaintShared(new Selection(SelKind.Wheel, 0)) is not null || d.PaintShared(new Selection(SelKind.Body)) is not null || d.IsStockCar, "a shared file is noticed, or the stock car's own question comes");

        // The biggest body: how long a touch takes
        var big = d.Game.CarFolders().Select(f => { try { var c = new Car(d.Game, f); return (f, n: CarTools.LoadModel(c, c.Data.BodyModel)?.Faces.Length ?? 0); } catch { return (f, 0); } }).OrderByDescending(x => x.Item2).First();
        w.PickCar(big.f);
        await Wait(600);
        d.Select(new Selection(SelKind.Body));
        w.View.FrameCar();
        if (d.PaintShared(d.Sel) == null && d.Model(d.D!.BodyModel) is { } bb)
        {
            d.SetBrush(CornerBrush.Darken);
            var mid = w.View.ScreenOf(new Vector3(0, bb.Min.Y, (bb.Min.Z + bb.Max.Z) / 2) + d.D.BodyOffset)!.Value;
            w.View.MoveTo(mid);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            w.View.PressLeft(mid);
            for (int i = 1; i <= 20; i++) w.View.MoveTo(new Point(mid.X + i * 4, mid.Y));
            w.View.ReleaseAt(new Point(mid.X + 80, mid.Y));
            Log($"{big.f}, {big.Item2} polygons: {sw.ElapsedMilliseconds / 20.0:0.0} ms for each move of the brush");
            d.Undo();
            d.SetBrush(null);
        }
    }
}
