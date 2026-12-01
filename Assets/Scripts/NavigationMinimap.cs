using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Unity.Profiling;

/// <summary>Renders a separate visual floor, mapping AR positions into its local coordinates.</summary>
public sealed class NavigationMinimap : MonoBehaviour, IPointerClickHandler, IDragHandler,
    IBeginDragHandler, IScrollHandler
{
    [Serializable]
    private class FloorMap
    {
        public GameObject environmentPrefab;
        public GameObject minimapPrefab;
    }

    [Header("Editable Map Prefabs")]
    [Tooltip("Visual copies of the floors. Keep their layout coordinates aligned with the AR prefabs.")]
    [SerializeField] private FloorMap[] floorMaps = Array.Empty<FloorMap>();

    [Header("Scene References")]
    [SerializeField] private IndoorNavigation navigation;
    [SerializeField] private Transform player;
    [SerializeField] private Camera mapCamera;
    [SerializeField] private LineRenderer navigationLine;
    [SerializeField] private LineRenderer mapLine;
    [SerializeField] private NavigationKeyboardLayout keyboardLayout;
    [SerializeField] private RectTransform panel;
    [SerializeField] private CanvasGroup panelGroup;
    [SerializeField] private RawImage mapImage;
    [SerializeField] private RectTransform mapViewport;
    [SerializeField] private RectTransform userArrow;
    [SerializeField] private RectTransform destinationPin;
    [SerializeField] private TMP_Text floorLabel;
    [SerializeField] private TMP_Text hint;
    [SerializeField] private GameObject waitingMessage;
    [SerializeField] private GameObject expandedControls;
    [SerializeField] private Button closeButton;
    [SerializeField] private Button zoomInButton;
    [SerializeField] private Button zoomOutButton;
    [SerializeField] private Button recenterButton;
    [SerializeField] private TMP_Text recenterLabel;
    [SerializeField] private Button startNavigationButton;
    [SerializeField] private MinimapLabels annotations;
    [SerializeField] private GameObject mapLegend;

    [Header("Map Settings")]
    [Tooltip("Half of the nearby area shown vertically, in Unity meters.")]
    [Min(1)] [SerializeField] private float nearbySize = 8;
    [Min(0)] [SerializeField] private float floorPadding = 2;
    [Min(0.5f)] [SerializeField] private float minimumZoom = 2;
    [Tooltip("Rotates only the floor view; labels and buttons stay upright.")]
    [SerializeField] private float mapRotation = 90;
    [Range(128, 1024)] [SerializeField] private int compactResolution = 256;
    [Range(256, 2048)] [SerializeField] private int expandedResolution = 512;

    [Header("Map Performance")]
    [Range(5, 30)] [SerializeField] private float refreshRate = 15;
    [Tooltip("Turn off for an AR performance comparison. The map holds its last image; AR tracking continues.")]
    [SerializeField] private bool mapRenderingEnabled = true;

    private Transform environment;
    private GameObject displayedFloor;
    private RoomChoice previewRoom;
    private Transform mapRoot;
    private Bounds floorBounds;
    private RenderTexture mapTexture;
    private Vector3[] routePoints = new Vector3[0];
    private bool expanded;
    private bool followPlayer;
    private bool fitWholeFloor;
    private Vector2 center;
    private float expandedSize;
    private float fitSize;
    private float previousPinchDistance;
    private float previousAspect;
    private float heading;
    private Canvas rootCanvas;
    private readonly RefreshCadence mapCadence = new RefreshCadence();
    private static readonly ProfilerMarker MapMarker = new ProfilerMarker("Capstone.Minimap.Refresh");
    private int lastUiState = -1;
    private GameObject lastUiFloor;
    private Vector2 lastViewportSize;
    private Vector2 lastExpandedSpace;

    private RectTransform Viewport => mapViewport;
    private Camera UiCamera => rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
    public bool IsPreviewingRoom => previewRoom != null;
    public bool IsExpanded => expanded;

    private void Awake()
    {
        rootCanvas = panel.GetComponentInParent<Canvas>().rootCanvas;
        closeButton.onClick.AddListener(CloseMap);
        zoomInButton.onClick.AddListener(ZoomIn);
        zoomOutButton.onClick.AddListener(ZoomOut);
        recenterButton.onClick.AddListener(Recenter);
        startNavigationButton.onClick.AddListener(navigation.BeginArNavigation);
        // The camera has no AR components or audio listener. It renders only into this map.
        mapCamera.enabled = false;
        mapLine.positionCount = 0;
        SetExpanded(false);
    }

    private void LateUpdate()
    {
        // Rendering happens after LateUpdate. Enable only this map camera on scheduled frames.
        // The main AR camera and ARSession frame rate are left alone.
        if (mapCamera.enabled) mapCamera.enabled = false;
        bool typing = keyboardLayout != null && keyboardLayout.IsKeyboardLayoutActive;
        if (typing && expanded)
            SetExpanded(false);
        Transform active = navigation.ActiveEnvironment;
        GameObject desiredFloor = previewRoom != null ? previewRoom.FloorPrefab : navigation.ActiveFloorPrefab;
        if (displayedFloor != desiredFloor)
            LoadVisualFloor(desiredFloor);
        environment = active != null && navigation.ActiveFloorPrefab == desiredFloor ? active : null;
        bool located = navigation.CanUseAr && environment != null && environment.gameObject.activeInHierarchy;
        bool available = desiredFloor != null && mapRoot != null;
        UpdateChrome(available, typing, desiredFloor);
        if (!available || typing)
        {
            annotations?.HideAll();
            SetActive(userArrow.gameObject, false);
            SetActive(destinationPin.gameObject, false);
            if (mapLine.positionCount != 0) mapLine.positionCount = 0;
            mapCadence.Reset();
            return;
        }
        if (!mapRenderingEnabled)
        {
            mapCadence.Reset();
            return;
        }

        if (expanded)
            LayoutExpandedPanel();
        // Process input every frame, while geometry and rendering refresh at the capped rate.
        HandlePinch();
        Vector2 viewportSize = Viewport.rect.size;
        if (viewportSize != lastViewportSize)
        {
            lastViewportSize = viewportSize;
            mapCadence.Reset();
        }
        if (!mapCadence.ShouldRun(Time.unscaledTimeAsDouble, 1d / Mathf.Max(1, refreshRate)))
            return;
        using var refreshSample = MapMarker.Auto();
        float aspect = viewportSize.x / Mathf.Max(1, viewportSize.y);
        EnsureTexture(aspect);
        mapCamera.aspect = aspect;
        Quaternion cameraRotation = mapRoot.rotation * Quaternion.Euler(0, mapRotation, 0) *
            Quaternion.Euler(90, 0, 0);
        Vector3 right = cameraRotation * Vector3.right;
        Vector3 up = cameraRotation * Vector3.up;
        Vector3 extentX = mapRoot.TransformVector(Vector3.right * floorBounds.extents.x);
        Vector3 extentZ = mapRoot.TransformVector(Vector3.forward * floorBounds.extents.z);
        float halfWidth = Mathf.Abs(Vector3.Dot(extentX, right)) + Mathf.Abs(Vector3.Dot(extentZ, right));
        float halfHeight = Mathf.Abs(Vector3.Dot(extentX, up)) + Mathf.Abs(Vector3.Dot(extentZ, up));
        fitSize = Mathf.Max(minimumZoom, Mathf.Max(halfHeight, halfWidth / aspect) + floorPadding);
        if (fitWholeFloor && (!Mathf.Approximately(previousAspect, aspect) || expandedSize <= 0))
            expandedSize = fitSize;
        previousAspect = aspect;

        if (located && ((!expanded && !IsPreviewingRoom) || followPlayer))
        {
            Vector3 localPlayer = environment.InverseTransformPoint(player.position);
            center = new Vector2(localPlayer.x, localPlayer.z);
        }
        float size = expanded ? expandedSize : (IsPreviewingRoom || !located ? fitSize : nearbySize);
        mapCamera.orthographicSize = size;
        mapCamera.transform.SetPositionAndRotation(
            mapRoot.TransformPoint(new Vector3(center.x, floorBounds.max.y + 20, center.y)), cameraRotation);
        mapCamera.farClipPlane = Mathf.Max(100, (floorBounds.size.y + 30) * Mathf.Abs(mapRoot.lossyScale.y));
        mapCamera.enabled = true;

        if (located && !IsPreviewingRoom) UpdateRoute();
        else mapLine.positionCount = 0;
        if (located) PlaceMarker(userArrow, player.position);
        else SetActive(userArrow.gameObject, false);
        Transform destination = navigation.Destination;
        if (previewRoom != null)
            PlaceMapMarker(destinationPin, mapRoot.TransformPoint(previewRoom.LocalPosition));
        else if (destination != null && located)
            PlaceMarker(destinationPin, destination.position);
        else
            SetActive(destinationPin.gameObject, false);

        if (located)
        {
            Vector3 direction = mapRoot.TransformDirection(environment.InverseTransformDirection(player.forward));
            if (direction.x * direction.x + direction.z * direction.z > 0.01f)
                heading = Mathf.Atan2(Vector3.Dot(direction, right), Vector3.Dot(direction, up)) * Mathf.Rad2Deg;
            userArrow.localRotation = Quaternion.Euler(0, 0, -heading);
        }
        RoomChoice highlighted = previewRoom ?? navigation.SelectedRoom;
        annotations?.Render(mapCamera, highlighted != null && highlighted.FloorPrefab == displayedFloor ? highlighted.TargetPath : null,
            expanded, userArrow, destinationPin);
    }

    private void LoadVisualFloor(GameObject floorPrefab)
    {
        mapCadence.Reset();
        ClearVisualFloor();
        displayedFloor = floorPrefab;
        if (floorPrefab == null)
            return;
        foreach (FloorMap mapping in floorMaps)
        {
            if (mapping == null || mapping.environmentPrefab != floorPrefab ||
                mapping.minimapPrefab == null)
                continue;
            // Separate rendering stage, with no physics, targets or NavMesh on the visual prefab.
            mapRoot = Instantiate(mapping.minimapPrefab, new Vector3(0, -1000, 0), Quaternion.identity).transform;
            mapRoot.name = mapping.minimapPrefab.name + " (Map View)";
            SetMapLayer(mapRoot);
            floorBounds = MeasureFloor(mapRoot);
            annotations?.SetFloor(mapRoot);
            center = new Vector2(floorBounds.center.x, floorBounds.center.z);
            fitWholeFloor = true;
            followPlayer = false;
            expandedSize = previousAspect = 0;
            return;
        }
        Debug.LogWarning("No minimap visual prefab is assigned for " + floorPrefab.name);
    }

    private void SetMapLayer(Transform root)
    {
        // Newly added children in Prefab Mode also remain exclusive to the map camera.
        root.gameObject.layer = mapLine.gameObject.layer;
        foreach (Transform child in root)
            SetMapLayer(child);
    }

    private Vector3 ToMapPoint(Vector3 worldPoint) =>
        mapRoot.TransformPoint(environment.InverseTransformPoint(worldPoint));

    private void ClearVisualFloor()
    {
        annotations?.SetFloor(null);
        if (mapRoot == null)
            return;
        mapRoot.gameObject.SetActive(false);
        Destroy(mapRoot.gameObject);
        mapRoot = null;
    }

    private static Bounds MeasureFloor(Transform root)
    {
        var bounds = new Bounds(Vector3.zero, Vector3.zero);
        bool found = false;
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            if (!renderer.enabled || renderer.GetComponent<TMP_Text>() != null)
                continue;
            Bounds mesh = renderer.localBounds;
            for (int i = 0; i < 8; ++i)
            {
                Vector3 corner = mesh.center + Vector3.Scale(mesh.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 point = root.InverseTransformPoint(renderer.transform.TransformPoint(corner));
                if (!found)
                {
                    bounds = new Bounds(point, Vector3.zero);
                    found = true;
                }
                else
                    bounds.Encapsulate(point);
            }
        }
        return found ? bounds : new Bounds(Vector3.zero, new Vector3(10, 3, 10));
    }

    private void EnsureTexture(float aspect)
    {
        int resolution = expanded ? expandedResolution : compactResolution;
        int width = Mathf.Max(128, Mathf.RoundToInt(resolution * Mathf.Min(1, aspect)));
        int height = Mathf.Max(128, Mathf.RoundToInt(resolution * Mathf.Min(1, 1 / aspect)));
        if (mapTexture != null && mapTexture.width == width && mapTexture.height == height)
            return;
        ReleaseTexture();
        mapTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
        {
            name = "Live Floor Minimap",
            antiAliasing = 1,
            useMipMap = false,
            filterMode = FilterMode.Bilinear
        };
        mapTexture.Create();
        mapCamera.targetTexture = mapTexture;
        mapImage.texture = mapTexture;
    }

    private void UpdateRoute()
    {
        int count = navigationLine.positionCount;
        if (count < 2)
        {
            mapLine.positionCount = 0;
            return;
        }
        if (routePoints.Length < count)
            routePoints = new Vector3[count];
        navigationLine.GetPositions(routePoints);
        float height = mapRoot.TransformPoint(new Vector3(0, floorBounds.max.y + 0.5f, 0)).y;
        mapLine.positionCount = count;
        mapLine.widthMultiplier = Mathf.Max(0.06f,
            2 * mapCamera.orthographicSize / Mathf.Max(1, Viewport.rect.height) * 7);
        for (int i = 0; i < count; ++i)
        {
            Vector3 point = navigationLine.useWorldSpace ? routePoints[i] :
                navigationLine.transform.TransformPoint(routePoints[i]);
            point = ToMapPoint(point);
            point.y = height;
            mapLine.SetPosition(i, point);
        }
    }

    private void PlaceMarker(RectTransform marker, Vector3 point)
    {
        PlaceMapMarker(marker, ToMapPoint(point));
    }

    private void PlaceMapMarker(RectTransform marker, Vector3 point)
    {
        point.y = mapRoot.TransformPoint(new Vector3(0, floorBounds.max.y + 1, 0)).y;
        Vector3 projected = mapCamera.WorldToViewportPoint(point);
        bool visible = projected.z > 0 && projected.x >= 0 && projected.x <= 1 &&
            projected.y >= 0 && projected.y <= 1;
        SetActive(marker.gameObject, visible);
        if (visible)
            marker.anchoredPosition = new Vector2((projected.x - 0.5f) * Viewport.rect.width,
                (projected.y - 0.5f) * Viewport.rect.height);
    }

    private void SetExpanded(bool value)
    {
        mapCadence.Reset();
        expanded = value;
        previousPinchDistance = 0;
        previousAspect = 0;
        if (value)
        {
            LayoutExpandedPanel();
            Viewport.anchorMin = Vector2.zero;
            Viewport.anchorMax = Vector2.one;
            Viewport.offsetMin = new Vector2(24, 182);
            Viewport.offsetMax = new Vector2(-24, -80);
            center = new Vector2(floorBounds.center.x, floorBounds.center.z);
            fitWholeFloor = true;
            followPlayer = false;
            expandedSize = 0;
        }
        else
        {
            panel.anchorMin = panel.anchorMax = Vector2.one;
            panel.pivot = Vector2.one;
            panel.sizeDelta = new Vector2(420, 300);
            panel.anchoredPosition = new Vector2(-48, -264);
            Viewport.anchorMin = Viewport.anchorMax = new Vector2(0.5f, 1);
            Viewport.pivot = new Vector2(0.5f, 1);
            Viewport.sizeDelta = new Vector2(372, 188);
            Viewport.anchoredPosition = new Vector2(0, -64);
        }
        SetActive(expandedControls, value);
        SetActive(closeButton.gameObject, value);
        SetActive(startNavigationButton.gameObject, value && IsPreviewingRoom);
        if (mapLegend != null) SetActive(mapLegend, value);
        floorLabel.rectTransform.anchoredPosition = new Vector2(value ? -28 : 0, -32);
        floorLabel.rectTransform.sizeDelta = new Vector2(value ? -152 : -48, 44);
        SetText(hint, value ? "Drag / zoom for more labels" : "Tap to expand floor plan");
    }

    private void LayoutExpandedPanel()
    {
        Rect space = ((RectTransform)panel.parent).rect;
        Vector2 middle = new Vector2(0.5f, 0.5f);
        if (lastExpandedSpace == space.size && panel.anchorMin == middle && panel.anchorMax == middle && panel.pivot == middle)
            return;
        lastExpandedSpace = space.size;
        float width = Mathf.Max(1, space.width - 96);
        float height = Mathf.Max(1, Mathf.Min(space.height - 96, width * 0.7f));
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.pivot = new Vector2(0.5f, 0.5f);
        panel.sizeDelta = new Vector2(width, height);
        panel.anchoredPosition = Vector2.zero;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (expanded) return;
        if (navigation.SelectedRoom != null && !navigation.NavigationRequested)
            PreviewRoom(navigation.SelectedRoom);
        else if (navigation.ActiveEnvironment != null)
            SetExpanded(true);
    }

    public void OnBeginDrag(PointerEventData eventData) { }

    public void OnDrag(PointerEventData eventData)
    {
        if (!expanded || mapRoot == null || previousPinchDistance > 0)
            return;
        float pixelHeight = Mathf.Max(1, Viewport.rect.height * rootCanvas.scaleFactor);
        Vector3 delta = (-mapCamera.transform.right * eventData.delta.x -
            mapCamera.transform.up * eventData.delta.y) * (2 * expandedSize / pixelHeight);
        Vector3 local = mapRoot.InverseTransformVector(delta);
        center += new Vector2(local.x, local.z);
        followPlayer = fitWholeFloor = false;
    }

    public void OnScroll(PointerEventData eventData)
    {
        if (expanded)
            Zoom(Mathf.Pow(0.85f, eventData.scrollDelta.y));
    }

    private void HandlePinch()
    {
        Touchscreen screen = Touchscreen.current;
        if (!expanded || screen == null)
        {
            previousPinchDistance = 0;
            return;
        }
        int count = 0;
        Vector2 first = default, second = default;
        foreach (var touch in screen.touches)
        {
            if (!touch.press.isPressed)
                continue;
            Vector2 position = touch.position.ReadValue();
            if (!RectTransformUtility.RectangleContainsScreenPoint(Viewport, position, UiCamera))
                continue;
            if (++count == 1) first = position;
            else { second = position; break; }
        }
        if (count < 2)
        {
            previousPinchDistance = 0;
            return;
        }
        float distance = Vector2.Distance(first, second);
        if (distance > 1 && previousPinchDistance > 1)
            Zoom(previousPinchDistance / distance);
        previousPinchDistance = distance;
    }

    private void Zoom(float factor)
    {
        expandedSize = Mathf.Clamp(expandedSize * factor, minimumZoom,
            Mathf.Max(minimumZoom, fitSize * 2));
        fitWholeFloor = false;
    }

    private void ZoomIn() => Zoom(0.8f);
    private void ZoomOut() => Zoom(1.25f);
    private void CloseMap() => EndRoomPreview();

    public void PreviewRoom(RoomChoice room)
    {
        previewRoom = room;
        SetExpanded(true);
    }

    public void EndRoomPreview()
    {
        previewRoom = null;
        SetExpanded(false);
    }

    private void Recenter()
    {
        if (IsPreviewingRoom)
        {
            center = new Vector2(floorBounds.center.x, floorBounds.center.z);
            fitWholeFloor = true;
            followPlayer = false;
            expandedSize = 0;
            return;
        }
        followPlayer = true;
        fitWholeFloor = false;
        expandedSize = nearbySize;
    }

    private void OnDisable()
    {
        mapCadence.Reset();
        lastUiState = -1;
        if (mapCamera != null) mapCamera.enabled = false;
        if (mapLine != null) mapLine.positionCount = 0;
        if (mapRoot != null) mapRoot.gameObject.SetActive(false);
        annotations?.HideAll();
    }

    private void OnEnable()
    {
        mapCadence.Reset();
        lastUiState = -1;
        if (mapRoot != null) mapRoot.gameObject.SetActive(true);
    }

    private void ReleaseTexture()
    {
        if (mapCamera != null)
        {
            mapCamera.enabled = false;
            mapCamera.targetTexture = null;
        }
        if (mapImage != null) mapImage.texture = null;
        if (mapTexture != null)
        {
            mapTexture.Release();
            Destroy(mapTexture);
            mapTexture = null;
        }
    }

    private void OnDestroy()
    {
        if (closeButton != null) closeButton.onClick.RemoveListener(CloseMap);
        if (zoomInButton != null) zoomInButton.onClick.RemoveListener(ZoomIn);
        if (zoomOutButton != null) zoomOutButton.onClick.RemoveListener(ZoomOut);
        if (recenterButton != null) recenterButton.onClick.RemoveListener(Recenter);
        if (startNavigationButton != null) startNavigationButton.onClick.RemoveListener(navigation.BeginArNavigation);
        ClearVisualFloor();
        ReleaseTexture();
    }

    private void UpdateChrome(bool available, bool typing, GameObject floor)
    {
        int state = (available ? 1 : 0) | (typing ? 2 : 0) | (expanded ? 4 : 0) | (IsPreviewingRoom ? 8 : 0);
        if (lastUiState == state && lastUiFloor == floor) return;
        lastUiState = state;
        lastUiFloor = floor;
        float alpha = typing ? 0 : 1;
        if (panelGroup.alpha != alpha) panelGroup.alpha = alpha;
        if (panelGroup.interactable == typing) panelGroup.interactable = !typing;
        if (panelGroup.blocksRaycasts == typing) panelGroup.blocksRaycasts = !typing;
        SetActive(waitingMessage, !available);
        if (mapImage.enabled != available) mapImage.enabled = available;
        SetActive(expandedControls, available && expanded);
        SetText(floorLabel, available ? floor.name + (IsPreviewingRoom ? " · Map preview" : "") : "Floor map");
        SetActive(startNavigationButton.gameObject, available && expanded && IsPreviewingRoom);
        if (mapLegend != null) SetActive(mapLegend, available && expanded);
        SetText(recenterLabel, IsPreviewingRoom ? "Fit floor" : "Center me");
        var controls = (RectTransform)expandedControls.transform;
        Vector2 position = new Vector2(IsPreviewingRoom ? -122 : 0, 80);
        if (controls.anchoredPosition != position) controls.anchoredPosition = position;
    }

    private static void SetText(TMP_Text label, string value)
    {
        if (label.text != value) label.SetText(value);
    }

    private static void SetActive(GameObject target, bool value)
    {
        if (target.activeSelf != value) target.SetActive(value);
    }
}
