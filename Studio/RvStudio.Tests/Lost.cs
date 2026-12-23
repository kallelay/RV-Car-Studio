using System.IO.Compression;
using System.Numerics;
using System.Text;
using RvStudio.Core;

/// <summary>
/// What the bug hunt for 3.0.6 found in reading and writing cars: things that made a car lose values, its name or its
/// place. Works on small game folders made in the temp folder, so it runs in every mode.
/// </summary>
static class Lost
{
    public static void Run(Action<bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rvs_lost_" + Guid.NewGuid().ToString("N"));
        void Put(string rel, string text)
        {
            var p = Path.Combine(dir, rel.Replace('\\', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, text, Encoding.Latin1);
        }
        const string car = "{\r\nName \t\"Base\"\r\nMODEL \t0 \t\"cars\\base\\body.prm\"\r\nTPAGE \t\"cars\\base\\car.bmp\"\r\nCOLL \t\"cars\\base\\hull.hul\"\r\nTopSpeed \t30.000000\r\n; mine\r\nBODY {\r\nModelNum \t0\r\nMass \t1.500000\r\nInertia \t100.0 0.0 0.0\r\n\t0.0 200.0 0.0\r\n\t0.0 0.0 300.0\r\nGravity \t2200\r\n}\r\n}\r\n";
        GameFolder Make(string list)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Put("packs\\default.txt", list);
            Put("packs\\game_files\\cars\\base\\parameters.txt", car);
            Put("packs\\game_files\\cars\\base\\body.prm", "body");
            Put("packs\\game_files\\cars\\base\\car.bmp", "page");
            Put("packs\\game_files\\cars\\base\\hull.hul", "hull");
            Directory.CreateDirectory(Path.Combine(dir, "packs", "local"));
            return new GameFolder(dir);
        }
        void Try(string what, Action act)
        {
            try { act(); } catch (Exception ex) { check(false, what + ": " + ex.GetType().Name + " " + ex.Message); }
        }
        const string usual = "default\ngame_files\nlocal *\n";
        CarData Read(string text) => CarData.From(new ParamFile(text), false);
        try
        {
            // ---- names ----
            foreach (var (name, want) in new[]
            {
                ("My {fast} car", "My {fast} car"), ("}{", "}{"), ("a;b", "a;b"), ("My \"red\" car", "My 'red' car"), ("two\r\nlines", "two lines"),
                ("Zażółć", "Zazólc"), ("“Best” – ever…", "'Best' - ever."), ("Straße Émile", "Straße Émile")
            })
                Try("a car called " + name, () =>
                {
                    var g = Make(usual);
                    var c = Car.CreateFrom(g, "base", "mine", "Mine");
                    c.Data.Name = name;
                    c.Save();
                    var again = new Car(g, "mine");
                    check(again.Data.Name == want && again.Data.TPage == "cars\\mine\\car.bmp" && again.Data.BodyMass == 1.5 && again.Data.TopSpeed == 30,
                        $"a car called {name}: read back as {again.Data.Name}, texture {again.Data.TPage}, mass {again.Data.BodyMass}");
                });

            // ---- values taken off ----
            Try("values taken off", () =>
            {
                var g = Make(usual);
                var c = Car.CreateFrom(g, "base", "mine", "Mine");
                var plain = c.CurrentText();
                var d = c.Data;
                d.TCarBox = "cars\\mine\\box.bmp"; d.TShadow = "cars\\mine\\shadow.bmp"; d.SfxHonk = "wavs\\honk.wav"; d.SfxEngine = "wavs\\e.wav";
                d.HasShadowIndex = true; d.ShadowIndex = 3; d.HasWeapon2 = true; d.Weapon2 = new Vector3(1, 2, 3);
                d.HasShadowTable = true; d.ShadowTable = new double[] { 1, 2, 3, 4, 5 };
                d.Camera = new CameraData { HoodLook = 0.1 };
                d.Ai = new AiData { UnderThresh = 7 };
                c.Save();
                var with = new Car(g, "mine").Data;
                check(with.Camera != null && with.Ai != null && with.HasWeapon2 && with.TCarBox != "" && with.ShadowTable[4] == 5, "optional values are written");
                d.TCarBox = d.TShadow = d.SfxHonk = d.SfxEngine = "";
                d.HasShadowIndex = d.HasWeapon2 = d.HasShadowTable = false;
                d.Camera = null;
                d.Ai = null;
                c.Save();
                var text = File.ReadAllText(c.ParamPath, Encoding.Latin1);
                foreach (var key in new[] { "TCARBOX", "TSHADOW", "SHADOWINDEX", "SHADOWTABLE", "SFXHONK", "SFXENGINE", "WeaponOffset2" })
                    check(!text.Contains(key), key + " taken off: no line without a value is left behind");
                var without = new Car(g, "mine").Data;
                check(without.Camera == null, "own cameras switched off stay off after saving");
                check(without.Ai == null, "AI values taken off stay off after saving");
                check(text.Contains("; mine") && without.TopSpeed == 30 && without.Inertia[2].Z == 300 && without.TPage == "cars\\mine\\car.bmp", "the rest of the file is as it was");
                check(text == plain, "all taken off again: the file as it was before");
            });

            // ---- the ways a file can be written ----
            Try("a header on its own line", () =>
            {
                var d = Read("{\nName \"A\"\nWHEEL 0\n{\nMass 0.5\n}\nWHEEL 1\n\n{\nMass 0.7\n}\nSPINNER\n{\nAngVel 4\n}\nTopSpeed 31\n}\n");
                check(d.Wheels[0].Mass == 0.5 && d.Wheels[1].Mass == 0.7 && d.Spinner.AngVel == 4 && d.TopSpeed == 31, $"WHEEL 0 with its brace on the next line: {d.Wheels[0].Mass} {d.Wheels[1].Mass} {d.Spinner.AngVel} {d.TopSpeed}");
            });
            Try("inertia on one line", () =>
            {
                var f = new ParamFile("{\nName \"A\"\nBODY {\nInertia 100 0 0 0 200 0 0 0 300\nGravity 2200\nGrip 0.5\n}\n}\n");
                var d = CarData.From(f, false);
                check(d.Inertia[0].X == 100 && d.Inertia[1].Y == 200 && d.Inertia[2].Z == 300, "nine numbers on one line: " + string.Join(" / ", d.Inertia));
                var was = d.Emit();
                d.Inertia[1] = new Vector3(0, 222, 0);
                f.Apply(was, d.Emit());
                var back = Read(f.Text);
                check(back.Inertia[0].X == 100 && back.Inertia[1].Y == 222 && back.Inertia[2].Z == 300 && back.BodyGrip == 0.5, "and changed: " + string.Join(" / ", back.Inertia) + " grip " + back.BodyGrip);
            });
            Try("inertia with rows missing", () =>
            {
                var f = new ParamFile("{\nName \"A\"\nBODY {\nInertia 100 0 0\nGravity 2200\nGrip 0.5\n}\n}\n");
                var d = CarData.From(f, false);
                var was = d.Emit();
                d.Inertia[1] = new Vector3(0, 222, 0); d.Inertia[2] = new Vector3(0, 0, 333);
                f.Apply(was, d.Emit());
                var back = Read(f.Text);
                check(back.Inertia[0].X == 100 && back.Inertia[1].Y == 222 && back.Inertia[2].Z == 333 && back.BodyGrip == 0.5, "rows of the inertia go under it: " + f.Text.Replace("\n", "|"));
            });
            foreach (var (written, want) in new[] { ("1.5", 1.5), ("1,5", 1), ("1.2.3456", 1.2), ("1.0f", 1), ("-3.25", -3.25), ("+2", 2), (".5", 0.5), ("1e2", 100), ("12abc", 12), ("5-3", 5), ("2.", 2), ("-.25", -0.25), ("3e", 3) })
                check(Math.Abs(ParamSection.ToNumber(written, -99) - want) < 1e-9, $"{written} is {want}, as the game reads it: {ParamSection.ToNumber(written, -99)}");
            check(ParamSection.ToNumber("abc", -99) == -99 && ParamSection.ToNumber("", -99) == -99 && ParamSection.ToNumber("-", -99) == -99, "no number: the value it has without one");
            foreach (var bom in new[] { "\u00ef\u00bb\u00bf", "" })
                Try("a file saved by Notepad", () =>
                {
                    var g = Make(usual);
                    Put("cars\\note\\parameters.txt", bom + car.Replace("cars\\base", "cars\\note"));
                    var c = new Car(g, "note");
                    check(c.Data.Name == "Base" && c.Data.TopSpeed == 30, "a file with" + (bom == "" ? "out" : "") + " a byte order mark is read: " + c.Data.Name);
                    c.Data.TopSpeed = 33;
                    c.Save();
                    check(new Car(g, "note").Data.TopSpeed == 33 && new Car(g, "note").Data.Name == "Base", "and saved");
                });

            // ---- one bad car ----
            Try("one broken car in the folder", () =>
            {
                var g = Make(usual);
                Put("cars\\broken\\parameters.txt", "{\nName \"Broken\"\nMODEL 99999999999 \"x\"\n}\n");
                check(g.ListCars().ToList().Any(c => c.Folder == "base") && g.Check().Usable, "a broken car doesn't take the list away");
            });

            // ---- a packlist without the root folder ----
            Try("a packlist without the root folder", () =>
            {
                var g = Make("game_files\nlocal *\n");
                var c = Car.CreateFrom(g, "base", "mine", "Mine");
                check(g.ListCars().Any(x => x.Folder == "mine") && g.Find("cars\\mine\\car.bmp") != null, "a new car goes where the game reads: " + Path.GetRelativePath(dir, c.ParamPath));
                c.Rename("mine2");
                check(g.ListCars().Any(x => x.Folder == "mine2") && !g.ListCars().Any(x => x.Folder == "mine") && new Car(g, "mine2").Data.TPage == "cars\\mine2\\car.bmp", "and can be renamed");

                var zip = Path.Combine(dir, "dl.zip");
                using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                    foreach (var (n, t) in new[] { ("cars/dl/parameters.txt", car.Replace("cars\\base", "cars\\dl")), ("cars/dl/body.prm", "b"), ("cars/dl/car.bmp", "c") })
                    { using var w = new StreamWriter(z.CreateEntry(n).Open(), Encoding.Latin1); w.Write(t); }
                using (var plan = CarInstaller.Inspect(g, zip)) CarInstaller.Install(g, plan);
                check(g.ListCars().Any(x => x.Folder == "dl"), "a car installed from a zip shows up");
                CarInstaller.UndoLast(g);
                check(!g.ListCars().Any(x => x.Folder == "dl") && !Directory.Exists(Path.Combine(dir, "packs", "local", "cars", "dl")), "and undoing the install takes it out again");
                check(g.Check().Warnings.All(w => !w.Contains("default.txt")), "nothing to say about this packlist");
                check(Make("game_files\n").Check().Warnings.Any(w => w.Contains("local")), "a packlist with nowhere to put changes is said");
            });

            // ---- renaming ----
            Try("renaming", () =>
            {
                var g = Make(usual);
                var c = Car.CreateFrom(g, "base", "mine", "Mine");
                c.Data.TopSpeed = 44;
                c.Rename("Mine");
                check(new Car(g, "mine").Data.TopSpeed == 44 && g.CarFolders().Contains("Mine"), "only big and small letters changed");
                c.Rename("other");
                check(c.Data.TPage == "cars\\other\\car.bmp" && !g.CarFolders().Contains("mine"), "renamed");
                bool refused = false;
                try { c.Rename("base"); } catch (IOException) { refused = true; }
                check(refused, "not onto another car");
                refused = false;
                try { new Car(g, "base").Rename("stolen"); } catch (InvalidOperationException) { refused = true; }
                check(refused && !g.CarFolders().Contains("stolen"), "a car of a read-only pack isn't renamed");
                foreach (var bad in new[] { "con", "a.", " ", "..", "a/b" })
                {
                    refused = false;
                    try { c.Rename(bad); } catch (ArgumentException) { refused = true; }
                    check(refused, "no folder called '" + bad + "'");
                }
            });

            // ---- a copy carries what was typed in the file ----
            Try("a copy after typing in the file", () =>
            {
                var g = Make(usual);
                var c = Car.CreateFrom(g, "base", "mine", "Mine");
                c.LoadText(c.CurrentText().Replace("; mine", "; typed here\r\nUnknownKey 5"));
                c.Data.TopSpeed = 50;
                var f = c.Fork("copy", "Copy");
                var text = File.ReadAllText(f.ParamPath, Encoding.Latin1);
                check(text.Contains("; typed here") && text.Contains("UnknownKey 5") && f.Data.TopSpeed == 50 && f.Data.Name == "Copy" && f.Data.TPage == "cars\\copy\\car.bmp", "a copy has what was typed in the file");
                check(!File.ReadAllText(c.ParamPath, Encoding.Latin1).Contains("typed here"), "the first one stays as it is on disk");
            });

            // ---- packing into the car's own folder ----
            Try("packing twice into the car's folder", () =>
            {
                var g = Make(usual);
                var c = Car.CreateFrom(g, "base", "mine", "Mine");
                var zip = Path.Combine(c.Dir, "mine.zip");
                c.Pack(zip, true);
                c.Pack(zip, true);
                using var z = ZipFile.OpenRead(zip);
                check(z.Entries.All(e => !e.FullName.EndsWith(".zip")), "the older zip isn't packed into the new one");
            });

            // ---- a file another program holds for a moment (Dropbox, a virus scanner) ----
            Put("busy.bin", "old");
            var busy = Path.Combine(dir, "busy.bin");
            var hold = new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.Read);
            var later = Task.Run(async () => { await Task.Delay(250); hold.Dispose(); });
            string? why = null;
            try { Files.Write(busy, w => w.Write(new byte[] { 1, 2, 3 })); } catch (Exception ex) { why = ex.GetType().Name; }
            later.Wait();
            check(why == null && File.ReadAllBytes(busy).Length == 3 && !File.Exists(busy + ".tmp"), "a file in use for a moment is saved all the same: " + why);
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(busy, FileAttributes.ReadOnly);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                why = null;
                try { Files.Write(busy, w => w.Write(new byte[] { 9 })); } catch (Exception ex) { why = ex.GetType().Name; }
                File.SetAttributes(busy, FileAttributes.Normal);
                check(why != null && clock.ElapsedMilliseconds < 400 && File.ReadAllBytes(busy).Length == 3 && !File.Exists(busy + ".tmp"), $"a write protected file is said at once, and stays as it was: {why}, {clock.ElapsedMilliseconds} ms");
            }
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
    }

    /// <summary>Random values put on every real car and taken off again, a dozen times each: what's read back is always what was set</summary>
    public static void Shuffle(GameFolder game, Action<bool, string> check)
    {
        var rnd = new Random(306);
        string[] names = { "Plain", "My {fast} car", "}{", "a;b", ";)", "\"quoted\"", "tab\there", "Rally '26", "x" };
        string[] paths = { "", "cars\\misc\\a.wav", "cars\\my {car}\\b.bmp", "wavs\\moto.wav" };
        int cars = 0, steps = 0;
        var bad = new List<string>();
        static Dictionary<string, string> Values(CarData d) => d.Emit().ToDictionary(e => e.Block + "|" + e.Key, e => e.Value);
        static string? Differs(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            foreach (var k in a.Keys.Union(b.Keys))
            {
                var (x, y) = (a.GetValueOrDefault(k) ?? "(none)", b.GetValueOrDefault(k) ?? "(none)");
                if (x != y) return k + ": set " + x + ", read " + y;
            }
            return null;
        }
        System.Numerics.Vector3 V() => new(rnd.Next(-900, 900) / 10f, rnd.Next(-900, 900) / 10f, rnd.Next(-900, 900) / 10f);
        foreach (var e in game.ListCars())
        {
            if (game.Find("cars\\" + e.Folder + "\\parameters.txt") is not { } path) continue;
            bool stock = GameFolder.IsStock(e.Folder);
            var first = ParamFile.Load(path);
            var text = first.Text;
            var d = CarData.From(first, stock);
            var start = d.Clone();
            var was = d.Emit();
            cars++;
            for (int s = 0; s < 12; s++, steps++)
            {
                for (int k = rnd.Next(1, 6); k > 0; k--)
                    switch (rnd.Next(18))
                    {
                        case 0: d.Name = names[rnd.Next(names.Length)]; break;
                        case 1: d.Models[rnd.Next(19)] = rnd.Next(2) == 0 ? "NONE" : "cars\\x\\m" + rnd.Next(9) + ".prm"; break;
                        case 2: d.TCarBox = paths[rnd.Next(paths.Length)]; break;
                        case 3: d.TShadow = paths[rnd.Next(paths.Length)]; break;
                        case 4: d.SfxEngine = paths[rnd.Next(paths.Length)]; break;
                        case 5: d.SfxHonk = paths[rnd.Next(paths.Length)]; break;
                        case 6: d.SfxServo = paths[rnd.Next(paths.Length)]; break;
                        case 7: d.HasShadowIndex = !d.HasShadowIndex; d.ShadowIndex = d.HasShadowIndex ? rnd.Next(30) : 0; break;
                        case 8: d.HasWeapon2 = !d.HasWeapon2; if (d.HasWeapon2) d.Weapon2 = V(); break;
                        case 9: d.Camera = d.Camera != null ? null : new CameraData { HoodOffset = V(), RearOffset = V(), FixedLook = false }; break;
                        case 10: d.Ai = d.Ai != null ? null : new AiData { UnderThresh = rnd.Next(500), OverMax = 0.5, Aggression = rnd.Next(100) }; break;
                        case 11: d.Inertia[rnd.Next(3)] = V(); break;
                        case 12: d.TopSpeed = rnd.Next(100, 600) / 10.0; break;
                        case 13: d.Wheels[rnd.Next(4)].Offset1 = V(); break;
                        case 14: d.Flying = !d.Flying; d.Statistics = !d.Statistics; break;
                        case 15: d.CoM = V(); d.BodyMass = rnd.Next(1, 90) / 10.0; break;
                        case 16: d.Springs[rnd.Next(4)].Offset = V(); break;
                        case 17: d.Aerial.Length = rnd.Next(1, 40); d.Obtain = rnd.Next(-1, 6); break;
                    }
                var f = new ParamFile(text);
                f.Apply(was, d.Emit());
                if (Differs(Values(d), Values(CarData.From(new ParamFile(f.Text), stock))) is { } why && bad.Count < 8) bad.Add(e.Folder + ", step " + s + ": " + why);
                text = f.Text;
                was = d.Emit();
            }
            // All of it back: the car's own values, and no line too many
            var end = new ParamFile(text);
            end.Apply(was, start.Emit());
            if (Differs(Values(start), Values(CarData.From(new ParamFile(end.Text), stock))) is { } left && bad.Count < 8) bad.Add(e.Folder + ", put back: " + left);
            int Lines(string t) => t.Split('\n').Length;
            if (Lines(end.Text) > Lines(first.Text) + 24 && bad.Count < 8) bad.Add(e.Folder + $": {Lines(first.Text)} lines became {Lines(end.Text)}");
        }
        check(cars > 0 && bad.Count == 0, $"random changes on {cars} cars, {steps} times: " + (bad.Count == 0 ? "all read back" : string.Join(" // ", bad)));
    }
}
