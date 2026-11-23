using UnityEngine;
using UnityEngine.UI;

/// <summary>A readable heading arrow without a separate sprite asset.</summary>
public sealed class MinimapArrowGraphic : MaskableGraphic
{
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        AddArrow(mesh, 1, Color.white);
        AddArrow(mesh, 0.72f, color);
    }

    private void AddArrow(VertexHelper mesh, float scale, Color tint)
    {
        Rect rect = GetPixelAdjustedRect();
        Vector2 center = rect.center;
        Vector2 size = rect.size * scale;
        int start = mesh.currentVertCount;
        mesh.AddVert(center + new Vector2(0, size.y * 0.5f), tint, Vector2.zero);
        mesh.AddVert(center + new Vector2(-size.x * 0.48f, -size.y * 0.45f), tint, Vector2.zero);
        mesh.AddVert(center + new Vector2(0, -size.y * 0.18f), tint, Vector2.zero);
        mesh.AddVert(center + new Vector2(size.x * 0.48f, -size.y * 0.45f), tint, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2);
        mesh.AddTriangle(start, start + 2, start + 3);
    }
}
