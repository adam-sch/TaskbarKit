using System.Diagnostics;

namespace TaskbarKit;

/// <summary>
/// Fades a window in as it opens and out as it closes, through its opacity.
/// The timer only runs during a fade, which lasts about a tenth of a second,
/// so a window that is just sitting there, shown or hidden, costs nothing.
/// </summary>
internal sealed class WindowFade : IDisposable
{
    /// <summary>How long a card, the cheat sheet or the popup takes to come and to go.</summary>
    public const int InMs = 110;
    public const int OutMs = 90;

    private readonly Form _form;
    private readonly double _full;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly Stopwatch _clock = new();
    private double _from;
    private double _to;
    private int _ms;
    private Action? _done;

    /// <param name="full">
    /// The opacity when fully shown. Kept just under 1, because at 1 WinForms
    /// stops the window being a layered one, and it would flicker as a fade
    /// begins and ends.
    /// </param>
    public WindowFade(Form form, double full = 0.999)
    {
        _form = form;
        _full = full;
        _timer.Tick += (_, _) => Step();
    }

    /// <summary>True while the window is on its way out.</summary>
    public bool Leaving => _done != null;

    /// <summary>
    /// Call before showing the window, or to bring back one that is fading
    /// out. A window already fully shown is left as it is.
    /// </summary>
    public void In()
    {
        _done = null;
        double now = _form.Visible ? _form.Opacity : 0;
        if (!_form.Visible)
            _form.Opacity = 0;
        if (now >= _full)
        {
            _timer.Stop();
            return;
        }

        Begin(now, _full, Math.Max(1, (int)(InMs * (_full - now) / _full)));
    }

    /// <summary>Fades the window out, then runs <paramref name="done"/>, which hides it.</summary>
    public void Out(Action done)
    {
        if (!_form.Visible)
        {
            Cancel();
            done();
            return;
        }

        _done = done;
        Begin(_form.Opacity, 0, OutMs);
    }

    /// <summary>Stops where it is, without running what a fade out was to end with.</summary>
    public void Cancel()
    {
        _timer.Stop();
        _done = null;
    }

    private void Begin(double from, double to, int ms)
    {
        _from = from;
        _to = to;
        _ms = ms;
        _clock.Restart();
        _timer.Start();
    }

    private void Step()
    {
        double t = Math.Min(1.0, _clock.ElapsedMilliseconds / (double)_ms);

        // Quick at first and settling at the end.
        double eased = 1 - (1 - t) * (1 - t);
        if (_form.IsDisposed)
        {
            Cancel();
            return;
        }

        _form.Opacity = _from + (_to - _from) * eased;
        if (t < 1.0)
            return;

        _timer.Stop();
        var done = _done;
        _done = null;
        done?.Invoke();
    }

    public void Dispose()
    {
        Cancel();
        _timer.Dispose();
    }
}
