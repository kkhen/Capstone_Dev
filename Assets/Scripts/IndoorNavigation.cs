using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.XR.ARFoundation;

public class IndoorNavigation : MonoBehaviour
{
    [Header("Navigation")]
    [SerializeField] private Transform player;
    [SerializeField] private ARTrackedImageManager m_TrackedImageManager;
    [SerializeField] private GameObject trackedImagePrefab;
    [SerializeField] private LineRenderer line;

    [Header("Room Selection")]
    [SerializeField] private TMP_Dropdown roomDropdown;
    [SerializeField] private TMP_InputField roomInput;

    private List<NavigationTarget> navigationTargets = new List<NavigationTarget>();
    private NavigationTarget selectedTarget;

    private NavMeshSurface navMeshSurface;
    private NavMeshPath navMeshPath;
    private GameObject navigationBase;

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
    }

    private void OnDestroy()
    {
        roomDropdown.onValueChanged.RemoveListener(SelectFromDropdown);
        roomInput.onEndEdit.RemoveListener(SelectFromInput);
    }

    private void OnChanged(
        ARTrackablesChangedEventArgs<ARTrackedImage> eventArgs)
    {
        foreach (var newImage in eventArgs.added)
        {
            // This version assumes one QR image / one active floor prefab.
            if (navigationBase != null)
                Destroy(navigationBase);

            navigationBase = Instantiate(trackedImagePrefab);

            navigationBase.transform.SetPositionAndRotation(
                newImage.pose.position,
                Quaternion.Euler(0, newImage.pose.rotation.eulerAngles.y, 0)
            );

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

        foreach (var updatedImage in eventArgs.updated)
        {
            if (navigationBase == null)
                continue;

            navigationBase.transform.SetPositionAndRotation(
                updatedImage.pose.position,
                Quaternion.Euler(
                    0,
                    updatedImage.pose.rotation.eulerAngles.y,
                    0
                )
            );
        }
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