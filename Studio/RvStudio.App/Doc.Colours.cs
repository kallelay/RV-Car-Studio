using System.Numerics;
using RvStudio.Core;

namespace RvStudio.App;

/// <summary>
/// Painting colours and see-through onto the corners of a model: a brush in the view, exact values and fades.
/// With vertices picked only their corners change, else the whole part. The farther LODs follow, undo takes it back.
/// </summary>
public sealed partial class Doc
{
    public CornerBrush? Brush { get; private set; }
    public float BrushSize = 10, BrushStrength = 0.35f;
    public uint BrushInk = 0xD7263D;
    public bool BrushBothSides, WholeFacesOnly;
    public event Action? BrushChanged;
    /// <summary>Asked before painting starts: a reason not to, or null</summary>
    public Func<string?>? BeforePainting;

    public void SetBrush(CornerBrush? b)
    {
        if (Brush == b) return;
        EndStroke();
        Brush = b;
        BrushChanged?.Invoke();
    }

    /// <summary>The picked vertices, when this part's are being edited: painting keeps to them. Null: all of it</summary>
    HashSet<int>? PaintLimit(Selection part) => VertexMode && part == VertexPart && PickedVerts.Count > 0 ? PickedVerts : null;

    // Which corners meet where is worked out once per model: painting changes colours, not places
    readonly Dictionary<Prm, (PrmVertex[] Verts, int Picked, bool Whole, CornerPaint Paint)> painters = new();

    public CornerPaint? Painter(Selection part)
    {
        if (part.Kind == SelKind.HullPart || VertexTarget(part).Model is not { } m) return null;
        var limit = PaintLimit(part);
        int key = 0;
        if (limit != null) { key = 1 + limit.Count; foreach (var i in limit) key = unchecked(key + (i + 1) * (i + 7919) * 31); } // in any order
        if (painters.TryGetValue(m, out var p) && p.Verts == m.Verts && p.Picked == key && p.Whole == WholeFacesOnly) return p.Paint;
        if (painters.Count > 40) painters.Clear();
        var made = new CornerPaint(m, limit, WholeFacesOnly);
        painters[m] = (m.Verts, key, WholeFacesOnly, made);
        return made;
    }

    /// <summary>The file a part's model is in, when other cars need it too, and who. Null: go ahead</summary>
    public (string Rel, string Why)? PaintShared(Selection part)
    {
        if (D is not { } d) return null;
        int slot = SlotOf(part, part.Index);
        return slot is >= 0 and < 19 && SharedProblem(d.Models[slot]) is { } why ? (d.Models[slot], why) : null;
    }

    // ------------------------------ strokes ------------------------------

    CornerPaint? stroke;
    Prm? strokeModel;
    string strokeLabel = "";
    readonly List<CornerDab> strokeDabs = new();
    int strokeDepth;
    public bool Stroking => stroke != null;
    public Selection StrokePart { get; private set; }

    /// <summary>A stroke starts on this part; a reason when it can't</summary>
    public string? BeginStroke(Selection part, bool alpha)
    {
        EndStroke();
        if (BeforePainting?.Invoke() is { } why) return why;
        if (VertexTarget(part).Model is not { } m || Painter(part) is not { } p) return part.Label + " can't be painted";
        EndGesture();
        InGesture = true;
        stroke = p;
        strokeModel = m;
        StrokePart = part;
        strokeDepth = UndoDepth;
        strokeLabel = (alpha ? "See-through: " : "Corner colours: ") + part.Label;
        return null;
    }

    /// <summary>One touch, in the model's own space</summary>
    public void StrokeDab(CornerDab dab)
    {
        if (stroke == null || strokeModel is not { } m) return;
        Edit(strokeLabel, () =>
        {
            Remember(strokeLabel, m, true);
            Put(dab);
            if (BrushBothSides && Math.Abs(dab.At.X) > 0.01f)
                Put(dab with { At = dab.At with { X = -dab.At.X }, Normal = dab.Normal with { X = -dab.Normal.X } });
            DirtyModels.Add(m);
            ModelVersion++;
        });
        void Put(CornerDab d) { stroke!.Dab(d); strokeDabs.Add(d); }
    }

    public void EndStroke()
    {
        if (stroke is not { } p) return;
        if (strokeModel is { OtherLods: not null } m && strokeDabs.Count > 0)
        {
            var dabs = strokeDabs.ToList();
            m.ForOtherLods(l => { var lp = p.ForLod(l); foreach (var d in dabs) lp.Dab(d); });
        }
        ForgetStroke();
        EndGesture();
        Changed?.Invoke();
    }

    /// <summary>Esc during a stroke: as if it never was</summary>
    public void CancelStroke()
    {
        if (stroke == null) return;
        ForgetStroke();
        CancelTo(strokeDepth);
    }

    void ForgetStroke() { stroke = null; strokeModel = null; strokeDabs.Clear(); }

    // ------------------------------ exact values and fades, on what's selected ------------------------------

    /// <summary>A change to the selected part's corners (the picked vertices' when there are some). Says how many, or why not</summary>
    string PaintSelected(string label, Func<CornerPaint, int> change)
    {
        EndStroke();
        if (BeforePainting?.Invoke() is { } why) return why;
        if (VertexTarget(Sel).Model is not { } m || Painter(Sel) is not { } p) return "Click a part of the car first";
        if (p.Read().Count == 0) return WholeFacesOnly ? "No polygon has all its corners picked" : "Nothing picked to paint";
        int n = 0;
        label += ": " + Sel.Label;
        EndGesture();
        Edit(label, () =>
        {
            Remember(label, m, true);
            n = change(p);
            m.ForOtherLods(l => change(p.ForLod(l)));
            DirtyModels.Add(m);
            ModelVersion++;
        });
        EndGesture();
        return $"{n} corners of {Sel.Label} changed" + (PaintLimit(Sel) != null ? " (the picked vertices)" : "") + ". Undo takes it back, Save keeps it";
    }

    public string PaintColour(uint rgb) => PaintSelected("Corner colour", p => p.SetColour(rgb));
    public string PaintAlpha(int alpha) => PaintSelected("See-through", p => p.SetAlpha(alpha));

    /// <summary>A fade along a direction of the car, from its start to its end</summary>
    public string PaintFade(CornerPaint.FadeKind kind, Vector3 along, float from, float to, uint ink)
    {
        var (_, world) = VertexTarget(Sel);
        if (!Matrix4x4.Invert(world, out var inv)) return "This part can't be painted";
        // The part may stand turned on the car: the direction as its model sees it
        var local = Vector3.Normalize(Vector3.TransformNormal(along, inv));
        (float, float)? span = null; // the farther LODs fade over the same stretch
        return PaintSelected("Fade", p => p.Fade(kind, local, span ??= p.Span(local), from, to, ink));
    }

    // ------------------------------ undo ------------------------------

    static (uint[] Colours, FaceFlags[] Flags) PaintOf(Prm m)
    {
        var c = new uint[m.Faces.Length * 4];
        var f = new FaceFlags[m.Faces.Length];
        for (int i = 0; i < f.Length; i++) { Array.Copy(m.Faces[i].Colors, 0, c, i * 4, 4); f[i] = m.Faces[i].Flags; }
        return (c, f);
    }

    static void PutPaint(Prm m, (uint[] Colours, FaceFlags[] Flags) p)
    {
        if (p.Flags.Length != m.Faces.Length) return;
        for (int i = 0; i < p.Flags.Length; i++) { Array.Copy(p.Colours, i * 4, m.Faces[i].Colors, 0, 4); m.Faces[i].Flags = p.Flags[i]; }
    }

    // ------------------------------ auto shade ------------------------------

    UndoState? shading;

    /// <summary>Auto shade's undo step, taken before its first colours. Null once it's undone, or painting went on from there</summary>
    public object? ShadingStep => shading != null && undo.Contains(shading) ? shading : null;

    /// <summary>Auto shade carries on in the same step: nothing else was changed since</summary>
    public bool ShadingOnTop => shading != null && undo.Count > 0 && undo.Peek() == shading;

    public void BeginShading(IEnumerable<Prm> models)
    {
        EndStroke();
        EndGesture();
        var all = models.ToList();
        Edit("Shade", () => { foreach (var m in all) Remember("Shade", m, true); });
        EndGesture();
        shading = undo.Peek();
    }

    public void EndShading() => shading = null;

    /// <summary>Back to the colours from before auto shade. What was changed since stays. False: there's nothing to go back to</summary>
    public bool ShadingBack()
    {
        if (ShadingStep == null || shading is not { } was) return false;
        shading = null;
        if (undo.Peek() == was) { Undo(); return true; }
        EndGesture();
        Edit("Shading as it was", () =>
        {
            foreach (var x in was.Models)
            {
                Remember("Shading as it was", x.Model, true);
                var old = x.Model.Copy();
                if (x.Paint is { } p && p.Flags.Length == old.Faces.Length)
                    for (int i = 0; i < old.Faces.Length; i++) Array.Copy(p.Colours, i * 4, old.Faces[i].Colors, 0, 4);
                old.OtherLods = x.Lods;
                x.Model.TakeColours(old);
                DirtyModels.Add(x.Model);
            }
            ModelVersion++;
        });
        EndGesture();
        return true;
    }
}
