using System;

/// <summary>Times fresh pose samples, with a shorter stable hold after repeated attempts.</summary>
public sealed class ScanStabilityTimer
{
    private readonly float holdDuration;
    private readonly float shorterHold;
    private readonly float relaxAfter;
    private readonly float maximumGap;
    private float attemptStart;
    private float windowStart;
    private float lastSample;

    public int Samples { get; private set; }
    private float RequiredHold(float time) => time - attemptStart >= relaxAfter ? shorterHold : holdDuration;
    public float Progress => GetProgress(lastSample);

    public ScanStabilityTimer(float holdDuration, float shorterHold, float relaxAfter, float maximumGap = 0.75f)
    {
        this.holdDuration = Math.Max(0.1f, holdDuration);
        this.shorterHold = Math.Min(this.holdDuration, Math.Max(0.1f, shorterHold));
        this.relaxAfter = Math.Max(this.holdDuration, relaxAfter);
        this.maximumGap = Math.Max(0.1f, maximumGap);
    }

    public bool AddSample(float time, bool consistent)
    {
        if (float.IsNaN(time) || float.IsInfinity(time))
        {
            Reset();
            return false;
        }
        Expire(time);
        if (Samples == 0)
            attemptStart = time;
        else if (time == lastSample)
            return false; // Re-reading a pose in the same frame is not a fresh sample.

        if (!consistent)
            Samples = 0;
        if (Samples == 0)
            windowStart = time;
        lastSample = time;
        ++Samples;
        return IsReady(time);
    }

    // Tracking providers need not publish another changed pose exactly when the hold ends.
    // The caller still validates tracking and the entire QR's frame bounds every frame.
    public bool IsReady(float time) => IsRecent(time) &&
        Samples >= (time - attemptStart >= relaxAfter ? 1 : 2) &&
        time - windowStart >= RequiredHold(time);

    public float GetProgress(float time) => !IsRecent(time) ? 0 : Math.Min(1,
        Math.Min((time - windowStart) / RequiredHold(time),
            Samples / (time - attemptStart >= relaxAfter ? 1f : 2f)));

    private bool IsRecent(float time) => Samples > 0 && !float.IsNaN(time) && !float.IsInfinity(time) &&
        time >= lastSample && time - lastSample <= maximumGap;

    public bool Expire(float time)
    {
        if (Samples > 0 && (time < lastSample || time - lastSample > maximumGap))
        {
            Reset();
            return true;
        }
        return false;
    }

    public void Reset()
    {
        Samples = 0;
        attemptStart = windowStart = lastSample = 0;
    }
}
