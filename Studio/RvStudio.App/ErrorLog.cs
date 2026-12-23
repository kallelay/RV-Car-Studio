using System.Reflection;
using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.Composition;

namespace RvStudio.App;

/// <summary>Errors the program lives through, written to crash.log next to the settings</summary>
public static class ErrorLog
{
    public static readonly string Path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RvCarStudio", "crash.log");
    static readonly HashSet<string> said = new();

    public static void Write(object what)
    {
        if (AutoScenario.Running) return; // a test run's errors stay out of yours
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.AppendAllText(Path, DateTime.Now.ToString("u") + "  " + what + Environment.NewLine + Environment.NewLine);
        }
        catch (Exception) { }
    }

    /// <summary>The same error many times a second is one line</summary>
    public static void Once(string where, Exception ex)
    {
        if (said.Count < 200 && said.Add(where + ex.GetType() + ex.Message)) Write(where + ": " + ex);
    }

    // ---- drawing ----
    // Avalonia draws all windows in one go. An error in there stops them for good: nothing asks to draw any more, though the
    // program runs on. What's drawn here keeps its errors in; after any other error the drawing is asked for again

    /// <summary>Draw, and keep an error from stopping every window</summary>
    public static void KeepIn(string what, DrawingContext dc, Action<DrawingContext> draw)
    {
        try { draw(dc); }
        catch (Exception ex)
        {
            if (AutoScenario.Running) AutoScenario.NoteCrash(ex);
            Once("drawing " + what, ex);
        }
    }

    static readonly FieldInfo? Ask = typeof(Compositor).GetField("_triggerCommitRequested", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly Queue<DateTime> woken = new();

    /// <summary>After an error: the windows draw on. Not without end, when the same error comes back each time</summary>
    public static void WakeWindows(Visual any)
    {
        var now = DateTime.UtcNow;
        while (woken.Count > 0 && (now - woken.Peek()).TotalSeconds > 10) woken.Dequeue();
        if (woken.Count >= 20) return;
        woken.Enqueue(now);
        try { if (ElementComposition.GetElementVisual(any)?.Compositor is { } c) (Ask?.GetValue(c) as Action)?.Invoke(); }
        catch (Exception) { }
    }
}
