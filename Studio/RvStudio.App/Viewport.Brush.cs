using System.Numerics;
using Avalonia;
using Avalonia.Input;
using RvStudio.Core;

namespace RvStudio.App;

// The brush that paints colours and see-through onto the corners of the part under the mouse
public sealed partial class Viewport
{
    /// <summary>Where the mouse meets the car: in the model's own space, and how big one of the car's units is there</summary>
    readonly record struct BrushHit(Selection Part, Prm Mesh, Matrix4x4 World, Vector3 At, Vector3 Normal, float Scale);

    /// <summary>This part's file is used by other cars: ask, then paint again</summary>
    public event Action<string, string>? BrushNeedsPermission;

    BrushHit? brushAt;
    List<Vector3> brushUnder = new();   // the corners the brush would change, on the car
    Vector3 brushLast;
    Point brushFrom;
    CornerBrush brushNow;

    public bool Painting => drag == Drag.Brush;
    /// <summary>How many corners the brush reaches where it is now</summary>
    public int BrushReach => brushUnder.Count;

    BrushHit? HitForBrush(Point pos)
    {
        if (doc.D is not { } d) return null;
        var (o, dir) = Ray(pos);
        float best = float.MaxValue;
        BrushHit? found = null;
        foreach (var part in CarPose.Build(d, null))
        {
            var sel = SelOf(part);
            if (doc.Hidden.Contains(sel) || doc.Model(part.Slot) is not { } m || !Matrix4x4.Invert(part.World, out var inv)) continue;
            var lo = Vector3.Transform(o, inv);
            var ld = Vector3.TransformNormal(dir, inv);
            float scale = ld.Length();
            if (scale < 1e-6f) continue;
            ld /= scale;
            int face = -1; float near = float.MaxValue;
            for (int i = 0; i < m.Faces.Length; i++)
            {
                var f = m.Faces[i];
                for (int t = 0; t < (f.IsQuad ? 2 : 1); t++)
                {
                    float hit = RayTri(lo, ld, m.Verts[f.V0].Pos, m.Verts[t == 0 ? f.V1 : f.V2].Pos, m.Verts[t == 0 ? f.V2 : f.V3].Pos);
                    if (hit <= 0 || hit >= near) continue;
                    // What faces away isn't drawn, so it isn't painted
                    if ((f.Flags & FaceFlags.DoubleSided) == 0 && Vector3.Dot(NormalOf(m, i), ld) > 0.02f) continue;
                    near = hit; face = i;
                }
            }
            if (face < 0) continue;
            var at = lo + ld * near;
            float dist = (Vector3.Transform(at, part.World) - o).Length();
            if (dist < best) { best = dist; found = new BrushHit(sel, m, part.World, at, NormalOf(m, face), scale); }
        }
        return found;
    }

    readonly Dictionary<Prm, (PrmVertex[] Verts, Vector3[] Normals)> faceNormals = new();
    Vector3 NormalOf(Prm m, int face)
    {
        // Painting doesn't move anything: the same vertices have the same directions
        if (!faceNormals.TryGetValue(m, out var n) || n.Verts != m.Verts || n.Normals.Length != m.Faces.Length)
        {
            if (faceNormals.Count > 60) faceNormals.Clear();
            faceNormals[m] = n = (m.Verts, Shader.CornerNormals(m, ShadeSmooth.Faces).Select(x => x[0]).ToArray());
        }
        return n.Normals[face];
    }

    static CornerBrush With(CornerBrush b, KeyModifiers mods) =>
        mods.HasFlag(KeyModifiers.Shift) ? CornerPaint.IsAlpha(b) ? CornerBrush.SoftenAlpha : CornerBrush.Soften
        : mods.HasFlag(KeyModifiers.Control) ? CornerPaint.Opposite(b) : b;

    /// <summary>The left button with a brush in hand. False when there's nothing under it: then it turns the view</summary>
    bool BrushPress(Point pos)
    {
        if (HitForBrush(pos) is not { } h) return false;
        drag = Drag.None;
        if (!doc.CanEditVertices(h.Part)) { Status?.Invoke(h.Part.Label + " can't be painted"); return true; }
        if (doc.PaintShared(h.Part) is { } shared) { BrushNeedsPermission?.Invoke(shared.Rel, shared.Why); return true; }
        // Painting doesn't change what's selected, except while vertices are edited: then it stays on that part
        if (doc.VertexMode && h.Part != doc.VertexPart) { Status?.Invoke("Painting keeps to " + doc.VertexPart.Label + " while its vertices are edited. Tab: back to whole parts"); return true; }
        if (!doc.VertexMode) doc.Select(h.Part);
        brushNow = With(doc.Brush!.Value, pressMods);
        if (doc.BeginStroke(h.Part, CornerPaint.IsAlpha(brushNow)) is { } why) { Status?.Invoke(why); return true; }
        drag = Drag.Brush;
        brushFrom = pos;
        Touch(h);
        BrushMark(h);
        Redraw();
        return true;
    }

    void Touch(BrushHit h)
    {
        brushLast = h.At;
        doc.StrokeDab(new CornerDab(h.At, h.Normal, doc.BrushSize * h.Scale, doc.BrushStrength, brushNow, doc.BrushInk));
    }

    void BrushMove(Point p)
    {
        // A quick stroke leaves no gaps: along the way there, a touch every quarter of the brush
        double dx = p.X - brushFrom.X, dy = p.Y - brushFrom.Y;
        int steps = Math.Clamp((int)(Math.Sqrt(dx * dx + dy * dy) / 5), 1, 16);
        BrushHit? last = null;
        for (int i = 1; i <= steps; i++)
        {
            if (HitForBrush(new Point(brushFrom.X + dx * i / steps, brushFrom.Y + dy * i / steps)) is not { } h) { last = null; continue; }
            last = h;
            if (h.Part != doc.StrokePart) continue; // a stroke stays on the part it began on
            if ((h.At - brushLast).Length() >= doc.BrushSize * h.Scale * 0.25f) Touch(h);
        }
        brushFrom = p;
        if (last is { } l) BrushMark(l); else { brushAt = null; brushUnder.Clear(); }
        Redraw();
    }

    void BrushHover(Point p)
    {
        SetHover(new Selection(SelKind.None));
        bool was = brushAt != null;
        if (HitForBrush(p) is { } h)
        {
            BrushMark(h);
            Cursor = new Cursor(StandardCursorType.Cross);
            ShowTip(BrushName(doc.Brush!.Value) + ": " + h.Part.Label, p);
            Redraw();
            return;
        }
        brushAt = null;
        brushUnder.Clear();
        Cursor = Cursor.Default;
        ShowTip(null);
        if (was) Redraw();
    }

    void BrushMark(BrushHit h)
    {
        brushAt = h;
        brushUnder = doc.VertexMode && h.Part != doc.VertexPart || !doc.CanEditVertices(h.Part) || doc.Painter(h.Part) is not { } paint ? new()
            : paint.Under(h.At, h.Normal, doc.BrushSize * h.Scale).Select(v => Vector3.Transform(v, h.World)).ToList();
    }

    public static string BrushName(CornerBrush b) => b switch
    {
        CornerBrush.Darken => "Darken", CornerBrush.Lighten => "Lighten", CornerBrush.Tint => "Tint", CornerBrush.Colour => "Colour",
        CornerBrush.Soften => "Soften", CornerBrush.Clearer => "More see-through", CornerBrush.Solider => "More solid", _ => "Soften see-through"
    };

    public void BrushResize(float f)
    {
        doc.BrushSize = Math.Clamp(doc.BrushSize * f, 1, 60);
        if (brushAt is { } h) BrushMark(h);
        Status?.Invoke($"Brush size {doc.BrushSize:0.#}");
        doc.Touch();
        Redraw();
    }

    /// <summary>Esc while painting: the stroke never was</summary>
    public void CancelStroke()
    {
        drag = Drag.None;
        doc.CancelStroke();
        Redraw();
    }

    // The brush's ring on the surface, and a dot on each corner it would change
    void AddBrush(Frame f)
    {
        if (brushAt is not { } h) return;
        var n = Vector3.TransformNormal(h.Normal, h.World);
        n = n.LengthSquared() < 1e-9f ? -Vector3.UnitY : Vector3.Normalize(n);
        var a = Vector3.Normalize(Vector3.Cross(n, Math.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var b = Vector3.Cross(n, a);
        var at = Vector3.Transform(h.At, h.World);
        uint ring = Rgb(Look.ViewLine), dot = Mark(255, 220, 60);
        Ring(f.Overlay, at, a, b, doc.BrushSize, ring, 40);
        var (r, u) = CameraAxes();
        float s = Distance * 0.004f;
        foreach (var p in brushUnder)
        {
            Line(f.Overlay, p - r * s, p + u * s, dot); Line(f.Overlay, p + u * s, p + r * s, dot);
            Line(f.Overlay, p + r * s, p - u * s, dot); Line(f.Overlay, p - u * s, p - r * s, dot);
        }
    }
}
