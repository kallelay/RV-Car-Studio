using System.Numerics;

namespace RvStudio.Core;

/// <summary>What a brush does to the corners under it. The last three are about see-through, the others about colour</summary>
public enum CornerBrush { Darken, Lighten, Tint, Colour, Soften, Clearer, Solider, SoftenAlpha }

/// <summary>One touch of the brush, in the model's own space: kept so the farther LODs get the same strokes</summary>
public readonly record struct CornerDab(Vector3 At, Vector3 Normal, float Radius, float Strength, CornerBrush Brush, uint Ink);

/// <summary>
/// Colours and see-through painted by hand onto the corners of a model's polygons (ARGB in each .prm polygon).
/// The game only looks at a corner's alpha when the polygon is marked translucent, and many files hold any number there
/// when it isn't. So alpha reads as solid on an unmarked polygon, and the mark comes and goes with the painting.
/// </summary>
public sealed class CornerPaint
{
    readonly Prm m;
    readonly int[] weld;                 // vertex -> place: vertices at one spot count as one
    readonly Vector3[] place;            // where each place is
    readonly HashSet<int>[] near;        // places joined to it by an edge
    readonly List<(int Face, int Corner)>[] at;   // the corners at each place
    readonly Vector3[] normals;          // of each polygon, outwards
    readonly HashSet<int>? only;         // places that may change, null: all
    readonly bool wholeFaces;            // only polygons with all their corners in "only"

    public static bool IsAlpha(CornerBrush b) => b is CornerBrush.Clearer or CornerBrush.Solider or CornerBrush.SoftenAlpha;

    /// <summary>What Ctrl makes of a brush</summary>
    public static CornerBrush Opposite(CornerBrush b) => b switch
    {
        CornerBrush.Darken => CornerBrush.Lighten, CornerBrush.Lighten => CornerBrush.Darken,
        CornerBrush.Clearer => CornerBrush.Solider, CornerBrush.Solider => CornerBrush.Clearer,
        _ => b
    };

    public CornerPaint(Prm model, IEnumerable<int>? onlyVertices = null, bool wholeFaces = false)
    {
        m = model;
        this.wholeFaces = wholeFaces && onlyVertices != null;
        weld = new int[m.Verts.Length];
        var found = new Dictionary<(int, int, int), int>();
        var places = new List<Vector3>();
        for (int i = 0; i < weld.Length; i++)
        {
            var p = m.Verts[i].Pos;
            var key = ((int)MathF.Round(p.X * 50), (int)MathF.Round(p.Y * 50), (int)MathF.Round(p.Z * 50));
            if (!found.TryGetValue(key, out weld[i])) { found[key] = weld[i] = places.Count; places.Add(p); }
        }
        place = places.ToArray();
        near = new HashSet<int>[place.Length];
        at = new List<(int, int)>[place.Length];
        for (int i = 0; i < place.Length; i++) { near[i] = new(); at[i] = new(); }
        for (int i = 0; i < m.Faces.Length; i++)
        {
            var f = m.Faces[i];
            for (int k = 0; k < f.Corners; k++)
            {
                int a = weld[f.Index(k)], b = weld[f.Index((k + 1) % f.Corners)];
                at[a].Add((i, k));
                if (a != b) { near[a].Add(b); near[b].Add(a); }
            }
        }
        normals = Shader.CornerNormals(m, ShadeSmooth.Faces).Select(n => n[0]).ToArray();
        if (onlyVertices != null) only = onlyVertices.Where(i => i >= 0 && i < weld.Length).Select(i => weld[i]).ToHashSet();
    }

    /// <summary>The same limits on another LOD: a vertex there may change when the nearest one here may</summary>
    public CornerPaint ForLod(Prm lod)
    {
        if (only == null) return new CornerPaint(lod);
        var ok = new List<int>();
        for (int i = 0; i < lod.Verts.Length; i++)
        {
            int best = -1; float d = float.MaxValue;
            for (int k = 0; k < place.Length; k++)
                if ((place[k] - lod.Verts[i].Pos).LengthSquared() is var q && q < d) { d = q; best = k; }
            if (only.Contains(best)) ok.Add(i);
        }
        return new CornerPaint(lod, ok, wholeFaces);
    }

    /// <summary>The polygon's direction, outwards</summary>
    public Vector3 Normal(int face) => normals[face];

    bool May(int face, int corner)
    {
        if (only == null) return true;
        var f = m.Faces[face];
        if (!wholeFaces) return only.Contains(weld[f.Index(corner)]);
        for (int k = 0; k < f.Corners; k++) if (!only.Contains(weld[f.Index(k)])) return false;
        return true;
    }

    IEnumerable<(int Face, int Corner)> Allowed()
    {
        for (int i = 0; i < m.Faces.Length; i++)
            for (int k = 0; k < m.Faces[i].Corners; k++)
                if (May(i, k)) yield return (i, k);
    }

    // ------------------------------ one corner ------------------------------

    /// <summary>A corner's alpha as the game takes it: solid unless the polygon is marked translucent</summary>
    public static int AlphaOf(PrmFace f, int corner) => (f.Flags & FaceFlags.Translucent) != 0 ? (int)(f.Colors[corner] >> 24) : 255;

    static void PutAlpha(PrmFace f, int corner, int a)
    {
        a = Math.Clamp(a, 0, 255);
        if (AlphaOf(f, corner) == a) return;
        if ((f.Flags & FaceFlags.Translucent) == 0)
        {
            // Whatever the file had there meant nothing until now
            for (int k = 0; k < 4; k++) f.Colors[k] |= 0xFF000000;
            f.Flags |= FaceFlags.Translucent;
        }
        f.Colors[corner] = (f.Colors[corner] & 0xFFFFFF) | (uint)a << 24;
        // All solid again: an ordinary polygon, drawn with the others. One that adds its light keeps its mark
        if (a == 255 && (f.Flags & FaceFlags.Additive) == 0)
        {
            for (int k = 0; k < f.Corners; k++) if (f.Colors[k] >> 24 != 255) return;
            f.Flags &= ~FaceFlags.Translucent;
        }
    }

    static Vector3 Rgb(uint c) => new((c >> 16) & 255, (c >> 8) & 255, c & 255);

    static void PutRgb(PrmFace f, int corner, Vector3 c)
    {
        static uint B(float v) => (uint)Math.Clamp((int)MathF.Round(v), 0, 255);
        f.Colors[corner] = (f.Colors[corner] & 0xFF000000) | B(c.X) << 16 | B(c.Y) << 8 | B(c.Z);
    }

    // Part of the way, at least one step, so a light brush gets there in the end
    static float Go(float from, float to, float t)
    {
        float d = to - from;
        if (Math.Abs(d) < 0.5f || t <= 0) return from;
        float step = Math.Abs(d) * Math.Min(t, 1);
        return from + Math.Sign(d) * Math.Min(Math.Abs(d), Math.Max(1, step));
    }

    static Vector3 Go(Vector3 from, Vector3 to, float t) => new(Go(from.X, to.X, t), Go(from.Y, to.Y, t), Go(from.Z, to.Z, t));

    /// <summary>A colour as bright as the one it goes over: the light and dark stay</summary>
    static Vector3 TintOf(Vector3 over, uint ink)
    {
        var c = Rgb(ink);
        float top = Math.Max(c.X, Math.Max(c.Y, c.Z));
        if (top < 1) { c = Vector3.One; top = 1; }
        return c / top * Math.Max(over.X, Math.Max(over.Y, over.Z));
    }

    // Halfway between two hues is darker than both: back to the brightness it had
    static Vector3 AsBright(Vector3 c, Vector3 was)
    {
        float top = Math.Max(c.X, Math.Max(c.Y, c.Z));
        return top < 1 ? c : c * (Math.Max(was.X, Math.Max(was.Y, was.Z)) / top);
    }

    // ------------------------------ the brush ------------------------------

    /// <summary>How much each place gets from a touch of the brush. Never nothing: between far corners the nearest takes it</summary>
    Dictionary<int, float> Reach(Vector3 p, Vector3 normal, float radius)
    {
        var r = new Dictionary<int, float>();
        int best = -1; float bestD = float.MaxValue;
        for (int i = 0; i < place.Length; i++)
        {
            if (at[i].Count == 0 || only != null && !only.Contains(i)) continue;
            float d = (place[i] - p).Length();
            if (d >= bestD && d >= radius) continue;
            if (!at[i].Any(c => Faces(c.Face, normal) && May(c.Face, c.Corner))) continue;
            if (d < bestD) { bestD = d; best = i; }
            if (d < radius) { float q = 1 - d * d / (radius * radius); r[i] = q * q; }
        }
        if (r.Count == 0 && best >= 0) r[best] = 1;
        return r;
    }

    // The far side of a thin part isn't under the brush
    bool Faces(int face, Vector3 normal) => Vector3.Dot(normals[face], normal) > -0.2f;

    /// <summary>The places a touch would change, for the view to mark</summary>
    public List<Vector3> Under(Vector3 p, Vector3 normal, float radius) => Reach(p, normal, radius).Keys.Select(i => place[i]).ToList();

    public void Dab(CornerDab d)
    {
        var reach = Reach(d.At, d.Normal, d.Radius);
        // Softening looks at the neighbours as they were before this touch
        Dictionary<int, Vector4>? around = null;
        if (d.Brush is CornerBrush.Soften or CornerBrush.SoftenAlpha)
            around = reach.Keys.ToDictionary(i => i, Around);
        foreach (var (i, w) in reach)
            foreach (var (face, k) in at[i])
            {
                if (!Faces(face, d.Normal) || !May(face, k)) continue;
                var f = m.Faces[face];
                float t = w * d.Strength;
                var c = Rgb(f.Colors[k]);
                // See-through goes in even steps, so Solid takes back what See-through did
                switch (d.Brush)
                {
                    case CornerBrush.Darken: PutRgb(f, k, Go(c, Vector3.Zero, t)); break;
                    case CornerBrush.Lighten: PutRgb(f, k, Go(c, new Vector3(255), t)); break;
                    case CornerBrush.Tint: PutRgb(f, k, AsBright(Go(c, TintOf(c, d.Ink), t), c)); break;
                    case CornerBrush.Colour: PutRgb(f, k, Go(c, Rgb(d.Ink), t)); break;
                    case CornerBrush.Soften: PutRgb(f, k, Go(c, new Vector3(around![i].X, around[i].Y, around[i].Z), t)); break;
                    case CornerBrush.Clearer: PutAlpha(f, k, Clean(AlphaOf(f, k), AlphaOf(f, k) - 128 * t)); break;
                    case CornerBrush.Solider: PutAlpha(f, k, Clean(0, AlphaOf(f, k) + Math.Max(4, 128 * t))); break;
                    case CornerBrush.SoftenAlpha: PutAlpha(f, k, Clean(AlphaOf(f, k), Go(AlphaOf(f, k), around![i].W, t))); break;
                }
            }
    }

    // The last few steps before solid can't be seen, but would leave the polygon marked see-through: solid then.
    // Not for a corner on its way down from a value like that
    static int Clean(int from, float a) => a > 251 && (from == 255 || a > from) ? 255 : (int)MathF.Round(a);

    // The average of a place and the places next to it
    Vector4 Around(int i)
    {
        var sum = Here(i); int n = 1;
        foreach (var o in near[i]) { sum += Here(o); n++; }
        return sum / n;
    }

    Vector4 Here(int i)
    {
        var sum = Vector4.Zero;
        foreach (var (face, k) in at[i])
        {
            var f = m.Faces[face];
            sum += new Vector4(Rgb(f.Colors[k]), AlphaOf(f, k));
        }
        return at[i].Count == 0 ? sum : sum / at[i].Count;
    }

    // ------------------------------ exact values, and fades ------------------------------

    public int SetColour(uint rgb)
    {
        int n = 0;
        foreach (var (i, k) in Allowed()) { PutRgb(m.Faces[i], k, Rgb(rgb)); n++; }
        return n;
    }

    public int SetAlpha(int alpha)
    {
        int n = 0;
        foreach (var (i, k) in Allowed()) { PutAlpha(m.Faces[i], k, alpha); n++; }
        return n;
    }

    public enum FadeKind { Shade, Colour, Alpha }

    /// <summary>How far the corners that may change reach along a direction</summary>
    public (float Lo, float Hi) Span(Vector3 along)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var (i, k) in Allowed())
        {
            float d = Vector3.Dot(m.Verts[m.Faces[i].Index(k)].Pos, along);
            lo = Math.Min(lo, d); hi = Math.Max(hi, d);
        }
        return (lo, hi);
    }

    /// <summary>
    /// From one amount to another along a direction (0 to 1 each). Shade: times the brightness it has.
    /// Colour: how much of the ink. Alpha: how solid.
    /// </summary>
    public int Fade(FadeKind kind, Vector3 along, (float Lo, float Hi) span, float from, float to, uint ink = 0)
    {
        int n = 0;
        foreach (var (i, k) in Allowed())
        {
            var f = m.Faces[i];
            float t = span.Hi - span.Lo < 1e-4f ? 0 : Math.Clamp((Vector3.Dot(m.Verts[f.Index(k)].Pos, along) - span.Lo) / (span.Hi - span.Lo), 0, 1);
            float v = from + (to - from) * t;
            var c = Rgb(f.Colors[k]);
            switch (kind)
            {
                case FadeKind.Shade: PutRgb(f, k, c * v); break;
                case FadeKind.Colour: PutRgb(f, k, Vector3.Lerp(c, Rgb(ink), Math.Clamp(v, 0, 1))); break;
                default: PutAlpha(f, k, (int)MathF.Round(v * 255)); break;
            }
            n++;
        }
        return n;
    }

    /// <summary>What the corners hold now: the average colour and alpha, and whether they differ</summary>
    public (int Count, uint Colour, int Alpha, bool ColoursDiffer, bool AlphasDiffer) Read()
    {
        var sum = Vector4.Zero; int n = 0; uint c0 = 0; int a0 = 0; bool cd = false, ad = false;
        foreach (var (i, k) in Allowed())
        {
            var f = m.Faces[i];
            uint c = f.Colors[k] & 0xFFFFFF; int a = AlphaOf(f, k);
            if (n == 0) { c0 = c; a0 = a; } else { cd |= c != c0; ad |= a != a0; }
            sum += new Vector4(Rgb(c), a);
            n++;
        }
        if (n == 0) return default;
        sum /= n;
        return (n, (uint)MathF.Round(sum.X) << 16 | (uint)MathF.Round(sum.Y) << 8 | (uint)MathF.Round(sum.Z), (int)MathF.Round(sum.W), cd, ad);
    }
}
