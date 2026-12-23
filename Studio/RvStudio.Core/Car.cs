using System.IO.Compression;
using System.Text;

namespace RvStudio.Core;

/// <summary>
/// The Re-Volt folder as RVGL sees it. A packlist (packs\default.txt) stacks folders: the root, then packs, later ones
/// win. Stock cars usually live in packs, and what's in the root's cars folder under the same name is then ignored.
/// Packs are read-only except one, normally "local", where edits to anything in a pack go.
/// </summary>
public sealed class GameFolder
{
    public readonly string Root;
    /// <summary>Folders the game reads, lowest first</summary>
    public readonly IReadOnlyList<string> Layers;
    /// <summary>Where edits of things in read-only packs go</summary>
    public readonly string WritableLayer;
    /// <summary>Where new cars go: the root, or the writable pack when the packlist leaves the root out (the game doesn't read it then)</summary>
    public string HomeLayer => Layers.Contains(Root) ? Root : WritableLayer;
    public string CarsDir => Path.Combine(HomeLayer, "cars");

    /// <summary>The packlist the layers come from (its name without .txt, as RVGL's -packlist wants it), null if none</summary>
    public readonly string? PackList;

    public GameFolder(string root)
    {
        Root = Path.GetFullPath(root);
        var layers = new List<string>();
        string? writable = null;
        var list = FindPackList(Root);
        if (list != null)
        {
            PackList = Path.GetFileNameWithoutExtension(list);
            foreach (var raw in File.ReadAllLines(list))
            {
                var line = raw.Trim();
                if (line == "" || line.StartsWith(';')) continue;
                bool star = line.EndsWith('*');
                if (star) line = line[..^1].Trim();
                var name = line.Trim('"');
                var dir = name.Equals("default", StringComparison.OrdinalIgnoreCase) ? Root : Path.Combine(Root, "packs", name);
                layers.Add(dir);
                if (star) writable = dir;
            }
        }
        else if (Directory.Exists(Path.Combine(Root, "packs")))
        {
            // Packs but no packlist (a mod manager that keeps its lists elsewhere): the root, the game's packs, the rest, local last
            layers.Add(Root);
            int Rank(string n) => n.ToLowerInvariant() switch { "game_files" => 0, "rvgl_assets" => 1, "soundtrack" => 2, "local" => 9, _ => 5 };
            foreach (var d in Directory.GetDirectories(Path.Combine(Root, "packs")).OrderBy(d => Rank(Names.File(d))).ThenBy(d => d, StringComparer.OrdinalIgnoreCase))
                layers.Add(d);
            // Made by the first change of a car in a pack: read from then on
            var local = Path.Combine(Root, "packs", "local");
            if (!layers.Contains(local, StringComparer.OrdinalIgnoreCase)) layers.Add(local);
        }
        if (layers.Count == 0) layers.Add(Root);
        Layers = layers;
        WritableLayer = writable ?? (layers.Count == 1 && layers[0] == Root ? Root : Path.Combine(Root, "packs", "local"));
    }

    /// <summary>RVGL's packlist: packs\default.txt (RVGL), else packlist\default.txt, else the only other list there</summary>
    static string? FindPackList(string root)
    {
        foreach (var sub in new[] { "packs", "packlist", "packlists" })
        {
            var dir = Path.Combine(root, sub);
            if (!Directory.Exists(dir)) continue;
            var def = Path.Combine(dir, "default.txt");
            if (File.Exists(def)) return def;
            var others = Directory.GetFiles(dir, "*.txt").Where(f => !Names.File(f).Equals("sample.txt", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (others.Length == 1) return others[0];
        }
        return null;
    }

    public static bool IsGameFolder(string? p) => !string.IsNullOrEmpty(p) &&
        (Directory.Exists(Path.Combine(p, "cars")) || Directory.Exists(Path.Combine(p, "packs")));

    /// <summary>
    /// The folder RVGL starts from, whichever folder of it was picked. Today the game is often spread over folders:
    /// rvgl.exe in one pack (packs\rvgl_win64), the cars in others (packs\game_files, packs\local), a mod manager's root
    /// above them. Picking any of those (or a cars folder) gives the folder holding "packs"; a classic install stays as it is.
    /// </summary>
    public static string Resolve(string picked)
    {
        var full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        var d = full;
        for (int i = 0; i < 5 && !string.IsNullOrEmpty(d); i++)
        {
            if (Directory.Exists(Path.Combine(d, "packs")) && (FindPackList(d) != null || Directory.Exists(Path.Combine(d, "cars")) || i > 0 || HasExe(d) || Directory.GetDirectories(Path.Combine(d, "packs")).Length > 0))
                return d;
            var parent = Path.GetDirectoryName(d);
            if (parent != null && Names.File(parent).Equals("packs", StringComparison.OrdinalIgnoreCase))
                return Path.GetDirectoryName(parent)!;
            d = parent!;
        }
        // A classic install: "cars" picked instead of the folder above it
        if (Names.File(full).Equals("cars", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(full) is { } up) return up;
        return full;
    }

    static readonly string[] ExeNames = { "rvgl.exe", "rvgl", "rvgl.64", "rvgl.32", "rvgl.arm64", "revolt.exe" };
    static bool HasExe(string dir) => ExeNames.Any(n => File.Exists(Path.Combine(dir, n)));

    /// <summary>The game's program: in the root (classic, RVGL's own installer) or in a pack (packs\rvgl_win64)</summary>
    public string? FindExe()
    {
        foreach (var dir in new[] { Root }.Concat(Layers.Reverse()).Concat(Directory.Exists(Path.Combine(Root, "packs")) ? Directory.GetDirectories(Path.Combine(Root, "packs")) : Array.Empty<string>()))
        {
            foreach (var n in ExeNames)
            {
                var p = Path.Combine(dir, n);
                if (File.Exists(p)) return p;
            }
            var app = Path.Combine(dir, "RVGL.app", "Contents", "MacOS", "RVGL");
            if (File.Exists(app)) return app;
        }
        return null;
    }

    /// <summary>What's found in this folder: Problems mean it can't be used, Warnings that it may be the wrong one</summary>
    public GameCheck Check()
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        int cars = 0, stock = 0;
        foreach (var f in CarFolders())
            if (Find("cars\\" + f + "\\parameters.txt") != null) { cars++; if (IsStock(f)) stock++; }
        var exe = FindExe();
        if (cars == 0) problems.Add("No cars here: no folder with a parameters.txt in any 'cars' folder.");
        if (exe == null) warnings.Add("No rvgl.exe (or revolt.exe) found here or in its packs: this may not be the game's folder, and Test run won't work.");
        if (cars > 0 && stock == 0) warnings.Add("None of the game's own cars is here: this looks like a mod folder (like packs\\local) rather than the game.");
        if (Find("cars\\misc\\aerial.m") == null && Find("models\\aerial.m") == null && cars > 0)
            warnings.Add("The game's shared files (cars\\misc) aren't here: aerials and some wheels won't show.");
        if (PackList != null && !Layers.Contains(WritableLayer, StringComparer.OrdinalIgnoreCase))
            warnings.Add("The game's list of packs (" + PackList + ".txt) doesn't have \"local\", where changes to cars in packs are written: the game wouldn't show them. Add the line   local *   at its end.");
        var where = Layers.Count > 1 ? string.Join(", ", Layers.Select(l => l == Root ? "(the folder itself)" : Names.File(l))) : "";
        var summary = "Game folder: " + Root +
                      "\nRVGL: " + (exe ?? "not found") +
                      (where != "" ? "\nRead from: " + where + (PackList != null ? "  (packlist " + PackList + ")" : "") : "") +
                      "\nCars: " + cars + " (" + stock + " of the game's own)" +
                      "\nYour changes go to: " + WritableLayer;
        return new GameCheck(problems.Count == 0, problems, warnings, summary);
    }

    static readonly string[] Stock =
    {
        "adeon","amw","beatall","candy","cougar","dino","flag","fone","gencar","mite","moss","mouse","mud","panga","phat","q",
        "r5","rc","rotor","sgt","sugo","tc1","tc2","tc3","tc4","tc5","tc6","toyeca","trolley","ufo","volken","wincar","wincar2","wincar3","wincar4"
    };
    public static bool IsStock(string folder) => Stock.Contains(folder, StringComparer.OrdinalIgnoreCase);

    // A path in one folder, whatever the case: Linux needs that
    static string? FindIn(string layer, string[] parts)
    {
        var cur = layer;
        for (int i = 0; i < parts.Length; i++)
        {
            var next = Path.Combine(cur, parts[i]);
            bool last = i == parts.Length - 1;
            if (last ? File.Exists(next) : Directory.Exists(next)) { cur = next; continue; }
            if (!Directory.Exists(cur)) return null;
            var match = (last ? Directory.EnumerateFiles(cur) : Directory.EnumerateDirectories(cur))
                .FirstOrDefault(e => Names.File(e).Equals(parts[i], StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;
            cur = match;
        }
        return cur;
    }

    /// <summary>The file the game would read for a path written in parameters.txt, null if there's none</summary>
    public string? Find(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase)) return null;
        var parts = relative.Trim().Split('\\', '/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = Layers.Count - 1; i >= 0; i--)
            if (FindIn(Layers[i], parts) is { } f) return f;
        return null;
    }

    /// <summary>A file as the game names it: from the top of whichever folder it's in. Null if it's outside them all</summary>
    public string? RelOf(string fullPath)
    {
        var full = Path.GetFullPath(fullPath);
        foreach (var layer in Layers.Reverse().Append(Root))
            if (full.StartsWith(layer + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return Path.GetRelativePath(layer, full).Replace('/', '\\');
        return null;
    }

    static bool IsIn(string file, string dir) => file.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder a car is read from. Null if there's no such car</summary>
    public string? CarLayer(string folder)
    {
        for (int i = Layers.Count - 1; i >= 0; i--)
            if (FindIn(Layers[i], new[] { "cars", folder }) != null || Directory.Exists(Path.Combine(Layers[i], "cars", folder))) return Layers[i];
        return null;
    }

    /// <summary>Where a car's changes are written: where it lives, unless that's a read-only pack</summary>
    public string CarHome(string folder)
    {
        var layer = CarLayer(folder);
        if (layer == null || layer == Root || layer == WritableLayer) return Path.Combine(layer ?? HomeLayer, "cars", folder);
        return Path.Combine(WritableLayer, "cars", folder);
    }

    /// <summary>Where to write a file so the game reads it. Files in read-only packs are never touched</summary>
    public string WritePath(string relative)
    {
        var rel = relative.Trim().Replace('/', '\\');
        var cur = Find(rel);
        if (cur != null && (IsIn(cur, WritableLayer) || (IsIn(cur, Root) && !IsInPack(cur)))) return cur;
        var parts = rel.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        string path;
        if (parts.Length > 2 && parts[0].Equals("cars", StringComparison.OrdinalIgnoreCase))
            path = Path.Combine(new[] { CarHome(parts[1]) }.Concat(parts.Skip(2)).ToArray());
        else
            path = Path.Combine(new[] { WritableLayer }.Concat(parts).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    bool IsInPack(string file) => IsIn(file, Path.Combine(Root, "packs"));

    /// <summary>Make sure there's a copy that can be changed, and give it</summary>
    public string EnsureWritable(string relative)
    {
        var cur = Find(relative);
        var target = WritePath(relative);
        if (cur != null && !string.Equals(cur, target, StringComparison.OrdinalIgnoreCase)) File.Copy(cur, target, true);
        return target;
    }

    public IEnumerable<string> CarFolders()
    {
        var seen = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var layer in Layers)
        {
            var dir = Path.Combine(layer, "cars");
            if (!Directory.Exists(dir)) continue;
            foreach (var d in Directory.GetDirectories(dir)) seen.Add(Names.File(d));
        }
        return seen;
    }

    /// <summary>Every file of a car folder as the game sees it: path as written in parameters.txt, then the real file</summary>
    public Dictionary<string, string> CarFiles(string folder)
    {
        var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var layer in Layers)
        {
            var dir = Path.Combine(layer, "cars", folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                r["cars\\" + folder + "\\" + Path.GetRelativePath(dir, f).Replace('/', '\\')] = f;
        }
        return r;
    }

    public IEnumerable<CarEntry> ListCars()
    {
        foreach (var folder in CarFolders())
        {
            var p = Find("cars\\" + folder + "\\parameters.txt");
            if (p == null) continue;
            // One car that can't be read doesn't take the whole list away
            string name;
            try { name = ParamFile.Load(p).Main.Str("Name"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { name = "(can't be read)"; }
            yield return new CarEntry(folder, name == "" ? "(no name)" : name, IsStock(folder));
        }
    }
}

public sealed record CarEntry(string Folder, string Name, bool Stock);

public sealed record GameCheck(bool Usable, IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings, string Summary);

public sealed class Car
{
    public readonly GameFolder Game;
    public string Folder { get; private set; }
    /// <summary>Where this car's changes are written</summary>
    public string Dir => Game.CarHome(Folder);
    string ParamRel => "cars\\" + Folder + "\\parameters.txt";
    /// <summary>The file it's read from, or will be written to</summary>
    public string ParamPath => Game.Find(ParamRel) ?? Path.Combine(Dir, "parameters.txt");
    /// <summary>Saved changes of a car that lives in a read-only pack</summary>
    public bool HasLocalChanges => !Game.WritableLayer.Equals(Game.Root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(Game.WritableLayer, "cars", Folder));

    public ParamFile File_ { get; private set; }
    public CarData Data { get; set; }
    // baseEntries: the values as they stand in File_'s text. savedEntries, savedText: as they are on disk
    List<ParamEntry> baseEntries, savedEntries;
    string savedText;
    bool textEdited;

    public Car(GameFolder game, string folder)
    {
        Game = game;
        Folder = folder;
        File_ = ParamFile.Load(ParamPath);
        Data = CarData.From(File_, GameFolder.IsStock(folder));
        baseEntries = savedEntries = Data.Emit();
        savedText = File_.Text;
    }

    public void LoadText(string text)
    {
        File_ = new ParamFile(text);
        Data = CarData.From(File_, GameFolder.IsStock(Folder));
        baseEntries = Data.Emit();
        textEdited = File_.Text != savedText;
    }

    /// <summary>The file's text and the values that stand in it, for undo. Edited: something else than values differs from the file on disk</summary>
    public sealed record TextState(string Text, List<ParamEntry> Base, bool Edited);
    public TextState TextNow => new(File_.Text, baseEntries, textEdited);
    public void PutText(TextState s)
    {
        File_ = new ParamFile(s.Text);
        baseEntries = s.Base;
        textEdited = s.Edited;
    }

    /// <summary>Changes that aren't on disk yet. Only a Save that worked clears it: showing the text, or a save that failed, doesn't</summary>
    public bool Modified => textEdited || Differs(savedEntries);

    bool Differs(List<ParamEntry> from)
    {
        var now = Data.Emit();
        if (now.Count != from.Count) return true;
        for (int i = 0; i < now.Count; i++) if (now[i].Value != from[i].Value) return true;
        return false;
    }

    // The text on disk is File_'s
    void Saved()
    {
        savedEntries = baseEntries;
        savedText = File_.Text;
        textEdited = false;
    }

    /// <summary>The text Save would write now, without touching anything</summary>
    public string PreviewText()
    {
        if (!Differs(baseEntries)) return File_.Text;
        var f = new ParamFile(File_.Text);
        f.Apply(baseEntries, Data.Emit());
        return f.Text;
    }

    /// <summary>The file text with the current values. Unchanged values keep their exact text</summary>
    public string CurrentText()
    {
        if (Differs(baseEntries))
        {
            File_.Apply(baseEntries, Data.Emit());
            baseEntries = Data.Emit();
        }
        return File_.Text;
    }

    /// <summary>Save. The first version of the file stays next to it as .bak</summary>
    public void Save()
    {
        var content = CurrentText();
        var target = Game.WritePath(ParamRel);
        Files.Backup(target);
        Files.Write(target, w => w.Write(ParamFile.FileEncoding.GetBytes(content)));
        Saved();
    }

    // Paths from the old folder of the car to the new one
    void Repoint(string oldFolder, string newFolder)
    {
        var prefix = "cars\\" + oldFolder + "\\";
        string Fix(string p)
        {
            var q = p.Replace('/', '\\');
            return q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? "cars\\" + newFolder + "\\" + q[prefix.Length..] : p;
        }
        var d = Data;
        for (int i = 0; i < d.Models.Length; i++) d.Models[i] = Fix(d.Models[i]);
        d.TPage = Fix(d.TPage); d.Coll = Fix(d.Coll); d.TCarBox = Fix(d.TCarBox); d.TShadow = Fix(d.TShadow);
        d.SfxEngine = Fix(d.SfxEngine); d.SfxHonk = Fix(d.SfxHonk); d.SfxServo = Fix(d.SfxServo);
    }

    public static bool ValidFolderName(string name) =>
        name == name.Trim() && CarInstaller.SafePart(name) && !name.Contains(';');

    public void Rename(string newFolder)
    {
        if (!ValidFolderName(newFolder)) throw new ArgumentException("That isn't a good folder name");
        // Only big and small letters changed: the same folder, still the car's own
        bool same = newFolder.Equals(Folder, StringComparison.OrdinalIgnoreCase);
        if (!same && Game.CarLayer(newFolder) != null) throw new IOException("There already is a car " + newFolder);
        var layer = Game.CarLayer(Folder);
        if (layer == null || (layer != Game.Root && layer != Game.WritableLayer) || Game.Layers.Count(l => Directory.Exists(Path.Combine(l, "cars", Folder))) != 1)
            throw new InvalidOperationException("This car lives in a pack. Make a copy instead");
        if (Modified) Save();
        var (old, from) = (Folder, Dir);
        var to = Path.Combine(layer, "cars", newFolder);
        Directory.Move(from, to);
        Folder = newFolder;
        Repoint(old, newFolder);
        try { Save(); }
        catch
        {
            // Its paths couldn't be written: as it was, rather than a car that points at a folder that's gone
            Folder = old;
            Repoint(newFolder, old);
            Directory.Move(to, from);
            throw;
        }
    }

    /// <summary>Other cars that use files of this car's folder: they'd lose them if it's renamed</summary>
    public List<string> CarsUsingFolder()
    {
        var r = new List<string>();
        var prefix = "cars\\" + Folder + "\\";
        foreach (var name in Game.CarFolders())
        {
            if (name.Equals(Folder, StringComparison.OrdinalIgnoreCase) || Game.Find("cars\\" + name + "\\parameters.txt") is not { } p) continue;
            try
            {
                var m = ParamFile.Load(p).Main;
                if (Enumerable.Range(0, 19).Select(i => "MODEL " + i).Concat(new[] { "TPAGE", "COLL", "TCARBOX", "TSHADOW", "SFXENGINE", "SFXHONK", "SFXSERVO" })
                    .Any(k => Norm(m.Str(k)).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) r.Add(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return r;
    }

    /// <summary>A new car: a copy of another one, in its own folder, pointing to its own files</summary>
    public static Car CreateFrom(GameFolder game, string templateFolder, string newFolder, string newName)
    {
        if (!ValidFolderName(newFolder)) throw new ArgumentException("That isn't a good folder name");
        var dest = Path.Combine(game.CarsDir, newFolder);
        var files = game.CarFiles(templateFolder);
        if (files.Count == 0) throw new DirectoryNotFoundException(templateFolder);
        if (game.CarLayer(newFolder) != null) throw new IOException("There already is a car " + newFolder);
        bool made = !Directory.Exists(dest);
        try
        {
            Directory.CreateDirectory(dest);
            var prefix = "cars\\" + templateFolder + "\\";
            foreach (var (rel, f) in files)
            {
                if (f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                var to = Path.Combine(dest, rel[prefix.Length..].Replace('\\', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to);
            }

            var c = new Car(game, newFolder);
            c.Repoint(templateFolder, newFolder);
            c.Data.Name = newName;
            c.CurrentText();
            File.WriteAllText(c.ParamPath, c.File_.Text, ParamFile.FileEncoding);
            c.Saved();
            return c;
        }
        catch
        {
            // Half a car would be in the way of the next try. Only the folder made here goes
            if (made) try { Directory.Delete(dest, true); } catch (Exception) { }
            throw;
        }
    }

    /// <summary>
    /// A copy of this car in a new folder, with the changes made so far. The first version stays as it is on disk.
    /// </summary>
    public Car Fork(string newFolder, string newName)
    {
        var c = CreateFrom(Game, Folder, newFolder, newName);
        var d = Data.Clone();
        c.LoadText(PreviewText()); // what was typed in the file comes along too
        var old = c.Data;
        c.Data = d;
        c.Repoint(Folder, newFolder);
        d.Name = newName;
        c.File_.Apply(old.Emit(), d.Emit());
        c.baseEntries = d.Emit();
        File.WriteAllText(c.ParamPath, c.File_.Text, ParamFile.FileEncoding);
        c.Saved();
        return c;
    }

    static string Norm(string p) => p.Trim().Replace('/', '\\');

    /// <summary>Is this file outside this car's own folder?</summary>
    public bool IsForeign(string rel) =>
        !Norm(rel).StartsWith("cars\\" + Folder + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Other cars whose parameters point to this file</summary>
    public List<string> OtherUsers(string rel)
    {
        var r = new List<string>();
        var want = Norm(rel);
        foreach (var name in Game.CarFolders())
        {
            if (name.Equals(Folder, StringComparison.OrdinalIgnoreCase)) continue;
            var p = Game.Find("cars\\" + name + "\\parameters.txt");
            if (p == null) continue;
            var f = ParamFile.Load(p);
            bool uses = f.Main.Str("COLL").Trim().Replace('/', '\\').Equals(want, StringComparison.OrdinalIgnoreCase);
            for (int i = 0; !uses && i < 19; i++)
                uses = f.Main.Str("MODEL " + i).Trim().Replace('/', '\\').Equals(want, StringComparison.OrdinalIgnoreCase);
            if (uses) r.Add(name);
        }
        return r;
    }

    /// <summary>Copy a file into this car's folder and give its new path</summary>
    public string CopyToOwn(string rel)
    {
        var src = Game.Find(rel) ?? throw new FileNotFoundException(rel);
        var name = Names.File(src);
        Directory.CreateDirectory(Dir);
        var dest = Path.Combine(Dir, name);
        if (File.Exists(dest) && !File.ReadAllBytes(dest).SequenceEqual(File.ReadAllBytes(src)))
        {
            var stem = Names.Stem(name);
            var ext = Path.GetExtension(name);
            int n = 1;
            do dest = Path.Combine(Dir, stem + "_" + n++ + ext); while (File.Exists(dest));
        }
        if (!File.Exists(dest)) File.Copy(src, dest);
        return "cars\\" + Folder + "\\" + Names.File(dest);
    }

    /// <summary>Forget saved changes of a car in a read-only pack: it goes back to what the pack has</summary>
    public void DropLocalChanges()
    {
        var dir = Path.Combine(Game.WritableLayer, "cars", Folder);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    /// <summary>Skins are found by name: car.bmp gives caror.bmp, car1.bmp, car-bleh.bmp (RVGL)</summary>
    public List<string> FindSkins()
    {
        var r = new List<string>();
        var tex = Game.Find(Data.TPage);
        if (tex == null) return r;
        var stem = Names.Stem(tex);
        var box = Data.TCarBox == "" ? "" : Names.Stem(Data.TCarBox.Replace('\\', '/'));
        var texDir = Path.GetDirectoryName((Game.RelOf(tex) ?? "").Replace('\\', '/'))?.Replace('/', '\\') + "\\";
        foreach (var f in Game.CarFiles(Folder).Where(kv => kv.Key.StartsWith(texDir, StringComparison.OrdinalIgnoreCase) && kv.Key.LastIndexOf('\\') == texDir.Length - 1)
                     .Select(kv => kv.Value).OrderBy(Names.File, StringComparer.OrdinalIgnoreCase))
        {
            if (!Path.GetExtension(f).Equals(".bmp", StringComparison.OrdinalIgnoreCase)) continue;
            var n = Names.Stem(f);
            if (!n.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || n.Length - stem.Length > 11) continue;
            if (box != "" && n.StartsWith(box, StringComparison.OrdinalIgnoreCase)) continue;
            r.Add(f);
        }
        return r;
    }

    /// <summary>Files of other folders this car needs: not in its own and not in cars\misc</summary>
    public List<string> ExternalFiles()
    {
        var r = new List<string>();
        var own = "cars\\" + Folder + "\\";
        var d = Data;
        foreach (var p in d.Models.Concat(new[] { d.TPage, d.Coll, d.TCarBox, d.TShadow, d.SfxEngine, d.SfxHonk, d.SfxServo }))
        {
            if (string.IsNullOrWhiteSpace(p) || p.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase)) continue;
            var rel = p.Trim().Replace('/', '\\');
            if (rel.StartsWith(own, StringComparison.OrdinalIgnoreCase) || rel.StartsWith("cars\\misc\\", StringComparison.OrdinalIgnoreCase)) continue;
            if (!r.Contains(rel, StringComparer.OrdinalIgnoreCase)) r.Add(rel);
        }
        return r;
    }

    /// <summary>Zip to unzip on the main Re-Volt folder</summary>
    public void Pack(string zipPath, bool withExternal)
    {
        // Whole first, then in place of an older zip: a pack that fails leaves the older one
        var tmp = zipPath + ".tmp";
        try
        {
            File.Delete(tmp);
            PackTo(tmp, withExternal, Path.GetFullPath(zipPath));
            Files.Place(tmp, zipPath);
        }
        finally { File.Delete(tmp); }
    }

    void PackTo(string zipPath, bool withExternal, string older)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var (rel, f) in Game.CarFiles(Folder))
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".bak" or ".tmp") continue;
            if (Path.GetFullPath(f).Equals(older, StringComparison.OrdinalIgnoreCase)) continue; // packed into the car's own folder before
            zip.CreateEntryFromFile(f, rel.Replace('\\', '/'));
        }
        if (!withExternal) return;
        foreach (var rel in ExternalFiles())
            if (Game.Find(rel) is { } full)
                zip.CreateEntryFromFile(full, rel.Replace('\\', '/'));
    }
}

public static class Files
{
    /// <summary>Writes a file whole, then puts it in place: a full disk or a crash halfway leaves the old one as it was</summary>
    public static void Write(string path, Action<BinaryWriter> write)
    {
        var tmp = path + ".tmp";
        try
        {
            using (var w = new BinaryWriter(File.Create(tmp))) write(w);
            Place(tmp, path);
        }
        catch { try { File.Delete(tmp); } catch (Exception) { } throw; }
    }

    /// <summary>
    /// The finished file to its place. Dropbox, a virus scanner or the game may be reading the old one just then: tried
    /// again for a second before it counts as failed. A write protected file fails at once
    /// </summary>
    public static void Place(string tmp, string path)
    {
        for (int i = 0; ; i++)
            try { File.Move(tmp, path, true); return; }
            catch (Exception ex) when (i < 9 && ex is IOException or UnauthorizedAccessException && File.Exists(tmp) && !Protected(path)) { Thread.Sleep(20 + i * 20); }
    }

    static bool Protected(string path) => Directory.Exists(path) || (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0);

    public static void Backup(string path)
    {
        if (File.Exists(path) && !File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
    }
}
