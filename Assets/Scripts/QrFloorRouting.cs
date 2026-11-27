using System;
using System.Collections.Generic;

/// <summary>Routes indistinguishable printed markers using the chosen destination.</summary>
internal static class QrFloorRouting
{
    public static bool IsSharedPattern(string imageName, IEnumerable<string> sharedPatternImages)
    {
        if (string.IsNullOrEmpty(imageName) || sharedPatternImages == null) return false;
        foreach (string shared in sharedPatternImages)
            if (string.Equals(imageName, shared, StringComparison.Ordinal)) return true;
        return false;
    }

    public static string ResolveImageName(string observed, string requested, IEnumerable<string> sharedPatternImages)
    {
        if (string.IsNullOrEmpty(observed)) return null;
        if (!IsSharedPattern(observed, sharedPatternImages)) return observed;
        // These existing prints share a QR pattern. Their reported reference name
        // cannot identify the floor; the selected destination supplies that choice.
        if (IsSharedPattern(requested, sharedPatternImages)) return requested;
        return string.IsNullOrEmpty(requested) ? null : observed;
    }
}
