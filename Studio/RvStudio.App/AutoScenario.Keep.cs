using RvStudio.Core;

namespace RvStudio.App;

/// <summary>
/// RvCarStudio -rvpath COPY --keep SHOTS: nothing you changed is lost. A change stays "not saved" until it's on disk,
/// whatever is looked at meanwhile; a save that fails keeps it; the drive leaves nothing on the screen behind it.
/// </summary>
public static partial class AutoScenario
{
    public static async Task RunKeep(MainWindow w, string shotDir)
    {
        Running = true;
        shots = shotDir;
        Directory.CreateDirectory(shots);
        log = new StreamWriter(Path.Combine(shots, "keep.txt"));
        var d = w.Doc;
        try
        {
            await Wait(1200);
            Check(d.Car == null || w.CarsListed > 0, "the list of cars");
            w.PickCar("adeon");
            await Wait(500);
            var speed = d.D!.TopSpeed;
            d.Edit("Faster", () => d.D!.TopSpeed = speed + 3);
            d.EndGesture();
            Check(d.Modified, "a change: not saved");
            for (int i = 0; i < w.Tabs.ItemCount; i++)
            {
                w.Tabs.SelectedIndex = i;
                await Wait(120);
                Check(d.Modified && Math.Abs(d.D!.TopSpeed - speed - 3) < 1e-6, $"still not saved after looking at page {i}");
            }
            foreach (var easy in new[] { false, true }) { w.SetMode(easy); await Wait(200); Check(d.Modified, "still not saved in " + (easy ? "Pro" : "Easy")); }

            // A folder stands where the file would be written: the save fails
            var target = d.Car!.Game.WritePath("cars\\adeon\\parameters.txt");
            var had = File.Exists(target) ? File.ReadAllBytes(target) : null;
            Directory.CreateDirectory(target + ".tmp");
            w.Save();
            await Wait(200);
            Directory.Delete(target + ".tmp");
            Check(d.Modified, "a failed save: still not saved: " + w.StatusText.Text);
            Check((had == null) == !File.Exists(target) && (had == null || File.ReadAllBytes(target).SequenceEqual(had)), "and the file on disk is as it was");
            d.Undo();
            await Wait(200);
            Check(!d.Modified, "undone: nothing to save");

            // Drive: its speed and map alone on the view, and all of it gone afterwards
            foreach (var race in new[] { false, true })
            {
                var what = race ? "race" : "drive";
                d.Edit("Faster", () => d.D!.TopSpeed = speed + 3);
                d.EndGesture();
                await Wait(200);
                bool asked = w.StockBannerShown, cube = w.CubeShown;
                if (race) w.StartRace(); else w.StartDrive(SimGround.Flat);
                await Wait(600);
                Check(w.HudShown && !w.StockBannerShown && !w.CubeShown, what + ": nothing over the speed and the map");
                await FullShot(w, what);
                w.StopDrive();
                await Wait(300);
                Check(!w.HudShown && w.CubeShown == cube && w.StockBannerShown == asked, what + " ended: the view is as before");
                if (race) w.StartRace(); else w.StartDrive(SimGround.Flat);
                await Wait(400);
                w.PickCar(race ? "toyeca" : "rc");
                await Wait(500);
                Check(d.Sim == null && !w.HudShown && w.CubeShown == cube, "another car opened during a " + what + ": no speed box left over");
                w.PickCar("adeon");
                await Wait(400);
                Check(Math.Abs(d.D!.TopSpeed - speed) < 1e-6, "adeon as it's saved");
            }
            await LostChecks(w);
        }
        catch (Exception ex) { Check(false, "crashed: " + ex); }
        finally
        {
            Log($"KEEP {pass} passed, {fail} failed");
            log?.Flush();
            Environment.Exit(fail == 0 ? 0 : 1);
        }
    }
}
