/// <summary>Ranks recent visible observations; acceptance still requires the guide's full-frame check.</summary>
internal static class QrScanSelection
{
    public static int Priority(bool recent, bool visible, bool fresh, bool activeFloor, bool currentCandidate, bool insideFrame,
        bool preferredReference = false)
    {
        if (!recent || !visible || (!fresh && !currentCandidate)) return -1;
        return (fresh ? 32 : 0) + (preferredReference ? 16 : 0) + (insideFrame ? 8 : 0) +
            (currentCandidate ? 4 : 0) + (activeFloor ? 2 : 0);
    }
}
