using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using Unity.Profiling;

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

    [Header("Existing Printed Markers")]
    [Tooltip("References with the same printed QR pattern. Their floor is chosen by the destination. Remove names after replacing them with distinct prints.")]
    [SerializeField] private string[] sharedPatternImages = { "QR_3", "QR_4", "QR_5" };

    [Header("QR Scan Guide")]
    [SerializeField] private QrScanGuide scanGuide;

    [Header("Room Selection")]
    [SerializeField] private TMP_Dropdown roomDropdown;
    [SerializeField] private TMP_InputField roomInput;

    [Header("Room Preview")]
    [SerializeField] private NavigationMinimap minimap;
    [SerializeField] private RoomSelectionPopup roomPopup;

    [Header("Privacy and Camera")]
    [SerializeField] private NavigationCameraAccess cameraAccess;
    [SerializeField] private NavigationPrivacySafety privacySafety;

    [Header("Navigation Performance")]
    [Min(0.05f)] [SerializeField] private float pathRefreshInterval = 0.2f;
    [Min(0.01f)] [SerializeField] private float pathMovementThreshold = 0.1f;

    private readonly List<RoomChoice> roomChoices = new List<RoomChoice>();
    private RoomChoice selectedRoom;
    private bool navigationRequested;
    private bool updatingRoomSelection;
    private RoomInputSuggestions roomSuggestions;
    private NavigationTarget selectedTarget;

    private NavMeshSurface navMeshSurface;
    private NavMeshPath navMeshPath;
    private readonly RefreshCadence pathCadence = new RefreshCadence();
    private static readonly ProfilerMarker PathMarker = new ProfilerMarker("Capstone.Navigation.Path");
    private Vector3[] pathCorners = new Vector3[64];
    private bool pathDirty = true;
    private bool completePath;
    private Vector3 lastPathStart;
    private Vector3 lastPathTarget;
    private Vector3 lastPathFloorPosition;
    private Quaternion lastPathFloorRotation;
    private GameObject navigationBase;
    private GameObject activeFloorPrefab;
    private ARAnchor floorAnchor;
    private TrackableId? pendingAnchorImageId;
    private GameObject pendingFloorPrefab;
    private string pendingImageName;
    private bool pendingSharedPattern;
    private int anchorRequestVersion;
    private ARTrackedImage scanCandidate;
    private bool scanPoseUpdated;
    private double lastCandidateUpdate = double.NegativeInfinity;
    private const double MaximumCandidateAge = 0.75;
    private GameObject detectedFloorPrefab;

    // Read-only state for the minimap; navigation and placement stay owned here.
    public Transform ActiveEnvironment => navigationBase != null ? navigationBase.transform : null;
    public GameObject ActiveFloorPrefab => activeFloorPrefab;
    public string ActiveFloorName => activeFloorPrefab != null ? activeFloorPrefab.name : "Floor map";
    public Transform Destination => selectedTarget != null ? selectedTarget.transform : null;
    public bool IsPlacingFloor => pendingAnchorImageId.HasValue;
    public string PlacingFloorName => pendingFloorPrefab != null ? pendingFloorPrefab.name : "Floor";
    public string PlacingImageName => pendingImageName;
    public bool PlacingSharedPattern => pendingSharedPattern;
    public string DetectedFloorName => detectedFloorPrefab != null ? detectedFloorPrefab.name : null;
    public string DetectedImageName { get; private set; }
    public bool IsSharedPatternScan { get; private set; }
    public bool NeedsDestinationForScan { get; private set; }
    public bool HasRoute => completePath && line != null && line.positionCount > 1;
    public bool IsScanningDifferentFloor => detectedFloorPrefab != null && detectedFloorPrefab != activeFloorPrefab;
    public bool IsWrongFloorScan => detectedFloorPrefab != null && navigationRequested && selectedRoom != null &&
        detectedFloorPrefab != selectedRoom.FloorPrefab;
    public bool IsPreparingScan { get; private set; }
    public RoomChoice SelectedRoom => selectedRoom;
    public bool NavigationRequested => navigationRequested;
    public bool CanUseAr
    {
        get
        {
#if UNITY_EDITOR
            if (editorPreviewActive) return true;
#endif
            return cameraAccess == null || cameraAccess.IsRunning;
        }
    }
    public bool NeedsFloorScan => navigationRequested && selectedRoom != null &&
        (navigationBase == null || activeFloorPrefab != selectedRoom.FloorPrefab);
    public bool IsScanningPaused => !CanUseAr || (privacySafety != null && privacySafety.IsOpen) ||
        (roomPopup != null && roomPopup.IsOpen) ||
        (minimap != null && minimap.IsPreviewingRoom);

#if UNITY_EDITOR
    public const string EditorPreviewSessionKey = "Capstone.FloorPreviewImage";
    private bool editorPreviewActive;
#endif

    private void Start()
    {
        navMeshPath = new NavMeshPath();
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        BuildRoomCatalog();
        FillRoomDropdown();
        roomDropdown.onValueChanged.AddListener(SelectFromDropdown);

        roomSuggestions = roomInput.GetComponent<RoomInputSuggestions>();
        if (roomSuggestions == null) roomSuggestions = roomInput.gameObject.AddComponent<RoomInputSuggestions>();
        roomSuggestions.Initialize(roomInput, roomChoices, ChooseRoom);
        // Submit only on Enter/Done. Losing focus while tapping a suggestion is not a submission.
        roomInput.onSubmit.AddListener(SelectFromInput);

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

        if (!CanUseAr || navigationBase == null ||
            selectedTarget == null ||
            navMeshSurface == null)
        {
            if (line.positionCount != 0) line.positionCount = 0;
            pathDirty = true;
            completePath = false;
            pathCadence.Reset();
            return;
        }

        if (!pathCadence.ShouldRun(Time.unscaledTimeAsDouble, pathRefreshInterval, pathDirty))
            return;
        Vector3 start = player.position;
        Vector3 target = selectedTarget.transform.position;
        Transform floor = navigationBase.transform;
        bool moved = (start - lastPathStart).sqrMagnitude >= pathMovementThreshold * pathMovementThreshold ||
            target != lastPathTarget || floor.position != lastPathFloorPosition || floor.rotation != lastPathFloorRotation;
        if (!pathDirty && completePath && !moved)
            return;

        using (PathMarker.Auto())
        {
            bool found = NavMesh.CalculatePath(start, target, NavMesh.AllAreas, navMeshPath);
            completePath = found && navMeshPath.status == NavMeshPathStatus.PathComplete;
            if (completePath)
            {
                // Grow only when needed; avoid allocating navMeshPath.corners arrays every frame.
                int count = navMeshPath.GetCornersNonAlloc(pathCorners);
                while (count == pathCorners.Length)
                {
                    Array.Resize(ref pathCorners, pathCorners.Length * 2);
                    count = navMeshPath.GetCornersNonAlloc(pathCorners);
                }
                line.positionCount = count;
                for (int i = 0; i < count; ++i) line.SetPosition(i, pathCorners[i]);
            }
            else if (line.positionCount != 0)
                line.positionCount = 0;
        }
        pathDirty = false;
        lastPathStart = start;
        lastPathTarget = target;
        lastPathFloorPosition = floor.position;
        lastPathFloorRotation = floor.rotation;
    }

    private void OnEnable()
    {
        m_TrackedImageManager.trackablesChanged.AddListener(OnChanged);
    }

    private void OnDisable()
    {
        pathDirty = true;
        pathCadence.Reset();
        m_TrackedImageManager.trackablesChanged.RemoveListener(OnChanged);
        scanCandidate = null;
        lastCandidateUpdate = double.NegativeInfinity;
        detectedFloorPrefab = null;
        DetectedImageName = null;
        IsSharedPatternScan = NeedsDestinationForScan = false;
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
        roomInput.onSubmit.RemoveListener(SelectFromInput);
    }

    private void OnChanged(
        ARTrackablesChangedEventArgs<ARTrackedImage> eventArgs)
    {
#if UNITY_EDITOR
        // Simulation images must not replace the floor explicitly chosen for testing.
        if (editorPreviewActive)
            return;
#endif
        ARTrackedImage placementImage = null;
        int bestPriority = -1;
        bool selectedFresh = false;
        double now = Time.unscaledTimeAsDouble;
        bool useGuide = scanGuide != null && scanGuide.isActiveAndEnabled;
        string requestedImageName = RequestedMarkerName();

        foreach (var image in m_TrackedImageManager.trackables)
        {
            string observedName = image.referenceImage.name;
            // Limited/lost image poses must not move the floor.
            if (image.trackingState != TrackingState.Tracking || FindFloorMarker(observedName) == null)
                continue;
            FloorMarker imageMarker = ResolveMarkerForScan(observedName, requestedImageName);
            bool fresh = eventArgs.added.Contains(image) || eventArgs.updated.Contains(image);
            bool current = scanCandidate == image;
            bool recent = fresh || (current && now - lastCandidateUpdate <= MaximumCandidateAge);
            bool visible = !useGuide || scanGuide.IsImageVisible(image);
            bool insideFrame = visible && (!useGuide || scanGuide.IsImageInsideFrame(image));
            int priority = QrScanSelection.Priority(recent, visible, fresh,
                imageMarker != null && imageMarker.floorPrefab == activeFloorPrefab, current, insideFrame,
                string.Equals(observedName, requestedImageName, StringComparison.Ordinal));
            if (priority <= bestPriority) continue;
            bestPriority = priority;
            placementImage = image;
            selectedFresh = fresh;
        }
        if (scanCandidate != placementImage)
        {
            scanGuide?.ResetScan();
            scanPoseUpdated = false;
            lastCandidateUpdate = double.NegativeInfinity;
        }
        scanCandidate = placementImage;
        if (placementImage != null && selectedFresh)
        {
            lastCandidateUpdate = now;
            scanPoseUpdated = true;
        }
    }

    private void UpdateScanPlacement()
    {
        IsPreparingScan = false;
        detectedFloorPrefab = null;
        DetectedImageName = null;
        IsSharedPatternScan = NeedsDestinationForScan = false;
#if UNITY_EDITOR
        if (editorPreviewActive) return;
#endif
        if (IsScanningPaused)
        {
            scanPoseUpdated = false;
            scanGuide?.ResetScan();
            CancelPendingAnchor();
            return;
        }
        // Framing and pose stability were checked before this request started.
        // Losing sight of the accepted QR must not cancel an otherwise valid placement.
        if (pendingAnchorImageId.HasValue)
        {
            scanPoseUpdated = false;
            return;
        }
        ARTrackedImage placementImage = scanCandidate;
        bool freshSample = scanPoseUpdated;
        scanPoseUpdated = false;
        if (placementImage == null || placementImage.trackingState != TrackingState.Tracking ||
            Time.unscaledTimeAsDouble - lastCandidateUpdate > MaximumCandidateAge)
        {
            scanGuide?.ResetScan();
            CancelPendingAnchor();
            return;
        }

        string observedName = placementImage.referenceImage.name;
        if (FindFloorMarker(observedName) == null) return;
        bool useGuide = scanGuide != null && scanGuide.isActiveAndEnabled;
        if (useGuide && !scanGuide.IsImageVisible(placementImage))
        {
            scanGuide.ResetScan();
            return;
        }
        DetectedImageName = observedName;
        IsSharedPatternScan = QrFloorRouting.IsSharedPattern(observedName, sharedPatternImages);
        FloorMarker marker = ResolveMarkerForScan(observedName, RequestedMarkerName());
        if (marker == null)
        {
            NeedsDestinationForScan = IsSharedPatternScan;
            scanGuide?.ResetScan();
            return;
        }
        detectedFloorPrefab = marker.floorPrefab;
        if (navigationRequested && selectedRoom != null && marker.floorPrefab != selectedRoom.FloorPrefab)
        {
            CancelPendingAnchor();
            scanGuide?.ResetScan();
            return;
        }
        if (floorAnchor != null && activeFloorPrefab == marker.floorPrefab)
        {
            // Once accepted, the anchor owns this floor's pose. Looking back at
            // the same QR must not make the whole environment jump into a new pose.
            CancelPendingAnchor();
            scanGuide?.ResetScan();
            return;
        }

        IsPreparingScan = useGuide;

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
        TrackableId acceptedImageId = image.trackableId;
        string acceptedImageName = image.referenceImage.name;
        pendingAnchorImageId = acceptedImageId;
        pendingFloorPrefab = marker.floorPrefab;
        pendingImageName = acceptedImageName;
        pendingSharedPattern = QrFloorRouting.IsSharedPattern(acceptedImageName, sharedPatternImages);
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

            if (IsScanningPaused || (navigationRequested && selectedRoom != null && marker.floorPrefab != selectedRoom.FloorPrefab))
                return;

            ARAnchor previousAnchor = floorAnchor;
            Transform anchorTransform = createdAnchor.transform;
            // Keep the accepted QR alignment through anchor creation, even if the
            // provider returns a slightly different pose for the new anchor.
            ShowFloorAtMarkerPose(marker, acceptedPose);
            navigationBase.transform.SetParent(anchorTransform, worldPositionStays: true);
            Vector3 markerInFloor = marker.floorPrefab.transform.InverseTransformPoint(marker.origin.position);
            var levelFloor = navigationBase.GetComponent<LevelAnchoredFloor>();
            if (levelFloor == null) levelFloor = navigationBase.AddComponent<LevelAnchoredFloor>();
            levelFloor.Bind(anchorTransform, markerInFloor);
            createdAnchor.gameObject.name = marker.floorPrefab.name + " Anchor";
            floorAnchor = createdAnchor;
            createdAnchor = null; // Ownership transferred to the active floor.
            scanGuide?.ResetScan();
            ReleaseAnchor(manager, previousAnchor);
            Debug.Log($"Anchored {marker.floorPrefab.name}; tracked reference: {acceptedImageName}. " +
                (pendingSharedPattern ? "Floor chosen from the selected destination. " : "") +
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
            {
                pendingAnchorImageId = null;
                pendingFloorPrefab = null;
                pendingImageName = null;
                pendingSharedPattern = false;
            }
        }
    }

    private void CancelPendingAnchor()
    {
        if (!pendingAnchorImageId.HasValue)
            return;

        ++anchorRequestVersion;
        pendingAnchorImageId = null;
        pendingFloorPrefab = null;
        pendingImageName = null;
        pendingSharedPattern = false;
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

            navMeshSurface = navigationBase
                .GetComponentInChildren<NavMeshSurface>();

            if (navMeshSurface == null || navMeshSurface.navMeshData == null)
                Debug.LogWarning($"{activeFloorPrefab.name} needs baked navigation data. " +
                    "Use Tools > Capstone > Bake 3rd Floor Navigation before testing this floor.");

            BindSelectedDestination();
        }
        else
        {
            navigationBase.transform.SetPositionAndRotation(floorPosition, floorRotation);
            BindSelectedDestination();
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
        {
            var levelFloor = navigationBase.GetComponent<LevelAnchoredFloor>();
            if (levelFloor != null) levelFloor.enabled = false;
            navigationBase.transform.SetParent(null, true);
        }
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

    private string RequestedMarkerName()
    {
        if (!navigationRequested || selectedRoom == null) return null;
        foreach (FloorMarker marker in floorMarkers)
            if (marker != null && marker.floorPrefab == selectedRoom.FloorPrefab &&
                FindFloorMarker(marker.imageName) != null)
                return marker.imageName;
        return null;
    }

    private FloorMarker ResolveMarkerForScan(string observedName, string requestedName)
    {
        string resolved = QrFloorRouting.ResolveImageName(observedName, requestedName, sharedPatternImages);
        return resolved != null ? FindFloorMarker(resolved) : null;
    }

    private void FillRoomDropdown()
    {
        var options = new List<string> { "Select a room" };
        options.AddRange(roomChoices.Select(room => room.Label));

        roomDropdown.ClearOptions();
        roomDropdown.AddOptions(options);
        roomDropdown.interactable = roomInput.interactable = roomChoices.Count > 0;
        SyncRoomControls();
    }

    private void BuildRoomCatalog()
    {
        roomChoices.Clear();
        var seen = new HashSet<GameObject>();
        foreach (FloorMarker marker in floorMarkers.OrderBy(item => item?.floorPrefab?.name))
        {
            if (marker == null || marker.floorPrefab == null || marker.origin == null ||
                !marker.origin.IsChildOf(marker.floorPrefab.transform) || !seen.Add(marker.floorPrefab))
                continue;
            foreach (NavigationTarget target in marker.floorPrefab.GetComponentsInChildren<NavigationTarget>(true)
                .OrderBy(item => item.gameObject.name))
                roomChoices.Add(new RoomChoice(marker.floorPrefab, target));
        }
    }

    private void SelectFromDropdown(int dropdownIndex)
    {
        // Index 0 is the "Select a room" placeholder.
        if (dropdownIndex == 0)
        {
            CancelRoomChoice();
            return;
        }
        if (dropdownIndex > 0 && dropdownIndex <= roomChoices.Count)
            ChooseRoom(roomChoices[dropdownIndex - 1]);
    }

    private void SelectFromInput(string typedText)
    {
        if (updatingRoomSelection) return;
        roomSuggestions?.Hide();
        string requestedRoom = RoomSearch.Normalize(typedText);

        if (string.IsNullOrWhiteSpace(requestedRoom))
            return;

        var matches = RoomSearch.FindMatches(roomChoices, typedText, room => room.Name, room => room.Label);

        if (matches.Count != 1)
        {
            roomPopup.ShowMessage(matches.Count == 0 ? "Room not found" : "Choose a floor",
                matches.Count == 0 ? "We couldn't find that room. Check the number or choose it from the room list." :
                "This room name is on more than one floor. Choose the room and floor from the room list.");
            return;
        }
        // Android may deliver another end-edit event while the popup is closing.
        // Re-selecting the same room must not disarm the pending AR navigation.
        if (selectedRoom == matches[0] && (navigationRequested || roomPopup.IsOpen ||
            (cameraAccess != null && cameraAccess.IsRequestPending) ||
            (privacySafety != null && privacySafety.IsOpen))) return;
        ChooseRoom(matches[0]);
    }

    private void ChooseRoom(RoomChoice room)
    {
        if (updatingRoomSelection) return;
        updatingRoomSelection = true;
        roomSuggestions?.Hide();
        cameraAccess?.CancelPendingNavigation();
        selectedRoom = room;
        navigationRequested = false;
        CancelPendingAnchor();
        scanGuide?.ResetScan();
        minimap?.EndRoomPreview();
        BindSelectedDestination();
        SyncRoomControls();
        roomInput.DeactivateInputField();
        roomPopup.ShowRoom(room);
        updatingRoomSelection = false;
    }

    private void SyncRoomControls()
    {
        roomDropdown.SetValueWithoutNotify(selectedRoom == null ? 0 : roomChoices.IndexOf(selectedRoom) + 1);
        roomDropdown.RefreshShownValue();
        roomInput.SetTextWithoutNotify(selectedRoom?.Name ?? "");
    }

    private void BindSelectedDestination()
    {
        pathDirty = true;
        completePath = false;
        pathCadence.Reset();
        selectedTarget = null;
        line.positionCount = 0;
        if (!navigationRequested || selectedRoom == null || navigationBase == null ||
            activeFloorPrefab != selectedRoom.FloorPrefab)
            return;
        Transform target = string.IsNullOrEmpty(selectedRoom.TargetPath) ? navigationBase.transform :
            navigationBase.transform.Find(selectedRoom.TargetPath);
        if (target != null) selectedTarget = target.GetComponent<NavigationTarget>();
    }

    public void PreviewSelectedRoom()
    {
        if (selectedRoom == null) return;
        cameraAccess?.CancelPendingNavigation();
        navigationRequested = false;
        BindSelectedDestination();
        roomPopup.Hide();
        minimap.PreviewRoom(selectedRoom);
    }

    public void BeginArNavigation()
    {
        if (selectedRoom == null) return;
        RoomChoice requestedRoom = selectedRoom;
        roomPopup.Hide();
        if (cameraAccess != null && !CanUseAr)
        {
            cameraAccess.RequestAr(() =>
            {
                if (this != null && isActiveAndEnabled && selectedRoom == requestedRoom)
                    BeginApprovedArNavigation();
            });
            return;
        }
        BeginApprovedArNavigation();
    }

    private void BeginApprovedArNavigation()
    {
        if (selectedRoom == null) return;
        navigationRequested = true;
        CancelPendingAnchor();
        scanGuide?.ResetScan();
        roomPopup.Hide();
        minimap.EndRoomPreview();
        BindSelectedDestination();
    }

    public void CancelRoomChoice()
    {
        roomSuggestions?.Hide();
        cameraAccess?.CancelPendingNavigation();
        CancelPendingAnchor();
        scanGuide?.ResetScan();
        selectedRoom = null;
        navigationRequested = false;
        roomPopup.Hide();
        minimap.EndRoomPreview();
        BindSelectedDestination();
        SyncRoomControls();
    }

    public void UseMapOnly()
    {
        CancelPendingAnchor();
        scanGuide?.ResetScan();
        if (selectedRoom != null) PreviewSelectedRoom();
        else
        {
            navigationRequested = false;
            roomPopup.Hide();
            BindSelectedDestination();
        }
    }

}
