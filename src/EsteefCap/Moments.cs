using System;
using System.Collections.Generic;
using System.Linq;

namespace EsteefCap;

/// <summary>A moment worth clipping: a bookmark the player set, or a loud reaction EsteefCap noticed.</summary>
public sealed record Moment(int Id, double Time, DateTime At, string Game, string Kind, string Note);

/// <summary>
/// Bookmarks and highlight suggestions. They only point into the rolling buffer: a moment can be saved
/// until its footage is pruned (older than the buffer length). Nothing is saved automatically.
/// </summary>
public sealed class Moments
{
    readonly object _gate = new();
    readonly List<Moment> _list = new();
    int _nextId = 1;
    public event Action? Changed;

    public Moment Add(double time, string game, string kind, string note)
    {
        Moment m;
        lock (_gate)
        {
            m = new Moment(_nextId++, time, DateTime.Now - TimeSpan.FromSeconds(Math.Max(0, Clock.Now - time)), game, kind, note);
            _list.Add(m);
        }
        Log.Write($"moment: {kind} at {time:F1}s ({game}) {note}");
        Changed?.Invoke();
        return m;
    }

    /// <summary>Moments whose footage is still in the buffer, newest first.</summary>
    public List<Moment> Live(double oldestBuffered)
    {
        lock (_gate)
        {
            _list.RemoveAll(m => m.Time < oldestBuffered - 1);
            return _list.OrderByDescending(m => m.Time).ToList();
        }
    }

    public void Remove(int id) { lock (_gate) _list.RemoveAll(m => m.Id == id); Changed?.Invoke(); }
}

/// <summary>
/// Spots loud reactions (laughing, shouting) on one audio track: at least 15 dB above the track's recent level
/// and above -35 dBFS, held for 0.6 s or more. One suggestion per 15 s at most.
/// </summary>
public sealed class LoudDetector
{
    readonly Action<double> _fire;
    double _baseline = -60, _loudSince = -1, _lastFire = -1e9;
    public LoudDetector(Action<double> fire) { _fire = fire; }

    int _fed;
    public void Feed(double t, double db)
    {
        if (++_fed < 300) { _baseline += (Math.Max(db, -70) - _baseline) * 0.05; return; }   // 30 s warm-up: learn the level first
        bool loud = db > -35 && db > _baseline + 15;
        if (loud)
        {
            if (_loudSince < 0) _loudSince = t;
            else if (t - _loudSince >= 0.6 && t - _lastFire > 15) { _lastFire = t; _fire(_loudSince); }
        }
        else
        {
            _loudSince = -1;
            // Slow baseline (about 30 s), only from non-loud audio; silence pulls it down slowly too.
            double target = Math.Max(db, -70);
            _baseline += (target - _baseline) * 0.0033;
        }
    }
}
