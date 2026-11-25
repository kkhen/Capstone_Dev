using Unity.AI.Navigation;
using UnityEngine;

/// <summary>Follows anchor position while locking the upright direction accepted at placement.</summary>
[DefaultExecutionOrder(-150)]
public sealed class LevelAnchoredFloor : MonoBehaviour
{
    private Transform anchor;
    private Vector3 markerInAnchor;
    private Quaternion lockedRotation;
    private Vector3 markerInFloor;
    private NavMeshSurface[] surfaces;
    private Vector3 registeredPosition;
    private Quaternion registeredRotation;

    private Vector3 MarkerPosition => anchor.TransformPoint(markerInAnchor);

    public void Bind(Transform floorAnchor, Vector3 localMarker)
    {
        anchor = floorAnchor;
        markerInFloor = localMarker;
        markerInAnchor = anchor.InverseTransformPoint(transform.TransformPoint(localMarker));
        // ShowFloorAtMarkerPose has already made this a yaw-only world rotation.
        // Capture it once: later anchor yaw, pitch and roll must not turn the floor.
        lockedRotation = transform.rotation;
        surfaces = GetComponentsInChildren<NavMeshSurface>();
        registeredPosition = transform.position;
        registeredRotation = transform.rotation;
        enabled = true;
        UpdateFloorPose();
    }

    private void Update() => UpdateFloorPose();

    private void UpdateFloorPose()
    {
        if (anchor == null) return;
        Vector3 offset = Vector3.Scale(markerInFloor, transform.lossyScale);
        Vector3 position = MarkerPosition - lockedRotation * offset;
        bool counteractedAnchorRotation = transform.position != position || transform.rotation != lockedRotation;
        transform.SetPositionAndRotation(position, lockedRotation);

        // Register after correction as NavMesh.onPreUpdate can precede MonoBehaviour.Update.
        // Even if the final level pose is unchanged, onPreUpdate may have registered
        // the inherited, rotated pose before we corrected it this frame.
        if (!counteractedAnchorRotation && transform.position == registeredPosition && transform.rotation == registeredRotation) return;
        foreach (var surface in surfaces)
        {
            if (surface == null || !surface.isActiveAndEnabled || surface.navMeshData == null) continue;
            surface.RemoveData();
            surface.AddData();
        }
        registeredPosition = transform.position;
        registeredRotation = transform.rotation;
    }
}
