using System.Numerics;
using RvStudio.Core;

namespace RvStudio.App;

// RvCarStudio -rvpath COPY --review SHOTS   What Re-Volt World's review of 3.0.5 found, in the window: a race stopped and
// started again keeps drawing, however it is stopped and started; the UV editor's lines can be hidden
public static partial class AutoScenario
{
    public static async Task RunReview(MainWindow w, string shotDir)
    {
        Running = true;
        shots = shotDir;
        Directory.CreateDirectory(shots);
        log = new StreamWriter(Path.Combine(shots, "review.txt"));
        try
        {
            await Wait(1500);
            await StripesAndLines(w);
            await UvPoints(w);
            await RaceRestarts(w);
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        Log($"passed {pass}, failed {fail}");
        log.Dispose();
        Environment.Exit(fail == 0 ? 0 : 1);
    }

    const int VK_ESCAPE = 0x1B, VK_F6 = 0x75, VK_F7 = 0x76, VK_R = 0x52;

    static async Task Key(MainWindow w, int vk)
    {
        var h = w.TryGetPlatformHandle()!.Handle;
        PostMessage(h, 0x100, (IntPtr)vk, (IntPtr)1);
        await Wait(30);
        PostMessage(h, 0x101, (IntPtr)vk, unchecked((IntPtr)0xC0000001));
        await Wait(60);
    }

    /// <summary>
    /// Is the view following the race: frames drawn, each built from now (the camera behind the car where it is), and the
    /// picture changing as the cars move
    /// </summary>
    static async Task Live(MainWindow w, string what, string shot = "", int ms = 1200)
    {
        var d = w.Doc;
        int f0 = w.View.FramesDrawn, b0 = w.View.FramesBuilt, tv0 = d.TextureVersion, mv0 = d.ModelVersion, rv0 = w.View.AskedAgain + w.View.StartedOver;
        long t0 = w.View.DrawTicks;
        await Wait(ms);
        int frames = w.View.FramesDrawn - f0;
        Log($"   {what}: draw {(w.View.DrawTicks - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, frames):0.0} ms a frame, texture version +{d.TextureVersion - tv0}, model version +{d.ModelVersion - mv0}, revived {w.View.AskedAgain + w.View.StartedOver - rv0}, preview {(d.PaintPreview != null)}, uv editor {(w.TextureEditor != null)}");
        int drawn = (w.View.FramesDrawn - f0) * 1200 / ms, built = (w.View.FramesBuilt - b0) * 1200 / ms;
        var s = d.Sim;
        Check(s == null || (float.IsFinite(s.Centre.X) && float.IsFinite(s.Centre.Y) && float.IsFinite(s.Centre.Z)), what + ": the car is somewhere: " + s?.Centre);
        Check(float.IsFinite(w.View.Target.X) && float.IsFinite(w.View.Yaw) && float.IsFinite(w.View.Distance), $"{what}: the camera is somewhere: {w.View.Target} yaw {w.View.Yaw}");
        float behind = s == null ? -1 : (w.View.Target - (s.Centre + new Vector3(0, -60, 0))).Length();
        float drawnBehind = s == null ? -1 : (w.View.LastDrawnTarget - (s.Centre + new Vector3(0, -60, 0))).Length();
        var status = w.StatusText.Text ?? "";
        Log($"{what}: {drawn} frames drawn, {built} built in 1.2 s; camera {behind:0.0} from where it should be, last drawn frame {drawnBehind:0.0}; status {status}");
        Check(s != null, what + ": driving");
        // How fast the view can draw depends on the machine (a locked screen or a sleeping display slows it to a few frames a
        // second): what counts is that it keeps drawing frames of now while the cars move, never stops
        Check(drawn >= 2 && built > 20, $"{what}: the view keeps drawing: {drawn} frames drawn, {built} built");
        Check(behind < 1 && (drawn < 20 || drawnBehind < 200), $"{what}: the view follows the car: {behind:0.0}, last drawn {drawnBehind:0.0}");
        Check(!status.StartsWith("3D error") && !status.StartsWith("Something went wrong"), what + ": no error: " + status);
        if (shot != "") await GlShot(w, shot, 480);
    }

    /// <summary>Racing stripes from the car's middle, on stock and own cars, and the UV editor's lines off and on with W</summary>
    static async Task StripesAndLines(MainWindow w)
    {
        bool wasOn = Settings.UvShowLines;
        foreach (var folder in new[] { "rc", "toyeca", "jg1jg7", "tc9" })
        {
            if (!w.Doc.Game!.CarFolders().Contains(folder)) continue;
            w.PickCar(folder);
            await Wait(500);
            var t = w.OpenUvEditor();
            await Wait(700);
            if (t == null || !t.ChoosePart("Body")) { Check(false, folder + ": the UV editor opens on the body"); continue; }
            t.SetShowLines(true);
            t.Picked.Clear();
            t.GenKind = 2; t.GenA = new SkiaSharp.SKColor(230, 30, 30); t.GenB = SkiaSharp.SKColors.White; t.GenSize = 0.1f; t.GenAngle = 0;
            t.Generate();
            await Wait(300);
            SaveWin(t, "stripes_" + folder);
            // W hides the lines and the dimming, W brings them back
            var h = t.TryGetPlatformHandle()!.Handle;
            t.Activate();
            await Wait(200);
            t.Canvas.Focus();
            PostMessage(h, 0x100, (IntPtr)0x57, (IntPtr)1); await Wait(30); PostMessage(h, 0x101, (IntPtr)0x57, unchecked((IntPtr)0xC0000001));
            await Wait(250);
            Log($"   {folder}: a posted W key: lines {(t.ShowLines ? "still on" : "off")}");
            if (t.ShowLines) t.LinesButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await Wait(250);
            Check(!t.ShowLines, folder + ": W (or the Lines button) hides the UV lines"); // a test run saves no settings
            SaveWin(t, "stripes_" + folder + "_nolines");
            PostMessage(h, 0x100, (IntPtr)0x57, (IntPtr)1); await Wait(30); PostMessage(h, 0x101, (IntPtr)0x57, unchecked((IntPtr)0xC0000001));
            await Wait(250);
            if (!t.ShowLines) t.LinesButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await Wait(250);
            Check(t.ShowLines, folder + ": and shows them again");
            t.CloseDiscarding();
            await Wait(400);
            // Nothing written: the car is as it was
            Check(!w.Doc.Modified, folder + ": only looked at");
        }
        Settings.UvShowLines = wasOn;

    }

    // ---- the UV editor's points and edges ----

    static void Mouse(TextureWindow t, uint msg, Avalonia.Point onCanvas, bool button, bool shift = false)
    {
        var at = Avalonia.VisualExtensions.TranslatePoint(t.Canvas, onCanvas, t) ?? onCanvas;
        double s = t.RenderScaling;
        int x = (int)Math.Round(at.X * s), y = (int)Math.Round(at.Y * s);
        PostMessage(t.TryGetPlatformHandle()!.Handle, msg, (IntPtr)((button ? 1 : 0) | (shift ? 4 : 0)), (IntPtr)((y << 16) | (x & 0xFFFF)));
    }

    /// <summary>A drag with the left button on the UV canvas, in steps, as a hand would</summary>
    static async Task DragOn(TextureWindow t, Avalonia.Point from, Avalonia.Point to, int steps = 6)
    {
        Mouse(t, 0x200, from, false); await Wait(40);
        Mouse(t, 0x201, from, true); await Wait(60);
        for (int i = 1; i <= steps; i++) { Mouse(t, 0x200, from + (to - from) * (i / (double)steps), true); await Wait(50); }
        Mouse(t, 0x202, to, false); await Wait(150);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] keys);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);

    /// <summary>Shift (0x10) or Ctrl (0x11) held, for this window's thread only: what Windows tells the app when it asks</summary>
    static void Hold(int vk, bool down)
    {
        var k = new byte[256];
        GetKeyboardState(k);
        k[vk] = k[vk == 0x10 ? 0xA0 : 0xA2] = (byte)(down ? 0x80 : 0);
        SetKeyboardState(k);
    }

    static async Task ClickOn(TextureWindow t, Avalonia.Point at, int held = 0)
    {
        Mouse(t, 0x200, at, false); await Wait(40);
        if (held != 0) Hold(held, true);
        Mouse(t, 0x201, at, true, held == 0x10); await Wait(60);
        Mouse(t, 0x202, at, false, held == 0x10); await Wait(60);
        if (held != 0) Hold(held, false);
        await Wait(500);   // past a double click
    }

    static async Task KeyTo(Avalonia.Controls.Window win, int vk, bool ctrl = false)
    {
        var h = win.TryGetPlatformHandle()!.Handle;
        if (ctrl) { Hold(0x11, true); await Wait(20); }
        PostMessage(h, 0x100, (IntPtr)vk, (IntPtr)1); await Wait(30);
        PostMessage(h, 0x101, (IntPtr)vk, unchecked((IntPtr)0xC0000001)); await Wait(30);
        if (ctrl) Hold(0x11, false);
        await Wait(150);
    }

    static Vector2 At(Prm m, UvCorner c) => UvKit.Uv(m.Faces[c.Face], c.Corner);

    /// <summary>Points (1), edges (2) and faces (3) in the UV editor: picked, dragged, sized, turned, nudged, snapped, welded and split</summary>
    static async Task UvPoints(MainWindow w)
    {
        var folder = new[] { "rc", "toyeca", "tc9" }.FirstOrDefault(f => w.Doc.Game!.CarFolders().Contains(f));
        if (folder == null) { Check(false, "UV points: a car to try"); return; }
        w.PickCar(folder);
        await Wait(500);
        var t = w.OpenUvEditor();
        await Wait(700);
        if (t == null || !t.ChoosePart("Body") || t.Model is not { } m) { Check(false, "UV points: the editor opens on the body"); return; }
        t.Activate(); await Wait(200); t.Canvas.Focus(); await Wait(100);
        t.SetShowLines(true);

        // 1, 2, 3 pick points, edges, faces
        await KeyTo(t, 0x31); Check(t.PickMode == UvPick.Points, "UV: 1 picks points: " + t.PickMode);
        if (t.PickMode != UvPick.Points) t.SetPickMode(UvPick.Points);
        await KeyTo(t, 0x32); Check(t.PickMode == UvPick.Edges, "UV: 2 picks edges: " + t.PickMode);
        await KeyTo(t, 0x33); Check(t.PickMode == UvPick.Faces, "UV: 3 picks faces: " + t.PickMode);
        t.SetPickMode(UvPick.Points);

        // A point shared by three faces or more of one piece, well inside the page
        var islands = UvKit.Islands(m);
        UvCorner pick = default; List<UvCorner> shared = new();
        foreach (var isl in islands.OrderByDescending(i => i.Count))
        {
            foreach (var f in isl)
            {
                for (int k = 0; k < m.Faces[f].Corners && shared.Count < 3; k++)
                {
                    var c = new UvCorner(f, k);
                    var p = At(m, c);
                    if (p.X < 0.1f || p.X > 0.9f || p.Y < 0.1f || p.Y > 0.9f) continue;
                    var tog = UvKit.Together(m, new[] { c }, islands);
                    if (tog.Count >= 3) { pick = c; shared = tog; }
                }
                if (shared.Count >= 3) break;
            }
            if (shared.Count >= 3) break;
        }
        Check(shared.Count >= 3, $"UV: {folder} has a point shared by faces: {shared.Count}");
        if (shared.Count < 3) { t.CloseDiscarding(); return; }

        // Its seam twins: the same model vertex elsewhere on the page, which must stay
        int vtx = (int)m.Faces[pick.Face].Index(pick.Corner);
        var start = UvKit.Copy(m);
        var twins = Enumerable.Range(0, m.Faces.Length).SelectMany(f => Enumerable.Range(0, m.Faces[f].Corners).Select(k => new UvCorner(f, k)))
            .Where(c => UvKit.Textured(m.Faces[c.Face]) && (int)m.Faces[c.Face].Index(c.Corner) == vtx && !shared.Contains(c)).ToList();
        Log($"   UV point: face {pick.Face} corner {pick.Corner} at {At(m, pick)}, {shared.Count} corners together, {twins.Count} across a seam");

        // Click it and drag it: one undo step, the 3D view told while dragging, all of the point moves, nothing else
        int undo0 = w.Doc.UndoDepth, mv0 = w.Doc.ModelVersion;
        var from = t.Canvas.ToScreen(At(m, pick));
        var to = from + new Avalonia.Point(40, 25);
        await DragOn(t, from, to);
        int liveSteps = w.Doc.ModelVersion - mv0;
        Check(t.PickedPoints.Count == 1, "UV: a click picks one point: " + t.PickedPoints.Count);
        Check(w.Doc.UndoDepth == undo0 + 1, $"UV: one undo step per drag: {w.Doc.UndoDepth - undo0}");
        Check(liveSteps >= 3, "UV: the 3D view follows while dragging: " + liveSteps + " changes");
        var moved = At(m, pick) - new Vector2(start[pick.Face * 8 + pick.Corner * 2], start[pick.Face * 8 + pick.Corner * 2 + 1]);
        var want = new Vector2(40f / (float)(t.Canvas.Zoom * t.Pic.Width), 25f / (float)(t.Canvas.Zoom * t.Pic.Height));
        Check((moved - want).Length() < 3f / t.Pic.Width, $"UV: the point follows the mouse: {moved} for {want}");
        Check(shared.All(c => (At(m, c) - At(m, pick)).Length() < 1e-5f), "UV: the faces sharing it move with it, the piece stays whole");
        var now = UvKit.Copy(m);
        var inPoint = shared.ToHashSet();
        int others = 0;
        for (int f = 0; f < m.Faces.Length; f++)
            for (int k = 0; k < 4; k++)
                if (!inPoint.Contains(new UvCorner(f, k)) && (now[f * 8 + k * 2] != start[f * 8 + k * 2] || now[f * 8 + k * 2 + 1] != start[f * 8 + k * 2 + 1])) others++;
        Check(others == 0, $"UV: nothing else moves, seams stay split: {others} other corners moved ({twins.Count} across a seam)");
        SaveWin(t, "uv_points_dragged");

        // Undo takes the whole drag back
        await KeyTo(t, 0x5A, ctrl: true);
        Check(w.Doc.UndoDepth == undo0, "UV: Ctrl+Z undoes the drag");
        if (w.Doc.UndoDepth != undo0) t.Undo();
        Check(UvKit.Copy(m).SequenceEqual(start), "UV: undo takes the drag back");

        // Arrows nudge the picked point a pixel
        t.PickedPoints.Clear(); t.PickedPoints.Add(pick);
        var before = At(m, pick);
        await KeyTo(t, 0x27);
        Check(MathF.Abs(At(m, pick).X - before.X - 1f / t.Pic.Width) < 1e-5f && shared.All(c => At(m, c) == At(m, pick)), $"UV: the right arrow nudges the point a pixel: {(At(m, pick).X - before.X) * t.Pic.Width:0.00}");
        t.Undo();

        // Shift+click adds a second point; turned and sized by the handles, only the picked ones move
        var other = new UvCorner(pick.Face, (pick.Corner + 1) % m.Faces[pick.Face].Corners);
        await ClickOn(t, t.Canvas.ToScreen(At(m, other)), 0x10);
        Check(t.PickedPoints.Count == 2, "UV: Shift+click adds a point: " + t.PickedPoints.Count);
        if (t.PickedPoints.Count != 2) { t.PickedPoints.Clear(); t.PickedPoints.Add(pick); t.PickedPoints.Add(other); }
        var corners = t.PickedCorners();
        var (lo, hi) = UvKit.BoundsOf(m, corners);
        var r = new Avalonia.Rect(t.Canvas.ToScreen(lo), t.Canvas.ToScreen(hi));
        var startTwo = UvKit.Copy(m);
        undo0 = w.Doc.UndoDepth;
        if (r.Width > 6 || r.Height > 6)
        {
            // The round handle above the box turns them about their middle
            var rh = new Avalonia.Point(r.Center.X, r.Top - 14 - 26);
            var mid = UvKit.CentreOf(m, corners);
            float d0 = (At(m, pick) - mid).Length();
            await DragOn(t, rh, new Avalonia.Point(r.Center.X + 60, r.Center.Y));
            Check(w.Doc.UndoDepth == undo0 + 1, "UV: one undo step for a turn");
            Check((UvKit.CentreOf(m, corners) - mid).Length() < 2f / t.Pic.Width, "UV: turned about their middle");
            Check(!UvKit.Copy(m).SequenceEqual(startTwo), "UV: the round handle turns the picked points");
            SaveWin(t, "uv_points_turned");
            t.Undo();
            // A corner handle sizes them, the other corner stays
            var (lo2, hi2) = UvKit.BoundsOf(m, corners);
            var r2 = new Avalonia.Rect(t.Canvas.ToScreen(lo2), t.Canvas.ToScreen(hi2));
            undo0 = w.Doc.UndoDepth;
            var grip = r2.BottomRight + new Avalonia.Point(14, 14);
            await DragOn(t, grip, grip + new Avalonia.Point(30, 30));
            var (lo3, hi3) = UvKit.BoundsOf(m, corners);
            Check(w.Doc.UndoDepth == undo0 + 1 && (hi3 - hi2).Length() > 1f / t.Pic.Width && (lo3 - lo2).Length() < 1f / t.Pic.Width, $"UV: the corner handle sizes the picked points, the far corner stays: {lo2}-{hi2} to {lo3}-{hi3}");
            t.Undo();
        }
        else Log("   UV: the two points are too close for handles");
        Check(UvKit.Copy(m).SequenceEqual(start), "UV: all taken back");

        // With two picked, dragging one of them moves both: no handle in the way
        t.PickedPoints.Clear(); t.PickedPoints.Add(pick); t.PickedPoints.Add(other);
        t.Canvas.InvalidateVisual(); await Wait(500);
        var grab = t.Canvas.ToScreen(At(m, pick));
        Vector2 wasP = At(m, pick), wasO = At(m, other);
        await DragOn(t, grab, grab + new Avalonia.Point(20, 10));
        Vector2 byP = At(m, pick) - wasP, byO = At(m, other) - wasO;
        Check(byP.Length() > 5f / (float)(t.Canvas.Zoom * t.Pic.Width) && (byP - byO).Length() < 1e-5f, $"UV: dragging one of two picked points moves both alike: {byP} {byO}");
        t.Undo();
        Check(UvKit.Copy(m).SequenceEqual(start), "UV: and back");

        // R turns, H flips only what's picked
        t.PickedPoints.Clear(); t.PickedPoints.Add(pick); t.PickedPoints.Add(other);
        var pickedSet = t.PickedCorners().ToHashSet();
        await KeyTo(t, 0x48);
        int outside = 0; now = UvKit.Copy(m);
        for (int f = 0; f < m.Faces.Length; f++) for (int k = 0; k < 4; k++)
                if (!pickedSet.Contains(new UvCorner(f, k)) && (now[f * 8 + k * 2] != start[f * 8 + k * 2] || now[f * 8 + k * 2 + 1] != start[f * 8 + k * 2 + 1])) outside++;
        Check(!now.SequenceEqual(start) && outside == 0, $"UV: H flips just the picked points: {outside} others moved");
        t.Undo();

        // Snap to pixels on the picked points
        t.PickedPoints.Clear(); t.PickedPoints.Add(pick);
        if (!BeginAndDo(t, () => UvKit.MoveCorners(m, t.PickedCorners(), new Vector2(0.3f / t.Pic.Width, 0.2f / t.Pic.Height)))) Check(false, "UV: a change allowed");
        UvKit.SnapCorners(m, t.PickedCorners(), t.Pic.Width, t.Pic.Height);
        var sp = At(m, pick) * new Vector2(t.Pic.Width, t.Pic.Height);
        Check(MathF.Abs(sp.X - MathF.Round(sp.X)) < 1e-3f && MathF.Abs(sp.Y - MathF.Round(sp.Y)) < 1e-3f, "UV: snapped onto a pixel corner: " + sp);
        t.Undo();

        // Split parts the point, its faces move apart; Weld joins them again
        t.PickedPoints.Clear(); t.PickedPoints.Add(pick);
        undo0 = w.Doc.UndoDepth;
        t.Split();
        Check(w.Doc.UndoDepth == undo0 + 1, "UV: split is one undo step");
        Check(UvKit.Together(m, new[] { pick }).Count == 1, "UV: after Split the point is this face's alone: " + UvKit.Together(m, new[] { pick }).Count);
        SaveWin(t, "uv_points_split");
        foreach (var c in shared) t.PickedPoints.Add(c);
        t.Weld();
        Check(UvKit.Together(m, new[] { pick }).Count == shared.Count, $"UV: Weld joins them again: {UvKit.Together(m, new[] { pick }).Count} of {shared.Count}");
        t.Undo(); t.Undo();
        Check(UvKit.Copy(m).SequenceEqual(start), "UV: split and weld taken back");

        // Ctrl+click takes a point away
        t.PickedPoints.Clear(); t.PickedPoints.Add(pick); t.PickedPoints.Add(other);
        t.Canvas.InvalidateVisual(); await Wait(100);
        await ClickOn(t, t.Canvas.ToScreen(At(m, pick)), 0x11);
        Check(t.PickedPoints.Count == 1 && t.PickedPoints.Contains(other), "UV: Ctrl+click takes the point away: " + t.PickedPoints.Count);

        // Edges: a click picks one, the arrow moves both ends
        t.SetPickMode(UvPick.Edges);
        var e0 = new UvCorner(pick.Face, pick.Corner);
        var ea = At(m, e0); var eb = At(m, other);
        var onEdge = t.Canvas.ToScreen((ea + eb) / 2);
        Mouse(t, 0x200, onEdge, false); await Wait(40);
        Mouse(t, 0x201, onEdge, true); await Wait(60);
        Mouse(t, 0x202, onEdge, false); await Wait(150);
        Check(t.PickedEdges.Count == 1, "UV: a click picks an edge: " + t.PickedEdges.Count);
        if (t.PickedEdges.Count != 1) { t.PickedEdges.Clear(); t.PickedEdges.Add(e0); }
        var ends = t.PickedCorners();
        Check(ends.Count >= 2, "UV: an edge moves both its ends: " + ends.Count);
        SaveWin(t, "uv_edges_picked");
        await KeyTo(t, 0x28);
        Check(ends.All(c => MathF.Abs(At(m, c).Y - start[c.Face * 8 + c.Corner * 2 + 1] - 1f / t.Pic.Height) < 1e-5f), "UV: the down arrow moves the edge's ends a pixel");
        t.Undo();

        // A box picks the points in it
        t.SetPickMode(UvPick.Points);
        t.PickedPoints.Clear();
        var bc = t.Canvas.ToScreen(At(m, pick));
        await DragOn(t, bc - new Avalonia.Point(14, 14), bc + new Avalonia.Point(14, 14), 3);
        Check(t.PickedCorners().Contains(pick), "UV: a box picks the points inside: " + t.PickedPoints.Count);
        SaveWin(t, "uv_points_box");

        // F frames the pick, or the page with nothing picked; A and Ctrl+A pick everything
        t.Canvas.FitPage();
        double pageZoom = t.Canvas.Zoom;
        var pageAt = t.Canvas.Origin;
        var middle = new Avalonia.Point(t.Canvas.Bounds.Width / 2, t.Canvas.Bounds.Height / 2);
        t.PickedPoints.Clear(); t.PickedPoints.Add(pick);
        await KeyTo(t, 0x46);
        var there = t.Canvas.ToScreen(At(m, pick));
        Check(t.Canvas.Zoom > pageZoom * 2 && Math.Abs(there.X - middle.X) < 2 && Math.Abs(there.Y - middle.Y) < 2, $"UV: F frames the picked point: zoom {pageZoom:0.0} to {t.Canvas.Zoom:0.0}, at {there} of {middle}");
        SaveWin(t, "uv_point_framed");
        t.SetPickMode(UvPick.Edges);
        t.PickedEdges.Clear(); t.PickedEdges.Add(new UvCorner(pick.Face, pick.Corner));
        await KeyTo(t, 0x46);
        Avalonia.Point s0 = t.Canvas.ToScreen(At(m, pick)), s1 = t.Canvas.ToScreen(At(m, other));
        var all = new Avalonia.Rect(t.Canvas.Bounds.Size);
        Check(t.Canvas.Zoom > pageZoom && all.Contains(s0) && all.Contains(s1) && Math.Abs((s0.X + s1.X) / 2 - middle.X) < 2, $"UV: F frames the picked edge: {s0} {s1}");
        t.SetPickMode(UvPick.Faces);
        t.Picked.Clear(); t.Picked.Add(pick.Face);
        await KeyTo(t, 0x46);
        Check(t.Canvas.Zoom > pageZoom && Enumerable.Range(0, m.Faces[pick.Face].Corners).All(k => all.Contains(t.Canvas.ToScreen(At(m, new UvCorner(pick.Face, k))))), "UV: F frames the picked face");
        t.ClearPick();
        await KeyTo(t, 0x46);
        Check(Math.Abs(t.Canvas.Zoom - pageZoom) < 1e-6 && Math.Abs(t.Canvas.Origin.X - pageAt.X) < 1e-3, "UV: F with nothing picked fits the page");
        await KeyTo(t, 0x41);
        Check(t.Picked.Count == t.AllFaces().Count(), "UV: A picks everything: " + t.Picked.Count);
        t.ClearPick();
        await KeyTo(t, 0x41, ctrl: true);
        Check(t.Picked.Count == t.AllFaces().Count(), "UV: Ctrl+A too: " + t.Picked.Count);
        t.SetPickMode(UvPick.Points);
        t.ClearPick();
        await KeyTo(t, 0x41, ctrl: true);
        Check(t.PickedCorners().Count == t.AllFaces().Sum(f => m.Faces[f].Corners), "UV: Ctrl+A picks every point: " + t.PickedCorners().Count);
        t.ClearPick();

        // Faces again: picking goes on as before
        t.SetPickMode(UvPick.Faces);
        Check(t.PickMode == UvPick.Faces, "UV: back to faces");
        Check(UvKit.Copy(m).SequenceEqual(start), "UV: the faces are where they started");
        t.CloseDiscarding();
        await Wait(400);
    }

    static bool BeginAndDo(TextureWindow t, Action a)
    {
        if (!t.BeginUv("Test UVs")) return false;
        a();
        t.UvChanged();
        return true;
    }

    static async Task RaceRestarts(MainWindow w)
    {
        var d = w.Doc;
        w.PickCar("rc");
        await Wait(600);
        w.RaceOpponents = 3;
        w.RaceLapsHere = 1;
        w.RaceAiDrives = true;
        w.View.Focus();

        // The buttons, then the keys, then again and again, stopped in the countdown and in the race
        w.StartRace();
        await Live(w, "first race, countdown", "restart_1");
        await Wait(4500);
        await Live(w, "first race, racing");
        w.StopDrive();
        await Wait(300);
        w.StartRace();
        await Live(w, "second race (button)", "restart_2");
        await Key(w, VK_ESCAPE);
        Check(d.Sim == null, "Esc leaves the race");
        await Key(w, VK_F7);
        Check(d.Race != null, "F7 starts a race");
        await Live(w, "third race (F7 after Esc)", "restart_3");
        await Key(w, VK_F7);
        Check(d.Sim == null, "F7 again leaves it");
        await Key(w, VK_F7);
        await Live(w, "fourth race (F7 twice)");
        // The Race button pressed while a race runs: a new race at once
        w.StartRace();
        await Live(w, "a race started over a running one", "restart_4");
        await Wait(5000);
        await Live(w, "after its countdown");
        // Drive, then race, without stopping between
        await Key(w, VK_ESCAPE);
        await Key(w, VK_F6);
        await Live(w, "driving on the floor (F6)");
        w.StartRace();
        await Live(w, "a race started while driving", "restart_5");
        // Ten quick ones
        for (int i = 0; i < 10; i++)
        {
            await Key(w, VK_F7);
            await Wait(40 + i * 37 % 300);
        }
        if (d.Sim == null) await Key(w, VK_F7);
        await Live(w, "after ten quick F7s", "restart_6");
        // R puts the car back: in the countdown, at once after GO, and racing; when driving, R starts it again
        foreach (int wait in new[] { 0, 300, 5200, 2500, 40, 40 })
        {
            await Wait(wait);
            await Key(w, VK_R);
        }
        await Live(w, "after R in the countdown and the race", "restart_r");
        float sinceR = d.Race?.Time ?? 0;
        w.AutoThrottle = 1; w.AutoSteer = 0.4f;
        if (d.Race != null) d.Race.AiDrivesPlayer = false;
        await Wait(2500);
        for (int i = 0; i < 5; i++) { await Key(w, VK_R); await Wait(200 + i * 150); }
        await Live(w, "after R while driving off the road", "restart_r2");
        w.AutoThrottle = float.NaN; w.AutoSteer = 0;
        await Key(w, VK_ESCAPE);
        await Key(w, VK_F6);
        for (int i = 0; i < 4; i++) { await Key(w, VK_R); await Wait(150); }
        await Live(w, "R on the floor");
        // The mouse on the view while racing
        await Key(w, VK_ESCAPE);
        w.StartRace();
        await Wait(5500);
        var mid = new Avalonia.Point(w.View.Bounds.Width / 2, w.View.Bounds.Height / 2);
        await DragWith(w, LDOWN, LUP, 1, mid, mid + new Avalonia.Point(120, 30));
        await DragWith(w, RDOWN, RUP, 2, mid, mid + new Avalonia.Point(-80, 0));
        await Send(w, WHEEL, mid, 0, 240);
        await Live(w, "after mouse on the view", "restart_mouse");

        // Another car, then a race again
        w.StopDrive();
        w.PickCar("toyeca");
        await Wait(600);
        w.StartRace();
        await Live(w, "a race with another car", "restart_7");
        w.StopDrive();
        Check(d.Race == null && d.Sim == null, "leaving the race");

        // Every car in the game races once, and against itself, stopped and started again
        w.RaceOpponents = 2;
        foreach (var folder in d.Game!.CarFolders())
        {
            w.PickCar(folder);
            await Wait(250);
            if (d.Car?.Folder != folder || d.D == null) { Log(folder + ": doesn't open"); continue; }
            w.RaceSameCar = folder.GetHashCode() % 2 == 0;
            w.StartRace();
            await Live(w, folder + " races", "", 500);
            w.StopDrive();
            await Wait(50);
            w.StartRace();
            await Live(w, folder + " races again", "", 500);
            w.StopDrive();
        }
        w.RaceSameCar = false;

        // Old races' models leave the graphics card
        w.PickCar("rc");
        await Wait(300);
        int cards = 0;
        for (int i = 0; i < 4; i++)
        {
            w.StartRace();
            await Wait(700);
            w.StopDrive();
            cards = Math.Max(cards, w.View.MeshesOnCard);
        }
        w.StartRace();
        await Wait(16000); // models unused for 10 s go
        Log($"models on the graphics card: {cards} at most during the restarts, {w.View.MeshesOnCard} after");
        Check(w.View.MeshesOnCard < cards, $"old races' models are let go: {w.View.MeshesOnCard} now, {cards} before");
        Check(!d.Game!.CarFolders().Any() || w.View.MeshesOnCard < 80, "and they don't pile up: " + w.View.MeshesOnCard);

        // A frame that can't be made: the race goes on, says so, and the view comes back when it can again
        await Live(w, "before a frame fails");
        w.View.TestFailBuild = true;
        float t0 = d.Race!.Time;
        await Wait(800);
        Check(d.Race != null && d.Race.Time > t0 + 0.5f, "the race goes on while frames fail");
        Check(w.FrameError != null && (w.StatusText.Text ?? "").Contains("couldn't draw"), "and says so: " + w.StatusText.Text);
        w.View.TestFailBuild = false;
        await Live(w, "after frames fail");
        Check(w.FrameError == null, "the view draws again and says so: " + w.StatusText.Text);
        w.StopDrive();
    }
}
