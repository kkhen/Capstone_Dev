using System;

/// <summary>Runs periodic work once when due, without catch-up bursts after a slow frame.</summary>
public sealed class RefreshCadence
{
    private bool started;
    private double lastCheck;
    private double nextRefresh;

    public bool ShouldRun(double now, double interval, bool force = false)
    {
        if (double.IsNaN(now) || double.IsInfinity(now))
        {
            Reset();
            return false;
        }
        bool due = !started || force || now < lastCheck || now >= nextRefresh;
        lastCheck = now;
        if (!due) return false;
        started = true;
        nextRefresh = now + Math.Max(0.001, interval);
        return true;
    }

    public void Reset() => started = false;
}
