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
    [SerializeField] private GameObject trackedImagePrefab;
    [SerializeField] private LineRenderer line;

    [Serializable]
    private class ImageOrigin
    {
        public string imageName;
        public Transform origin;
    }

    [Header("Image Placement")]
    [Tooltip("Map each reference image name to its placement point inside the floor prefab.")]
    [SerializeField] private ImageOrigin[] imageOrigins = Array.Empty<ImageOrigin>();

    [Header("Room Selection")]
    [SerializeField] private TMP_Dropdown roomDropdown;
    [SerializeField] private TMP_InputField roomInput;

    private List<NavigationTarget> navigationTargets = new List<NavigationTarget>();
    private NavigationTarget selectedTarget;

    private NavMeshSurface navMeshSurface;
    private NavMeshPath navMeshPath;
    private GameObject navigationBase;
    private TrackableId? activeImageId;
    private HashSet<TrackableId> previouslyTrackedImages = new HashSet<TrackableId>();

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
        ARTrackedImage newlyTrackedImage = null;
        ARTrackedImage activeImage = null;
        ARTrackedImage fallbackImage = null;
        var currentlyTrackedImages = new HashSet<TrackableId>();

        foreach (var image in m_TrackedImageManager.trackables)
        {
            // Limited/lost image poses must not move the floor.
            if (image.trackingState != TrackingState.Tracking ||
                FindImageOrigin(image.referenceImage.name) == null)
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

        Transform origin = FindImageOrigin(placementImage.referenceImage.name);
        Transform prefabRoot = trackedImagePrefab.transform;
        Vector3 localOriginPosition = prefabRoot.InverseTransformPoint(origin.position);
        Quaternion localOriginRotation = Quaternion.Inverse(prefabRoot.rotation) * origin.rotation;
        Quaternion floorRotation = Quaternion.Euler(
            0, placementImage.pose.rotation.eulerAngles.y - localOriginRotation.eulerAngles.y, 0);
        Vector3 floorPosition = placementImage.pose.position -
            floorRotation * Vector3.Scale(localOriginPosition, prefabRoot.localScale);

        if (navigationBase == null)
        {
            navigationBase = Instantiate(trackedImagePrefab, floorPosition, floorRotation);

            navigationTargets = navigationBase
                .GetComponentsInChildren<NavigationTarget>(true)
                .OrderBy(target => target.gameObject.name)
                .ToList();

            navMeshSurface = navigationBase
                .GetComponentInChildren<NavMeshSurface>();

            selectedTarget = null;
            line.positionCount = 0;

            FillRoomDropdown();
        }
        else
        {
            navigationBase.transform.SetPositionAndRotation(floorPosition, floorRotation);
        }

        if (activeImageId != placementImage.trackableId)
            Debug.Log($"Floor aligned using {placementImage.referenceImage.name} at {origin.name}.");
        activeImageId = placementImage.trackableId;
    }

    private Transform FindImageOrigin(string imageName)
    {
        foreach (ImageOrigin mapping in imageOrigins)
        {
            if (mapping != null && mapping.origin != null &&
                string.Equals(mapping.imageName, imageName, StringComparison.Ordinal))
                return mapping.origin;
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
