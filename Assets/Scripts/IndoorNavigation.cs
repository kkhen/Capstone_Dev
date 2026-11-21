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
    }

    private void OnDestroy()
    {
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
            if (newlyTrackedImage == null && !previouslyTrackedImages.Contains(image.trackableId))
                newlyTrackedImage = image;
        }

        previouslyTrackedImages = currentlyTrackedImages;

        // A newly acquired marker can realign the floor. Otherwise keep following
        // the active marker so two visible images cannot fight over placement.
        ARTrackedImage placementImage = newlyTrackedImage ?? activeImage ?? fallbackImage;
        if (placementImage == null)
            return;

        FloorMarker marker = FindFloorMarker(placementImage.referenceImage.name);
        ShowFloorAtMarkerPose(marker, placementImage.pose);

        if (activeImageId != placementImage.trackableId)
            Debug.Log($"Floor aligned using {placementImage.referenceImage.name} at {marker.origin.name}.");
        activeImageId = placementImage.trackableId;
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
