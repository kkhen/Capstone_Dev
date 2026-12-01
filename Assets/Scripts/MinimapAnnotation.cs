using UnityEngine;

public enum MinimapAnnotationKind { Room, Hallway, Restroom, Elevator, Hazard }

/// <summary>Editable map-only label anchor; never a navigation destination or collider.</summary>
[DisallowMultipleComponent]
public sealed class MinimapAnnotation : MonoBehaviour
{
    [SerializeField] private string label;
    [SerializeField] private MinimapAnnotationKind kind;
    [Tooltip("Original destination path, used to highlight the selected room.")]
    [SerializeField] private string targetPath;
    [SerializeField] private bool showInCompact = true;
    [Tooltip("Optional label adjustment in canvas units; the anchor stays at its map location.")]
    [SerializeField] private Vector2 labelOffset;

    public string Label => string.IsNullOrWhiteSpace(label) ? gameObject.name : label;
    public MinimapAnnotationKind Kind => kind;
    public string TargetPath => targetPath;
    public bool ShowInCompact => showInCompact;
    public Vector2 LabelOffset => labelOffset;

#if UNITY_EDITOR
    public void Configure(string text, MinimapAnnotationKind category, string path = "", bool compact = true)
    {
        label = text;
        kind = category;
        targetPath = path;
        showInCompact = compact;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = kind == MinimapAnnotationKind.Hazard ? new Color(1, 0.65f, 0) : new Color(0.5f, 0.1f, 0.2f);
        Gizmos.DrawWireSphere(transform.position, 0.3f);
    }

    private void OnDrawGizmos()
    {
        if (!Application.isPlaying) UnityEditor.Handles.Label(transform.position, Label);
    }
#endif
}
