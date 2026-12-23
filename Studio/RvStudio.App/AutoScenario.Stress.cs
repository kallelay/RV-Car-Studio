using System.Collections;
using System.Numerics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;
using RvStudio.Core;

namespace RvStudio.App;

// RvCarStudio -rvpath COPY --stress SHOTS SEED SECONDS   Races started, stopped and started again at random, in every way there is,
// with the window changed in between. After each step what the window really shows has to move with the race.
// SEED 0, -1, -2 ...: one way each of the graphics driver letting the view down (see DriverFails)
public static partial class AutoScenario
{
    const BindingFlags Inside = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static object? Field(object? o, string name)
    {
        for (var t = o?.GetType(); t != null; t = t.BaseType)
            if (t.GetField(name, Inside | BindingFlags.DeclaredOnly) is { } f) return f.GetValue(o);
        return null;
    }

    /// <summary>The 3D view as the window shows it, read back from the compositor: what you'd see, not what was drawn</summary>
    static async Task<ulong> Seen(MainWindow w, string? save = null, bool whole = false)
    {
        var v = ElementComposition.GetElementVisual(whole ? w : w.View);
        if (v == null) return 0;
        using var b = await v.Compositor.CreateCompositionVisualSnapshot(v, whole ? 1 : 0.3);
        using var m = new MemoryStream();
        b.Save(m);
        if (save != null) File.WriteAllBytes(Path.Combine(shots, save + ".png"), m.ToArray());
        ulong h = 14695981039346656037;
        foreach (var x in m.GetBuffer().AsSpan(0, (int)m.Length)) h = (h ^ x) * 1099511628211;
        return h;
    }

    /// <summary>Where the view's drawing stands, for the log when it stands still</summary>
    static string GlState(MainWindow w)
    {
        var res = Field(w.View, "_resources");
        var init = Field(w.View, "_initialization") as Task<bool>;
        var images = Field(Field(res, "_swapchain"), "_pendingImages") as IEnumerable;
        int n = 0, bad = 0;
        if (images != null)
            foreach (var i in images)
            {
                n++;
                if (i.GetType().GetProperty("LastPresent", Inside)?.GetValue(i) is Task { IsFaulted: true }) bad++;
            }
        return $"queued {Field(w.View, "_updateQueued")}, started {init?.Status} {(init?.IsCompletedSuccessfully == true ? init.Result : null)}, resources {res != null}, pictures {n} ({bad} failed), drawn {w.View.FramesDrawn}, size {w.View.Bounds.Size}{(init?.Exception is { } x ? "\n" + x.InnerException : "")}";
    }

    static string Pictures(MainWindow w)
    {
        var res = Field(w.View, "_resources");
        if (Field(Field(res, "_swapchain"), "_pendingImages") is not IEnumerable all) return "none";
        var s = new List<string>();
        foreach (var i in all)
        {
            var t = i.GetType().GetProperty("LastPresent", Inside)?.GetValue(i) as Task;
            s.Add(t == null ? "-" : t.IsFaulted ? "failed: " + t.Exception?.InnerException?.GetType().Name + " " + t.Exception?.InnerException?.Message : t.Status.ToString());
        }
        return string.Join(" | ", s) + $"   drawn {w.View.FramesDrawn}";
    }

    static async Task Click(MainWindow w, string button)
    {
        var b = w.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && ToolTip.GetTip(x) is string s && s.Contains(button));
        if (b == null) { Log("   no button: " + button); return; }
        b.BringIntoView();
        await Wait(150);
        var p = new Point(b.Bounds.Width / 2, b.Bounds.Height / 2);
        bool clicked = false;
        void Seen(object? o, Avalonia.Interactivity.RoutedEventArgs e) => clicked = true;
        b.Click += Seen;
        await SendTo(w, b, MOVE, p);
        await SendTo(w, b, LDOWN, p, 1);
        await SendTo(w, b, LUP, p);
        await Wait(60);
        b.Click -= Seen;
        if (!clicked) Log($"   not clicked: {button}, at {b.TranslatePoint(p, w)}, window {w.Bounds.Size}, active {w.IsActive}, there: {w.InputHitTest(b.TranslatePoint(p, w) ?? p)}, enabled {b.IsEffectivelyEnabled}, over {b.IsPointerOver}");
    }

    /// <summary>A control of the test's own, to fail while the window is drawn</summary>
    sealed class Failing : Control
    {
        public int Times;
        public override void Render(Avalonia.Media.DrawingContext dc)
        {
            if (Times-- > 0) throw new InvalidOperationException("test: a control's drawing failed");
        }
    }

    /// <summary>
    /// The graphics driver letting the view down, in every way it can: starting over (a PC woken from sleep, a driver update, a
    /// laptop changing its graphics card), one picture failing, not starting at first, not at all. While editing and in a race.
    /// The view has to come back as it was, and the rest of the window has to go on
    /// </summary>
    static async Task DriverFails(MainWindow w, int which)
    {
        static bool Lose(object? context)
        {
            var m = context?.GetType().GetMethod("NotifyContextLost", Inside);
            m?.Invoke(context, null);
            return m != null;
        }
        object? Window()
        {
            var g = Field(Field(Field(ElementComposition.GetElementVisual(w)!.Compositor, "_server"), "<RenderInterface>k__BackingField"), "_gpuContext");
            return Field(g, "_value") ?? g;
        }
        object? Own() => Field(Field(w.View, "_resources"), "<Context>k__BackingField");
        // The link broken without a word: the driver says so only when it's asked to draw
        bool Break()
        {
            var c = Own();
            var egl = Field(c, "_egl");
            var destroy = egl?.GetType().GetMethods(Inside).FirstOrDefault(m => m.Name == "DestroyContext" && m.GetParameters().Length == 2);
            if (destroy == null) return false;
            destroy.Invoke(egl, new[] { Field(Field(c, "_disp"), "_display"), Field(c, "<Context>k__BackingField") });
            return true;
        }
        var failing = new Failing { Width = 4, Height = 4 };
        var ways = new (string Name, string What, Func<bool> Do, double Wait)[]
        {
            ("view", "the view's link lost", () => Lose(Own()), 2),
            ("window", "the window's link lost", () => Lose(Window()), 3),
            ("both", "both links lost", () => Lose(Own()) & Lose(Window()), 3),
            ("draw", "one picture fails", () => { w.View.TestFailDraws = 1; w.View.Redraw(); return true; }, 5),
            ("broken", "the view's link broken", Break, 6),
            ("start", "the view doesn't start twice", () => { w.View.TestFailStarts = 2; return Lose(Own()); }, 15),
            ("control", "a control's drawing fails", () => { failing.Times = 3; failing.InvalidateVisual(); return true; }, 3),
            ("never", "the view doesn't start for a while", () => { w.View.TestFailStarts = 1000; return Lose(Own()); }, 14),
        };
        // A picture that never comes back is a failure of the test too, not a wait without end
        async Task<ulong> Look(string? save, bool whole = false)
        {
            var seen = Seen(w, save, whole);
            if (await Task.WhenAny(seen, Task.Delay(6000)) == seen) return await seen;
            Check(false, "the window gives no picture any more" + (save != null ? ": " + save : ""));
            return 0;
        }
        var (name, what, lose, wait) = ways[which];
        if (name == "control") ((Panel)w.View.Parent!).Children.Add(failing);
        foreach (bool racing in new[] { false, true })
        {
            if (racing) { w.RaceOpponents = 3; w.StartRace(); await Wait(6500); }
            else { w.StopDrive(); await Wait(800); }
            string shot = name + (racing ? "_race" : "_edit"), said = what + (racing ? ", in a race" : ", while editing");
            w.Say("a line of the test's own");
            await Wait(200);
            var before = await Look(shot + "_1", true);
            var view = await Look(null);
            Log($"{said}: {GlState(w)}; {Window()?.GetType().Name}, asked again {w.View.AskedAgain}, started over {w.View.StartedOver}");
            crashExpected = name == "control";
            Check(lose(), said + ": could be done");
            if (!racing) { await Wait(100); w.View.Redraw(); }
            for (int i = 0; i < 8 && name == "window"; i++) { Log($"     {i * 100} ms: {Pictures(w)}"); await Wait(100); }
            await Wait((int)(wait * 1000));
            Log($"   after: {GlState(w)}; asked again {w.View.AskedAgain}, started over {w.View.StartedOver}; {(w.View.Trouble ?? "no trouble")}; status {w.StatusText.Text}");
            if (name == "never")
            {
                await Look(shot + "_2", true);
                Check(w.NoPictureShown && w.View.Trouble != null, said + ": it says so where the picture would be");
                Check(racing == (w.Doc.Sim != null), said + ": the rest goes on");
                w.View.TestFailStarts = 0;
                for (int i = 0; i < 70 && w.View.Trouble != null; i++) await Wait(500);
                Check(!w.NoPictureShown && w.View.Trouble == null, said + ": and comes back by itself");
                await Wait(300);
            }
            if (!racing)
            {
                w.Say("a line of the test's own");
                await Wait(300);
                Check(await Look(null) == view, said + ": the view shows the same again");
                Check(await Look(shot + "_3", true) == before, said + ": and so does the window");
            }
            else
            {
                var after = await Look(shot + "_3", true);
                view = await Look(null);
                await Wait(700);
                var later = await Look(null);
                Check(later != view && later != 0, said + ": the view goes on");
                Check(await Look(null, true) != after, said + ": the window goes on");
            }
            Check(w.View.Trouble == null && !w.NoPictureShown, said + ": no message left: " + w.View.Trouble);
        }
        w.StopDrive();
    }

    /// <summary>
    /// "Drive here" while a race runs, from every place it's offered: the car has to drive on the floor, not stand at the start
    /// of nothing while the old race's clock, places and map go on. And a race started over a drive
    /// </summary>
    static async Task DriveOverRace(MainWindow w)
    {
        var d = w.Doc;
        var (ai, cars) = (w.RaceAiDrives, w.RaceOpponents);
        (w.RaceAiDrives, w.RaceOpponents) = (false, 2);
        var ways = new (string Name, Func<Task> Do)[]
        {
            ("the toolbar's Drive here", () => Click(w, "Drive with the arrow")),
            ("Run > Drive here", () =>
            {
                var item = w.GetVisualDescendants().OfType<Menu>().SelectMany(m => m.Items.OfType<MenuItem>()).SelectMany(m => m.Items.OfType<MenuItem>()).First(m => m.Header as string == "Drive here");
                item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                return Task.CompletedTask;
            }),
            ("Easy's Drive here", () => Click(w, "The original game's physics, on a plain floor")),
        };
        foreach (var (name, go) in ways)
        {
            bool easy = name.StartsWith("Easy");
            if (easy) { w.SetMode(false); await Wait(400); }
            w.StartRace();
            await Wait(300);
            typeof(Race).GetField("countdownSteps", Inside)?.SetValue(d.Race, 1);
            w.AutoThrottle = 1; w.AutoSteer = 0;
            await Wait(1200);
            Check(d.Race is { Started: true }, name + ": a race runs first");
            if (easy)
            {
                foreach (var tab in Enumerable.Range(0, w.Tabs.ItemCount)) { w.Tabs.SelectedIndex = tab; await Wait(150); if (w.GetVisualDescendants().OfType<Button>().Any(x => x.IsEffectivelyVisible && ToolTip.GetTip(x) is string s && s.Contains("The original game's physics, on"))) break; }
            }
            await go();
            await Wait(500);
            var from = d.Sim?.Centre ?? default;
            await Wait(1500);
            var to = d.Sim?.Centre ?? default;
            await Seen(w, "over_" + Array.FindIndex(ways, x => x.Name == name), true);
            Check(d.Sim != null, name + ": driving");
            Check(d.Race == null, name + ": the race is over");
            Check((to - from).Length() > 300, $"{name}: the car drives: {(to - from).Length():0} units in 1.5 s");
            Check((w.View.LastDrawnTarget - to).Length() < 400, name + ": and the view goes with it");
            Check(!w.RaceMapShown && w.HudText.Contains("mph") && !w.HudText.Contains("Lap"), name + ": no map and no places left: " + w.HudText.Replace("\n", " / "));
            w.StartRace();
            await Wait(600);
            Check(d.Race != null && w.RaceMapShown, name + ": a race over the drive");
            w.StopDrive();
            await Wait(200);
            if (easy) w.SetMode(true);
        }
        (w.RaceAiDrives, w.RaceOpponents) = (ai, cars);
        w.AutoThrottle = float.NaN; w.AutoSteer = 0;
    }

    public static async Task RunStress(MainWindow w, string shotDir, int seed, double seconds)
    {
        Running = true;
        shots = shotDir;
        Directory.CreateDirectory(shots);
        log = new StreamWriter(Path.Combine(shots, "stress.txt"));
        var rnd = new Random(seed);
        var d = w.Doc;
        // A window that stands still for good must not leave the test (and the program) running
        new Thread(() => { Thread.Sleep((int)((seconds + 40) * 1000)); Log("FAIL the test never ended"); Environment.Exit(3); }) { IsBackground = true }.Start();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var done = new SortedDictionary<string, int>();
        double slowest = 0;
        int checks = 0;
        string last = "", before = "";
        try
        {
            await Wait(1500);
            var cars = d.Game!.CarFolders().ToList();
            w.PickCar(cars.Contains("rc") ? "rc" : cars[0]);
            await Wait(500);
            w.RaceAiDrives = true;
            w.AutoThrottle = 1; w.AutoSteer = 0.25f; // driving on the floor: always moving
            await Seen(w, "seen_start");

            if (seed == -99) { await DriveOverRace(w); return; }
            if (seed <= 0) { await DriverFails(w, -seed); return; }

            // Does the picture move? Standing still is right only while the lights count down
            async Task Moving()
            {
                if (d.Sim == null || w.WindowState == WindowState.Minimized) return;
                if (d.Race is { Started: false } && rnd.Next(4) != 0)
                    typeof(Race).GetField("countdownSteps", Inside)?.SetValue(d.Race, 1);
                var t = System.Diagnostics.Stopwatch.StartNew();
                var a = await Seen(w);
                float t0 = d.Race?.Time ?? d.Sim?.Time ?? 0;
                var car = d.Sim;
                var at = car.Centre;
                checks++;
                while (t.Elapsed.TotalSeconds < 12)
                {
                    await Wait(200);
                    if (d.Sim == null) return;
                    // Your own car too: other cars driving through the picture don't make a race
                    bool drives = d.Sim != car || (car.Centre - at).Length() > 1;
                    if (drives && await Seen(w) != a) { slowest = Math.Max(slowest, t.Elapsed.TotalSeconds); return; }
                }
                float t1 = d.Race?.Time ?? d.Sim?.Time ?? 0;
                Check(false, $"the picture or your car stands still for 12 s while the clock went from {t0:0.0} to {t1:0.0}, after {before}, {last}: {GlState(w)}; status {w.StatusText.Text}");
                await Seen(w, "still_" + checks);
                w.StopDrive();
            }

            var steps = new (string Name, int Weight, Func<Task> Do)[]
            {
                ("F7", 6, () => Key(w, VK_F7)),
                ("F6", 2, () => Key(w, VK_F6)),
                ("Esc", 4, () => Key(w, VK_ESCAPE)),
                ("R", 2, () => Key(w, VK_R)),
                ("race asked again", 4, () => { w.StartRace(); return Task.CompletedTask; }),
                ("Race button", 5, () => Click(w, "A race against")),
                ("Drive button", 2, () => Click(w, "Drive with the arrow")),
                ("another car", 2, () => { w.PickCar(cars[rnd.Next(cars.Count)]); return Task.CompletedTask; }),
                ("tab", 2, () => { w.Tabs.SelectedIndex = rnd.Next(w.Tabs.ItemCount); return Task.CompletedTask; }),
                ("size", 2, () => { w.Width = 1000 + rnd.Next(500); w.Height = 600 + rnd.Next(300); return Task.CompletedTask; }),
                ("minimised", 2, async () => { w.WindowState = WindowState.Minimized; await Wait(100 + rnd.Next(900)); w.WindowState = WindowState.Normal; await Wait(200); }),
                ("maximised", 1, async () => { w.WindowState = WindowState.Maximized; await Wait(300); if (rnd.Next(2) == 0) w.WindowState = WindowState.Normal; }),
                ("Easy or Pro", 2, () => { w.SetMode(!w.ProMode); return Task.CompletedTask; }),
                ("mouse", 2, async () => { var m = new Point(w.View.Bounds.Width / 2, w.View.Bounds.Height / 2); bool l = rnd.Next(2) == 0; await DragWith(w, l ? LDOWN : RDOWN, l ? LUP : RUP, l ? 1 : 2, m, m + new Point(rnd.Next(-150, 150), rnd.Next(-90, 90))); }),
                ("wheel", 1, () => Send(w, WHEEL, new Point(w.View.Bounds.Width / 2, w.View.Bounds.Height / 2), 0, rnd.Next(2) == 0 ? 240 : -240)),
                ("UV editor", 1, async () => { var t = w.OpenUvEditor(); await Wait(400); t?.CloseDiscarding(); await Wait(150); }),
                ("quick F7s", 3, async () => { for (int i = rnd.Next(2, 7); i > 0; i--) { PostMessage(w.TryGetPlatformHandle()!.Handle, 0x100, (IntPtr)VK_F7, (IntPtr)1); PostMessage(w.TryGetPlatformHandle()!.Handle, 0x101, (IntPtr)VK_F7, unchecked((IntPtr)0xC0000001)); await Task.Delay(rnd.Next(60)); } await Wait(50); }),
                ("a picture taken", 1, async () => { using var p = await w.View.Capture(200, true); }),
                ("window busy", 2, () => { Thread.Sleep(300 + rnd.Next(1500)); return Task.CompletedTask; }),
                ("look", 1, () => { var all = Enum.GetValues<ThemeKind>(); Look.Apply(all[rnd.Next(all.Length)]); return Task.CompletedTask; }),
                ("waiting", 2, () => Wait(1500)),
            };
            int total = steps.Sum(s => s.Weight), races = 0;
            while (watch.Elapsed.TotalSeconds < seconds)
            {
                int pick = rnd.Next(total);
                var step = steps.First(s => (pick -= s.Weight) < 0);
                before = last;
                last = step.Name;
                done[step.Name] = done.GetValueOrDefault(step.Name) + 1;
                var was = d.Race;
                w.RaceSameCar = rnd.Next(2) == 0; // the same car: a race starts at once, others are loaded first
                w.RaceOpponents = rnd.Next(0, 6);
                w.RaceLapsHere = rnd.Next(1, 4);
                Log($"{watch.Elapsed.TotalSeconds:0.0} {step.Name}");
                await step.Do();
                if (d.Race != null && d.Race != was) races++;
                await Wait(rnd.Next(5) == 0 ? rnd.Next(600) : 20);
                await Moving();
            }
            Log($"steps: {string.Join(", ", done.Select(x => x.Key + " " + x.Value))}");
            Log($"{races} races started, {checks} looks at the picture, at most {slowest:0.0} s before it moved; {GlState(w)}");
            Check(checks > 5, "looked at the picture " + checks + " times");
            await Seen(w, "seen_end");
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        finally
        {
            Log($"passed {pass}, failed {fail}");
            log.Dispose();
            Environment.Exit(fail == 0 ? 0 : 1);
        }
    }
}
