using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

public class IndoorNavigation : MonoBehaviour
{
    [Header("Navigation")]
    [SerializeField] private Transform player;
    [SerializeField] private ARTrackedImageManager m_TrackedImageManager;
    [SerializeField] private ARAnchorManager m_AnchorManager;
    [SerializeField] private LineRenderer line;

    [Serializable]
    private class FloorMarker
    {
        public string imageName;
        public GameObject floorPrefab;
        public Transform origin;
    }

    [Header("Floor Selection")]
    [Tooltip("Map each reference image to its floor prefab and placement point.")]
    [SerializeField] private FloorMarker[] floorMarkers = Array.Empty<FloorMarker>();

    [Header("QR Scan Guide")]
    [SerializeField] private QrScanGuide scanGuide;

    [Header("Room Selection")]
    [SerializeField] private TMP_Dropdown roomDropdown;
    [SerializeField] private TMP_InputField roomInput;

    private List<NavigationTarget> navigationTargets = new List<NavigationTarget>();
    private NavigationTarget selectedTarget;

    private NavMeshSurface navMeshSurface;
    private NavMeshPath navMeshPath;
    private GameObject navigationBase;
    private GameObject activeFloorPrefab;
    private TrackableId? activeImageId;
    private HashSet<TrackableId> previouslyTrackedImages = new HashSet<TrackableId>();
    private ARAnchor floorAnchor;
    private TrackableId? pendingAnchorImageId;
    private int anchorRequestVersion;
    private ARTrackedImage scanCandidate;
    private bool scanPoseUpdated;

    // Read-only state for the minimap; navigation and placement stay owned here.
    public Transform ActiveEnvironment => navigationBase != null ? navigationBase.transform : null;
    public GameObject ActiveFloorPrefab => activeFloorPrefab;
    public string ActiveFloorName => activeFloorPrefab != null ? activeFloorPrefab.name : "Floor map";
    public Transform Destination => selectedTarget != null ? selectedTarget.transform : null;
    public bool IsPlacingFloor => pendingAnchorImageId.HasValue;
    public bool IsPreparingScan { get; private set; }

#if UNITY_EDITOR
    public const string EditorPreviewSessionKey = "Capstone.FloorPreviewImage";
    private bool editorPreviewActive;
#endif

    private void Start()
    {
        navMeshPath = new NavMeshPath();
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        // The first option means that no destination has been chosen yet.
        roomDropdown.ClearOptions();
        roomDropdown.AddOptions(new List<string> { "Select a room" });
        roomDropdown.interactable = false;
        roomDropdown.onValueChanged.AddListener(SelectFromDropdown);

        roomInput.text = "";
        roomInput.interactable = false;
        roomInput.onEndEdit.AddListener(SelectFromInput);

        line.positionCount = 0;

#if UNITY_EDITOR
        string previewImage = UnityEditor.SessionState.GetString(EditorPreviewSessionKey, "");
        UnityEditor.SessionState.EraseString(EditorPreviewSessionKey);
        if (!string.IsNullOrEmpty(previewImage))
            StartCoroutine(StartEditorPreview(previewImage));
#endif
    }

    private void Update()
    {
        UpdateScanPlacement();

        if (navigationBase == null ||
            selectedTarget == null ||
            navMeshSurface == null)
        {
            line.positionCount = 0;
            return;
        }

        bool pathFound = NavMesh.CalculatePath(
            player.position,
            selectedTarget.transform.position,
            NavMesh.AllAreas,
            navMeshPath
        );

        if (pathFound && navMeshPath.status == NavMeshPathStatus.PathComplete)
        {
            line.positionCount = navMeshPath.corners.Length;
            line.SetPositions(navMeshPath.corners);
        }
        else
        {
            line.positionCount = 0;
        }
    }

    private void OnEnable()
    {
        m_TrackedImageManager.trackablesChanged.AddListener(OnChanged);
    }

    private void OnDisable()
    {
        m_TrackedImageManager.trackablesChanged.RemoveListener(OnChanged);
        previouslyTrackedImages.Clear();
        scanCandidate = null;
        scanPoseUpdated = IsPreparingScan = false;
        scanGuide?.ResetScan();
        CancelPendingAnchor();
    }

    private void OnDestroy()
    {
        CancelPendingAnchor();
        if (navigationBase != null)
        {
            navigationBase.SetActive(false);
            Destroy(navigationBase);
        }
        ReleaseAnchor(m_AnchorManager, floorAnchor);
        roomDropdown.onValueChanged.RemoveListener(SelectFromDropdown);
        roomInput.onEndEdit.RemoveListener(SelectFromInput);
    }

    private void OnChanged(
        ARTrackablesChangedEventArgs<ARTrackedImage> eventArgs)
    {
#if UNITY_EDITOR
        // Simulation images must not replace the floor explicitly chosen for testing.
        if (editorPreviewActive)
            return;
#endif
        ARTrackedImage newlyTrackedImage = null;
        ARTrackedImage activeImage = null;
        ARTrackedImage pendingImage = null;
        ARTrackedImage guidingImage = null;
        ARTrackedImage fallbackImage = null;
        var currentlyTrackedImages = new HashSet<TrackableId>();

        foreach (var image in m_TrackedImageManager.trackables)
        {
            // Limited/lost image poses must not move the floor.
            if (image.trackingState != TrackingState.Tracking ||
                FindFloorMarker(image.referenceImage.name) == null)
                continue;

            currentlyTrackedImages.Add(image.trackableId);
            if (fallbackImage == null)
                fallbackImage = image;
            if (activeImageId == image.trackableId)
                activeImage = image;
            if (pendingAnchorImageId == image.trackableId)
                pendingImage = image;
            if (scanCandidate == image)
                guidingImage = image;
            if (newlyTrackedImage == null && !previouslyTrackedImages.Contains(image.trackableId))
                newlyTrackedImage = image;
        }

        previouslyTrackedImages = currentlyTrackedImages;

        // Prefer a new scan, then finish any pending placement. This avoids
        // canceling an async floor switch just because the old QR is still visible.
        ARTrackedImage placementImage = newlyTrackedImage ?? pendingImage ?? guidingImage ?? activeImage ?? fallbackImage;
        if (scanCandidate != placementImage)
        {
            scanGuide?.ResetScan();
            scanPoseUpdated = false;
        }
        scanCandidate = placementImage;
        if (placementImage != null)
            scanPoseUpdated |= eventArgs.added.Contains(placementImage) || eventArgs.updated.Contains(placementImage);
    }

    private void UpdateScanPlacement()
    {
        IsPreparingScan = false;
#if UNITY_EDITOR
        if (editorPreviewActive) return;
#endif
        ARTrackedImage placementImage = scanCandidate;
        bool freshSample = scanPoseUpdated;
        scanPoseUpdated = false;
        if (placementImage == null || placementImage.trackingState != TrackingState.Tracking)
        {
            scanGuide?.ResetScan();
            CancelPendingAnchor();
            return;
        }

        FloorMarker marker = FindFloorMarker(placementImage.referenceImage.name);
        if (marker == null) return;
        if (floorAnchor != null && activeFloorPrefab == marker.floorPrefab)
        {
            // Once accepted, the anchor owns this floor's pose. Looking back at
            // the same QR must not make the whole environment jump into a new pose.
            CancelPendingAnchor();
            scanGuide?.ResetScan();
            return;
        }

        bool useGuide = scanGuide != null && scanGuide.isActiveAndEnabled;
        IsPreparingScan = useGuide;
        if (pendingAnchorImageId == placementImage.trackableId)
        {
            if (useGuide && !scanGuide.IsImageInsideFrame(placementImage))
            {
                CancelPendingAnchor();
                scanGuide.ResetScan();
            }
            return;
        }

        CancelPendingAnchor();

        if (m_AnchorManager == null || !m_AnchorManager.isActiveAndEnabled ||
            m_AnchorManager.subsystem == null || !m_AnchorManager.subsystem.running)
        {
            IsPreparingScan = false;
            scanGuide?.ResetScan();
            return;
        }

        Pose pose = new Pose(placementImage.transform.position, placementImage.transform.rotation);
        if (!useGuide || scanGuide.TryGetStablePose(placementImage, freshSample, out pose))
            AnchorFloorAsync(marker, placementImage, pose);
    }

    private async void AnchorFloorAsync(FloorMarker marker, ARTrackedImage image, Pose acceptedPose)
    {
        int requestVersion = ++anchorRequestVersion;
        pendingAnchorImageId = image.trackableId;
        ARAnchorManager manager = m_AnchorManager;
        ARAnchor createdAnchor = null;

        try
        {
            // Preserve the existing level-floor/yaw alignment. The anchor is
            // created near the QR, rather than tracking the image every frame.
            Pose imagePose = acceptedPose;
            var anchorPose = new Pose(imagePose.position,
                Quaternion.Euler(0, imagePose.rotation.eulerAngles.y, 0));
            var result = await manager.TryAddAnchorAsync(anchorPose);
            if (result.status.IsSuccess())
                createdAnchor = result.value;

            // A late completion must not replace a newer scan or recreate a floor
            // after the controller has been disabled/destroyed or previewed.
            if (this == null || !isActiveAndEnabled || requestVersion != anchorRequestVersion)
                return;

            if (createdAnchor == null)
            {
                Debug.LogWarning($"Could not anchor {marker.floorPrefab.name}: {result.status}. " +
                    "Keep the QR visible and try again.");
                return;
            }

            if (image == null || image.trackingState != TrackingState.Tracking)
                return;
            if (scanGuide != null && scanGuide.isActiveAndEnabled && !scanGuide.IsImageInsideFrame(image))
                return;

            ARAnchor previousAnchor = floorAnchor;
            Transform anchorTransform = createdAnchor.transform;
            ShowFloorAtMarkerPose(marker, new Pose(anchorTransform.position, anchorTransform.rotation));
            navigationBase.transform.SetParent(anchorTransform, true);
            createdAnchor.gameObject.name = marker.floorPrefab.name + " Anchor";
            floorAnchor = createdAnchor;
            createdAnchor = null; // Ownership transferred to the active floor.
            activeImageId = image.trackableId;
            scanGuide?.ResetScan();
            ReleaseAnchor(manager, previousAnchor);
            Debug.Log($"Anchored {marker.floorPrefab.name} using {image.referenceImage.name}. " +
                "Further updates from this QR will not reposition the floor.");
        }
        catch (Exception exception)
        {
            if (this != null && requestVersion == anchorRequestVersion)
                Debug.LogWarning($"Floor anchor creation failed: {exception.Message}");
        }
        finally
        {
            // Failed or superseded requests must not leak an unused native anchor.
            ReleaseAnchor(manager, createdAnchor);
            if (this != null && requestVersion == anchorRequestVersion)
                pendingAnchorImageId = null;
        }
    }

    private void CancelPendingAnchor()
    {
        if (!pendingAnchorImageId.HasValue)
            return;

        ++anchorRequestVersion;
        pendingAnchorImageId = null;
    }

    private static void ReleaseAnchor(ARAnchorManager manager, ARAnchor anchor)
    {
        if (anchor == null)
            return;

        if (manager != null && manager.isActiveAndEnabled && manager.subsystem != null &&
            manager.TryRemoveAnchor(anchor))
            return;

        // During scene/session teardown, the provider may already be stopped.
        Destroy(anchor.gameObject);
    }

    private void ShowFloorAtMarkerPose(FloorMarker marker, Pose markerPose)
    {
        Transform origin = marker.origin;
        Transform prefabRoot = marker.floorPrefab.transform;
        Vector3 localOriginPosition = prefabRoot.InverseTransformPoint(origin.position);
        Quaternion localOriginRotation = Quaternion.Inverse(prefabRoot.rotation) * origin.rotation;
        Quaternion floorRotation = Quaternion.Euler(
            0, markerPose.rotation.eulerAngles.y - localOriginRotation.eulerAngles.y, 0);
        Vector3 floorPosition = markerPose.position -
            floorRotation * Vector3.Scale(localOriginPosition, prefabRoot.localScale);

        if (navigationBase == null || activeFloorPrefab != marker.floorPrefab)
        {
            if (navigationBase != null)
            {
                // Disable immediately so the previous floor's NavMesh is removed
                // before the new floor is registered. Destroy completes this frame.
                navigationBase.SetActive(false);
                Destroy(navigationBase);
            }

            navigationBase = Instantiate(marker.floorPrefab, floorPosition, floorRotation);
            activeFloorPrefab = marker.floorPrefab;

            navigationTargets = navigationBase
                .GetComponentsInChildren<NavigationTarget>(true)
                .OrderBy(target => target.gameObject.name)
                .ToList();

            navMeshSurface = navigationBase
                .GetComponentInChildren<NavMeshSurface>();

            if (navMeshSurface == null || navMeshSurface.navMeshData == null)
                Debug.LogWarning($"{activeFloorPrefab.name} needs baked navigation data. " +
                    "Use Tools > Capstone > Bake 3rd Floor Navigation before testing this floor.");

            selectedTarget = null;
            line.positionCount = 0;

            FillRoomDropdown();
        }
        else
        {
            navigationBase.transform.SetPositionAndRotation(floorPosition, floorRotation);
        }
    }

#if UNITY_EDITOR
    private System.Collections.IEnumerator StartEditorPreview(string imageName)
    {
        // Allow the simulation camera to initialize before positioning the floor.
        yield return null;
        PreviewFloorInEditor(imageName);
    }

    public void PreviewFloorInEditor(string imageName)
    {
        if (!Application.isPlaying)
            return;

        FloorMarker marker = FindFloorMarker(imageName);
        if (marker == null)
        {
            Debug.LogError($"No floor is configured for editor preview image '{imageName}'. Reload SampleScene.");
            return;
        }

        editorPreviewActive = true;
        CancelPendingAnchor();
        if (navigationBase != null)
            navigationBase.transform.SetParent(null, true);
        ReleaseAnchor(m_AnchorManager, floorAnchor);
        floorAnchor = null;
        // Put the marker's floor-level origin underneath the simulated camera.
        Vector3 markerPosition = new Vector3(player.position.x, 0, player.position.z);
        ShowFloorAtMarkerPose(marker, new Pose(markerPosition, Quaternion.identity));
        if (navMeshSurface != null && navMeshSurface.navMeshData != null)
        {
            // Start on a walkable point rather than inside a wall at the origin.
            if (NavMesh.SamplePosition(markerPosition, out NavMeshHit startPoint, 5, NavMesh.AllAreas))
            {
                Vector3 shift = markerPosition - startPoint.position;
                shift.y = 0;
                navigationBase.transform.position += shift;
                navMeshSurface.RemoveData();
                navMeshSurface.AddData();
            }
        }

        UnityEditor.Selection.activeGameObject = navigationBase;
        if (UnityEditor.SceneView.lastActiveSceneView != null)
            UnityEditor.SceneView.lastActiveSceneView.FrameSelected();
        Debug.Log($"Editor preview: {marker.floorPrefab.name}. Select a room in Game view; inspect the path in Scene view.");
    }
#endif

    private FloorMarker FindFloorMarker(string imageName)
    {
        foreach (FloorMarker mapping in floorMarkers)
        {
            if (mapping != null && mapping.floorPrefab != null && mapping.origin != null &&
                mapping.origin.IsChildOf(mapping.floorPrefab.transform) &&
                string.Equals(mapping.imageName, imageName, StringComparison.Ordinal))
                return mapping;
        }

        return null;
    }

    private void FillRoomDropdown()
    {
        var options = new List<string> { "Select a room" };

        foreach (NavigationTarget target in navigationTargets)
            options.Add(target.gameObject.name);

        roomDropdown.ClearOptions();
        roomDropdown.AddOptions(options);
        roomDropdown.SetValueWithoutNotify(0);
        roomDropdown.RefreshShownValue();

        roomInput.SetTextWithoutNotify("");

        roomDropdown.interactable = navigationTargets.Count > 0;
        roomInput.interactable = navigationTargets.Count > 0;

        Debug.Log($"Found {navigationTargets.Count} room targets.");
    }

    private void SelectFromDropdown(int dropdownIndex)
    {
        // Index 0 is the "Select a room" placeholder.
        if (dropdownIndex == 0)
        {
            selectedTarget = null;
            line.positionCount = 0;
            return;
        }

        selectedTarget = navigationTargets[dropdownIndex - 1];
        roomInput.SetTextWithoutNotify(selectedTarget.gameObject.name);

        Debug.Log("Navigating to " + selectedTarget.gameObject.name);
    }

    private void SelectFromInput(string typedText)
    {
        string requestedRoom = NormalizeRoomName(typedText);

        if (string.IsNullOrWhiteSpace(requestedRoom))
            return;

        NavigationTarget match = navigationTargets.FirstOrDefault(target =>
            string.Equals(
                NormalizeRoomName(target.gameObject.name),
                requestedRoom,
                StringComparison.OrdinalIgnoreCase
            )
        );

        if (match == null)
        {
            Debug.LogWarning("Room not found: " + typedText);
            return;
        }

        selectedTarget = match;

        // Keep the dropdown and input field showing the same destination.
        int dropdownIndex = navigationTargets.IndexOf(match) + 1;
        roomDropdown.SetValueWithoutNotify(dropdownIndex);
        roomDropdown.RefreshShownValue();
        roomInput.SetTextWithoutNotify(match.gameObject.name);

        Debug.Log("Navigating to " + match.gameObject.name);
    }

    private static string NormalizeRoomName(string value)
    {
        value = value.Trim();

        if (value.StartsWith("Room ", StringComparison.OrdinalIgnoreCase))
            value = value.Substring(5).Trim();

        return value;
    }
}
