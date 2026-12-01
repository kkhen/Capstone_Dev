using System;
using System.Collections.Generic;

internal struct MinimapLabelBox
{
    public float X, Y, Width, Height;
    public MinimapLabelBox(float x, float y, float width, float height)
    { X = x; Y = y; Width = width; Height = height; }
    public bool Overlaps(MinimapLabelBox other, float padding) =>
        Math.Abs(X - other.X) < (Width + other.Width) * 0.5f + padding &&
        Math.Abs(Y - other.Y) < (Height + other.Height) * 0.5f + padding;
}

/// <summary>Place readable labels inside the viewport, with no overlap with higher-priority labels/pins.</summary>
internal static class MinimapLabelLayout
{
    public static bool TryPlace(float x, float y, float width, float height, float viewportWidth, float viewportHeight,
        IReadOnlyList<MinimapLabelBox> occupied, out MinimapLabelBox result)
    {
        result = default;
        const float margin = 3, gap = 6;
        if (width <= 0 || height <= 0 || viewportWidth <= 0 || viewportHeight <= 0 ||
            float.IsNaN(x) || float.IsNaN(y) || float.IsInfinity(x) || float.IsInfinity(y) ||
            float.IsNaN(width) || float.IsNaN(height) || float.IsNaN(viewportWidth) || float.IsNaN(viewportHeight) ||
            float.IsInfinity(width) || float.IsInfinity(height) || float.IsInfinity(viewportWidth) || float.IsInfinity(viewportHeight)) return false;
        if (width + margin * 2 > viewportWidth || height + margin * 2 > viewportHeight) return false;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            float dy = attempt == 1 ? height + gap : attempt == 2 ? -height - gap :
                attempt == 3 ? 2 * (height + gap) : attempt == 4 ? -2 * (height + gap) : 0;
            float px = Math.Max(-viewportWidth * 0.5f + width * 0.5f + margin,
                Math.Min(viewportWidth * 0.5f - width * 0.5f - margin, x));
            float py = Math.Max(-viewportHeight * 0.5f + height * 0.5f + margin,
                Math.Min(viewportHeight * 0.5f - height * 0.5f - margin, y + dy));
            var candidate = new MinimapLabelBox(px, py, width, height);
            bool collision = false;
            for (int i = 0; i < occupied.Count; i++)
                if (candidate.Overlaps(occupied[i], gap)) { collision = true; break; }
            if (collision) continue;
            result = candidate;
            return true;
        }
        return false;
    }

    public static string RoomNumber(string label) => label != null && label.StartsWith("Room ", StringComparison.OrdinalIgnoreCase)
        ? label.Substring(5).Trim() : label;
}
