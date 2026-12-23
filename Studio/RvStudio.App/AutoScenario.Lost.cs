using System.Numerics;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using RvStudio.Core;

namespace RvStudio.App;

// Part of --keep: changes that used to get lost on the way to the file (undo after a save, shading put back, the file
// typed in, a model slot changed, a car renamed), and settings of tools that got in undo's way
public static partial class AutoScenario
{
    static T? RowOf<T>(ILogical root, string label) where T : Control =>
        root.GetLogicalDescendants().OfType<Grid>()
            .Where(g => g.Children.Count > 1 && g.Children[0] is TextBlock t && t.Text == label)
            .SelectMany(g => g.GetLogicalDescendants().OfType<T>()).FirstOrDefault();

    static async Task LostChecks(MainWindow w)
    {
        var d = w.Doc;
        void Clean()
        {
            foreach (var f in new[] { "keepme", "keepme2", "KeepMe2" })
            {
                var p = Path.Combine(d.Game!.CarsDir, f);
                if (Directory.Exists(p)) Directory.Delete(p, true);
            }
        }
        async Task Fresh()
        {
            w.PickCar("toyeca");
            await Wait(200);
            Clean();
            d.ForkCar("keepme", "Keep Me");
            await Wait(300);
        }
        var body = new Selection(SelKind.Body);
        string BodyFile() => d.Game!.Find(d.D!.Models[d.D.BodyModel])!;
        Vector3 OnDisk() => Prm.Load(BodyFile()).Verts[0].Pos;
        Vector3 Here() => d.Model(d.D!.BodyModel)!.Verts[0].Pos;
        bool Near(Vector3 a, Vector3 b) => (a - b).Length() < 0.01f;
        void Turn(float by) { d.Select(body); d.HullFollowsBody = false; d.Rotate(body, Vector3.UnitY, by); d.EndGesture(); }

        // ---- undo after a save: what's shown is what the next save writes ----
        await Fresh();
        var p0 = Here();
        Turn(0.5f);
        var p1 = Here();
        Check(!Near(p0, p1) && d.Modified, "the body turned");
        d.Undo();
        Check(Near(Here(), p0) && !d.Modified, "a model's change undone before any save: nothing to save");
        d.Redo();
        d.Save();
        Check(Near(OnDisk(), p1) && !d.Modified, "saved turned");
        d.Undo();
        Check(Near(Here(), p0) && d.Modified, "undone after the save: that's a change to save");
        d.Save();
        Check(Near(OnDisk(), p0), "and it's saved as it's shown");
        d.Redo();
        Check(Near(Here(), p1) && d.Modified, "redone after a save: a change again");
        d.Save();
        Check(Near(OnDisk(), p1), "saved turned again");

        await Fresh();
        Check(d.Hull is { Spheres.Count: > 0 }, "a hull to try with");
        var s0 = d.Hull!.Spheres[0].Pos;
        d.Move(new Selection(SelKind.HullSphere, 0), new Vector3(4, 0, 0)); d.EndGesture();
        d.Save();
        d.Undo();
        Check(d.Modified, "a hull's change undone after the save: a change to save");
        d.Save();
        Check(Near(Hull.Load(d.Game!.Find(d.D!.Coll)!).Spheres[0].Pos, s0), "and the hull is saved as it's shown");
        int spheres = d.Hull!.Spheres.Count;
        d.AddSphere(new Vector3(1, 2, 3), 5);
        await Wait(100);
        d.Undo();
        await Wait(200);
        Check(d.Hull!.Spheres.Count == spheres && !(d.Sel.Kind == SelKind.HullSphere && d.Sel.Index >= spheres), "an added sphere undone isn't picked any more");

        // ---- shading put back leaves the other changes to save ----
        await Fresh();
        p0 = Here();
        Turn(0.4f);
        p1 = Here();
        var b = d.Model(d.D!.BodyModel)!;
        uint[] Colours() => b.Faces.SelectMany(f => f.Colors).ToArray();
        var c0 = Colours();
        w.Tabs.SelectedIndex = w.ShadeTabIndex;
        await Wait(200);
        w.ShadeSliderDepth.Value = 0.35;
        await Wait(1500);
        Check(!Colours().SequenceEqual(c0), "shaded with the slider");
        w.ShadeUndo();
        Check(Colours().SequenceEqual(c0) && d.Modified, "the shading put back: the body's turn is still to be saved");
        d.Save();
        Check(Near(OnDisk(), p1), "and is saved");

        // ---- undo takes shading back ----
        await Fresh();
        b = d.Model(d.D!.BodyModel)!;
        c0 = Colours();
        w.DoAutoShade(0.45f, 0.55f, 0.85f);
        var c1 = Colours();
        Check(!c1.SequenceEqual(c0), "auto shade");
        d.Undo();
        Check(Colours().SequenceEqual(c0) && !d.Modified, "undo takes auto shade back");
        d.Redo();
        Check(Colours().SequenceEqual(c1) && d.Modified, "redo shades again");
        d.Undo();
        w.ShadeSliderDepth.Value = 0.6;
        await Wait(1500);
        Check(!Colours().SequenceEqual(c0), "shaded with the slider again");
        d.Undo();
        await Wait(1200);
        Check(Colours().SequenceEqual(c0), "undo takes the slider's shading back, and it stays back");
        w.ShadeSliderDepth.Value = 0.8;
        await Wait(1500);
        Check(!Colours().SequenceEqual(c0), "and the slider shades after that");
        d.Undo();
        Check(Colours().SequenceEqual(c0), "one step back again");

        // ---- undone while the shading is still being worked out ----
        await Fresh();
        b = d.Model(d.D!.BodyModel)!;
        c0 = Colours();
        w.ShadeSliderDepth.Value = 0.3;
        await Wait(15);
        d.Undo();
        await Wait(1800);
        Check(Colours().SequenceEqual(c0) && !d.Modified, "undone while it's still shading: the old colours stay");

        // ---- saved in the middle of it ----
        w.ShadeSliderDepth.Value = 0.5;
        await Wait(150);
        d.Save();
        await Wait(1800);
        if (d.Modified) d.Save();
        Check(Prm.Load(BodyFile()).Faces.SelectMany(f => f.Colors).SequenceEqual(Colours()) && !Colours().SequenceEqual(c0), "saved in the middle of shading: the file ends up as what's shown");
        w.ShadeUndo();
        Check(Colours().SequenceEqual(c0) && d.Modified, "the shading put back after a save: a change to save");
        d.Save();
        Check(Prm.Load(BodyFile()).Faces.SelectMany(f => f.Colors).SequenceEqual(c0), "and the file has the old colours again");

        // ---- turned after shading, then only the shading put back ----
        await Fresh();
        b = d.Model(d.D!.BodyModel)!;
        c0 = Colours();
        p0 = Here();
        w.DoAutoShade(0.45f, 0.55f, 0.6f);
        c1 = Colours();
        Turn(0.4f);
        p1 = Here();
        w.ShadeUndo();
        Check(Colours().SequenceEqual(c0) && Near(Here(), p1) && d.Modified, "only the shading is put back, the turn since stays");
        d.Undo();
        Check(Colours().SequenceEqual(c1) && Near(Here(), p1), "undo: shaded again");
        d.Undo();
        d.Undo();
        Check(Colours().SequenceEqual(c0) && Near(Here(), p0) && !d.Modified, "undo twice more: as it was opened");

        // ---- Ctrl+Z in a box ----
        async Task Press(Control on, Avalonia.Input.Key k)
        {
            on.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = k, KeyModifiers = Avalonia.Input.KeyModifiers.Control, Source = on });
            await Wait(150);
        }
        await Fresh();
        w.Tabs.SelectedIndex = w.PropertiesTabIndex;
        await Wait(300);
        var nameBox = RowOf<TextBox>((ILogical)w.Tabs.SelectedItem!, "Name");
        Check(nameBox != null, "the name's box");
        if (nameBox != null)
        {
            var name0 = d.D!.Name;
            nameBox.Focus();
            nameBox.Text = "Typed over";
            await Wait(150);
            Check(d.D.Name == "Typed over", "a name typed reaches the car");
            await Press(nameBox, Avalonia.Input.Key.Z);
            Check(d.D.Name == name0 && nameBox.Text == name0, $"Ctrl+Z in its box: the car and the box have the old name: {d.D.Name}, {nameBox.Text}");
            await Press(nameBox, Avalonia.Input.Key.Y);
            Check(d.D.Name == "Typed over" && nameBox.Text == "Typed over", "Ctrl+Y: both have the new one");
            await Press(nameBox, Avalonia.Input.Key.Z);
        }

        // ---- a copy takes everything along ----
        await Fresh();
        Turn(0.3f);
        p1 = Here();
        d.EditText(d.Car!.PreviewText() + "; comes along\r\n");
        d.ForkCar("keepme2", "Second");
        await Wait(200);
        Check(d.Car.Folder == "keepme2" && Near(OnDisk(), p1) && d.Car.PreviewText().Contains("; comes along") && d.D!.Name == "Second", "a copy has the turned body, the typed line and its new name");
        Check(!Near(Prm.Load(Path.Combine(d.Game!.CarsDir, "keepme", Names.File(BodyFile()))).Verts[0].Pos, p1), "the first car's file isn't touched");

        // ---- parameters.txt typed in ----
        await Fresh();
        Turn(0.3f);
        p1 = Here();
        w.Tabs.SelectedIndex = w.FilesTabIndex;
        await Wait(300);
        var before = d.Car!.PreviewText();
        w.RawText.Focus();
        await Wait(100);
        w.RawText.Text += "; typed at the end\r\n";
        await Wait(1500);
        Check(d.Car.PreviewText().Contains("typed at the end"), "what's typed in the file reaches the car");
        Check(Near(Here(), p1) && d.DirtyModels.Count > 0, "typing in the file keeps the unsaved change of a model");
        d.Undo();
        await Wait(200);
        Check(d.Car.PreviewText() == before, "undo takes back what was typed in the file");
        Check(w.RawText.Text != null && !w.RawText.Text.Contains("typed at the end"), "and the box shows it");
        d.Redo();
        await Wait(200);
        Check(d.Car.PreviewText().Contains("typed at the end"), "redo puts it back");
        w.Save();
        Check(Near(OnDisk(), p1) && File.ReadAllText(d.Car.ParamPath).Contains("typed at the end") && !d.Modified, "both are saved");
        d.Undo();
        Check(d.Modified, "typed text undone after a save: a change to save");
        d.Redo();
        Check(!d.Modified, "and redone: as saved");
        w.View.Focus();
        var top = d.D!.TopSpeed;
        d.Edit("Faster", () => d.D!.TopSpeed = top + 7); d.EndGesture();
        await Wait(200);
        w.RawText.Focus();
        await Wait(200);
        w.RawText.Text += "; more\r\n";
        await Wait(1500);
        Check(Math.Abs(d.D!.TopSpeed - top - 7) < 1e-6 && d.Car.PreviewText().Contains("; more"), $"typing in the file after a change elsewhere keeps that change: {d.D.TopSpeed}, not {top}");
        w.View.Focus();

        // ---- a model slot changed ----
        await Fresh();
        Turn(0.3f);
        p1 = Here();
        w.Tabs.SelectedIndex = w.FilesTabIndex;
        await Wait(300);
        var row = RowOf<TextBox>((ILogical)w.Tabs.SelectedItem!, "Model 17");
        Check(row != null, "the row of slot 17");
        if (row != null) row.Text = "cars\\misc\\Aerial.m";
        await Wait(200);
        Check(d.D!.Models[17] == "cars\\misc\\Aerial.m" && Near(Here(), p1) && d.DirtyModels.Count > 0, "another model slot changed: the body's change is still there");
        d.SetPartModel(new Selection(SelKind.Spinner), d.D.Models[d.D.BodyModel]);
        Check(Near(Here(), p1) && d.DirtyModels.Count > 0, "the body's model given to another part too: its change is still there");
        d.Save();
        Check(Near(OnDisk(), p1), "and is saved");

        // ---- renamed ----
        await Fresh();
        Turn(0.3f);
        p1 = Here();
        await w.RenameTo("keepme2");
        await Wait(300);
        Check(d.Car!.Folder == "keepme2" && Near(Here(), p1), "renamed, the body still turned");
        d.Save();
        Check(Near(OnDisk(), p1) && BodyFile().Contains("keepme2"), "the change is in the renamed car's file");
        Turn(0.2f);
        var p2 = Here();
        d.Save();
        Check(Near(OnDisk(), p2), "and later ones");
        Check(!Directory.Exists(Path.Combine(d.Game!.CarsDir, "keepme")), "the old folder doesn't come back");
        while (d.CanUndo) d.Undo();
        Check(d.D!.TPage.StartsWith("cars\\keepme2\\", StringComparison.OrdinalIgnoreCase), "undo doesn't bring the old folder's paths back: " + d.D.TPage);

        Check(await w.RenameTo("KeepMe2") && d.Car.Folder == "KeepMe2" && Directory.GetDirectories(d.Game!.CarsDir).Any(x => Path.GetFileName(x) == "KeepMe2"), "only its big and small letters changed");
        Check(!await w.RenameTo("con") && !await w.RenameTo("a/b") && d.Car.Folder == "KeepMe2", "bad folder names are refused");
        w.PickCar("rc");
        await Wait(200);
        Check(!await w.RenameTo("keepme2x") && d.Car.Folder == "rc", "the game's own cars aren't renamed: " + w.StatusText.Text);

        // ---- the texture editor's own settings stay out of undo ----
        await Fresh();
        w.OpenUvEditor();
        await Wait(600);
        if (w.TextureEditor is { } te)
        {
            b = d.Model(d.D!.BodyModel)!;
            te.ChoosePart("Body");
            var uv0 = UvKit.Copy(b);
            te.PickAll();
            te.UvEdit("Move UVs", f => UvKit.Move(b, f, new Vector2(0.1f, 0)));
            Check(!UvKit.Copy(b).SequenceEqual(uv0), "the faces moved");
            int depth = d.UndoDepth;
            var kind = RowOf<ComboBox>(te, "Kind");
            Check(kind != null, "the generator's kinds");
            if (kind != null) kind.SelectedIndex = kind.SelectedIndex == 3 ? 4 : 3;
            await Wait(200);
            Check(d.UndoDepth == depth, "choosing what to generate isn't a change of the car");
            te.Undo();
            Check(UvKit.Copy(b).SequenceEqual(uv0), "undo in the texture editor still takes the faces back");
            te.Changed();
            te.BackToOriginal();
            Check(!te.TexDirty, "back to the texture as it was: nothing to save");
            te.CloseDiscarding();
        }
        else Check(false, "the texture editor opens");
        await Wait(300);
        int steps = d.UndoDepth;
        w.Tabs.SelectedIndex = w.ShadeTabIndex;
        await Wait(200);
        var see = ((ILogical)w.Tabs.SelectedItem!).GetLogicalDescendants().OfType<CheckBox>().FirstOrDefault(x => x.Content as string == "See the shading without the texture");
        Check(see != null, "the switch for the shading alone");
        if (see != null) { see.IsChecked = true; await Wait(100); Check(w.View.Shade == ShadeMode.VertexColours, "shading alone"); see.IsChecked = false; await Wait(100); }
        Check(d.UndoDepth == steps && !d.Modified, "how the view looks isn't a change of the car");

        w.PickCar("toyeca");
        await Wait(200);
        Clean();
        w.Tabs.SelectedIndex = 0;
    }
}
