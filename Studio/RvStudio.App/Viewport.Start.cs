using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace RvStudio.App;

/// <summary>
/// The 3D view doesn't stand still for good. A graphics driver can start over (a PC woken from sleep, a driver update, a laptop
/// changing its graphics card, a driver that crashed) or run out of memory. Avalonia then goes on with the link it just lost:
/// the view keeps its last picture while the clock and the cars go on, or the view draws and the window can't show it. So each
/// picture asked for is watched until it's on the screen, and the view is started again when it doesn't come
/// </summary>
public sealed partial class Viewport
{
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(250) };
    int drawnWhenAsked, tries;
    double waited; // seconds the program had time to draw in, not the time it was busy with something else
    DateTime lookedAt, startedAt;
    bool askedAgain, startedAgain, failed;
    readonly HashSet<Task> old = new(); // pictures that were on the screen before this one was asked for
    List<Task> onTheWay = new();        // handed to the window, not there yet when last looked at
    string? why;

    /// <summary>What's wrong when no picture comes for a while, null when all is well</summary>
    public string? Trouble { get; private set; }
    public event Action<string?>? TroubleChanged;
    /// <summary>How often a picture was asked for again, and how often the view was started again (tests)</summary>
    public int AskedAgain, StartedOver;

    static readonly FieldInfo? UpdateField = typeof(OpenGlControlBase).GetField("_update", BindingFlags.Instance | BindingFlags.NonPublic);

    void WatchPictures()
    {
        watch.Tick += (_, _) => LookForPicture();
        // The view is drawn from inside Avalonia's work on all windows. An error that gets out there stops them all: kept in here
        if (UpdateField?.GetValue(this) is Action draw)
            UpdateField.SetValue(this, (Action)(() => { try { draw(); } catch (Exception ex) { NoPicture(ex); } }));
    }

    void NoPicture(Exception ex)
    {
        why = ex is PlatformGraphicsContextLostException ? "the graphics driver started over" : ex.Message;
        ErrorLog.Once("the 3D view", ex);
        Expect();
    }

    /// <summary>A picture was asked for: it has to come</summary>
    void Expect()
    {
        if (watch.IsEnabled) return;
        drawnWhenAsked = FramesDrawn;
        waited = 0;
        lookedAt = DateTime.UtcNow;
        askedAgain = failed = false;
        old.Clear();
        old.UnionWith(Handed().Where(t => t.IsCompletedSuccessfully));
        onTheWay.Clear();
        watch.Start();
    }

    enum Shown { Yes, NotYet, No }

    void LookForPicture()
    {
        bool drawn = FramesDrawn != drawnWhenAsked;
        var shown = drawn ? OnScreen() : Shown.No;
        if (shown == Shown.Yes)
        {
            watch.Stop();
            tries = 0;
            SetTrouble(null);
            if (startedAgain) Status?.Invoke("The 3D view was started again" + (why != null ? ": " + why : ""));
            startedAgain = false;
            why = null;
            return;
        }
        var now = DateTime.UtcNow;
        double since = Math.Min((now - lookedAt).TotalSeconds, 0.3);
        lookedAt = now;
        // Nothing is due while the window is minimised or the view hidden, and a picture on its way isn't asked for twice
        if (shown == Shown.NotYet || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not Window { WindowState: not WindowState.Minimized }) return;
        waited += since;
        if (!drawn && !askedAgain && waited > 0.5)
        {
            askedAgain = true;
            AskedAgain++;
            RequestNextFrameRendering();
        }
        // Starting takes a while on a slow computer: more time after each try
        if (waited < Math.Min((drawn ? 0.7 : 3) * (1 << Math.Min(tries, 6)), 60)) return;
        tries++;
        startedAgain = true;
        if (tries > 1)
            SetTrouble(gl == null && why == null
                ? "The 3D view doesn't start: this computer's graphics driver gives it no OpenGL. A newer driver usually helps. Everything else works."
                : "The 3D view gets no picture from the graphics driver" + (why != null ? " (" + why + ")" : "") + ". It keeps trying. Your car and your changes are safe.");
        StartOver();
    }

    void SetTrouble(string? t)
    {
        if (t == Trouble) return;
        Trouble = t;
        TroubleChanged?.Invoke(t);
    }

    /// <summary>
    /// The view drew, the window couldn't show it: its own link to the graphics driver is a new one, the view's still the old.
    /// Avalonia knows it from each picture handed over, and says nothing
    /// </summary>
    Shown OnScreen()
    {
        // The ones that were on their way last time too: a failed one leaves the list as soon as the next is drawn
        var all = onTheWay.Union(Handed()).ToList();
        onTheWay = all.Where(t => !t.IsCompleted).ToList();
        bool good = all.Any(t => t.IsCompletedSuccessfully && !old.Contains(t));
        if (all.Any(t => t.IsCompleted && !t.IsCompletedSuccessfully))
        {
            failed = true; // from here on only a new good one counts
            old.UnionWith(all.Where(t => t.IsCompletedSuccessfully));
            return Shown.No;
        }
        return good || all.Count == 0 ? Shown.Yes : failed ? Shown.No : Shown.NotYet;
    }

    /// <summary>The last pictures handed to the window, and how that went</summary>
    IEnumerable<Task> Handed()
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        static object? Get(object? o, string name)
        {
            for (var t = o?.GetType(); t != null; t = t.BaseType)
                if (t.GetField(name, F) is { } f) return f.GetValue(o);
            return null;
        }
        if (Get(Get(Get(this, "_resources"), "_swapchain"), "_pendingImages") is not IEnumerable pictures) yield break;
        foreach (var p in pictures)
            if (p?.GetType().GetProperty("LastPresent", F)?.GetValue(p) is Task t) yield return t;
    }

    /// <summary>What was on the graphics card: gone with the old link, or freed with it</summary>
    void ForgetCard()
    {
        meshes.Clear();
        textures.Clear();
        previewId = 0;
        previewVersion = -1;
        whiteTex = 0;
        gl = null;
    }

    protected override void OnOpenGlLost()
    {
        ForgetCard();
        why = "the graphics driver started over";
        startedAgain = true;
        ErrorLog.Once("the 3D view", new InvalidOperationException("The graphics driver started over; the view was started again"));
        // At once the first time, then as the watch says: a driver that's gone for good isn't asked without end
        if ((DateTime.UtcNow - startedAt).TotalSeconds > 5) Dispatcher.UIThread.Post(StartOver);
        else Expect();
    }

    /// <summary>
    /// The view started as new. Avalonia doesn't start again by itself after a lost link; out of the window and in again it does
    /// </summary>
    public void StartOver()
    {
        if (Parent is not Panel home || home.Children.IndexOf(this) is var at && at < 0) return;
        startedAt = DateTime.UtcNow;
        StartedOver++;
        bool focused = IsFocused;
        ForgetCard();
        home.Children.RemoveAt(at);
        home.Children.Insert(at, this);
        if (focused) Focus();
        watch.Stop();
        Expect();
    }
}
