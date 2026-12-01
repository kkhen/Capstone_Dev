using TMPro;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

/// <summary>Checks framing and a short, forgiving pose window before floor placement.</summary>
public sealed class QrScanGuide : MonoBehaviour
{
    [Header("Scene References")]
    [SerializeField] private IndoorNavigation navigation;
    [SerializeField] private NavigationKeyboardLayout keyboardLayout;
    [SerializeField] private RectTransform frame;
    [SerializeField] private RectTransform header;
    [SerializeField] private RectTransform minimapPanel;
    [SerializeField] private RectTransform destinationCard;
    [SerializeField] private TMP_Text instruction;
    [SerializeField] private Camera arCamera;
    [SerializeField] private NavigationCameraAccess cameraAccess;
    [SerializeField] private NavigationPrivacySafety privacySafety;
    [SerializeField] private NavigationHazardWarnings hazardWarnings;

    [Header("Scan Frame")]
    [Tooltip("Preferred frame width as a fraction of the safe area. The whole QR must fit inside.")]
    [Range(0.35f, 0.8f)] [SerializeField] private float widthFraction = 0.6f;
    [Min(0)] [SerializeField] private float spacing = 24;

    [Header("Forgiving Scan Acceptance")]
    [Min(0.1f)] [SerializeField] private float holdDuration = 0.15f;
    [Min(0.1f)] [SerializeField] private float shorterHold = 0.1f;
    [Min(0.5f)] [SerializeField] private float relaxAfter = 0.6f;
    [Tooltip("Allowed marker position variation in meters during a hold.")]
    [Min(0.01f)] [SerializeField] private float positionTolerance = 0.2f;
    [Min(1)] [SerializeField] private float rotationTolerance = 15;
    [Range(30, 85)] [SerializeField] private float maximumViewingAngle = 80;
    [Range(0.03f, 0.3f)] [SerializeField] private float minimumImageFraction = 0.04f;

    private readonly Vector3[] corners = new Vector3[4];
    private RectTransform guideArea;
    private string originalInstruction;
    private ScanStabilityTimer hold;
    private ARTrackedImage currentImage;
    private Pose firstPose;
    private Pose meanPose;
    private int averagedSamples;
    private string scanHint;
    private readonly Vector2[] projectedCorners = new Vector2[4];

    private void Awake()
    {
        guideArea = (RectTransform)frame.parent;
        originalInstruction = instruction != null ? instruction.text : "";
        hold = new ScanStabilityTimer(holdDuration, shorterHold, relaxAfter);
    }

    private void LateUpdate()
    {
        bool placed = navigation.ActiveEnvironment != null;
        bool typing = keyboardLayout != null && keyboardLayout.IsKeyboardLayoutActive;
        bool showFrame = !navigation.IsScanningPaused &&
            (!placed || navigation.NeedsFloorScan || navigation.IsPreparingScan || navigation.IsPlacingFloor ||
             navigation.IsScanningDifferentFloor || navigation.NeedsDestinationForScan) && !typing;
        if (showFrame)
            showFrame = FitFrameBetweenControls();
        if (frame.gameObject.activeSelf != showFrame)
            frame.gameObject.SetActive(showFrame);

        string message;
        if (privacySafety != null && privacySafety.IsOpen)
            message = "Review Privacy & Safety to choose map preview or AR.";
        else if (!navigation.CanUseAr)
            message = cameraAccess != null ? cameraAccess.StatusMessage : "Camera off. Choose a room to preview its map.";
        else if (navigation.IsScanningPaused)
            message = "Choose a room view or start AR navigation.";
        else if (navigation.IsPlacingFloor)
            message = navigation.PlacingSharedPattern
                ? $"QR accepted. Placing {navigation.PlacingFloorName} for your selected room..."
                : $"{navigation.PlacingImageName} accepted. Placing {navigation.PlacingFloorName}...";
        else if (navigation.NeedsDestinationForScan)
            message = "QR detected. Choose a room first to identify its floor.";
        else if (navigation.IsWrongFloorScan)
            message = $"{navigation.DetectedImageName} is for {navigation.DetectedFloorName}. " +
                $"{navigation.SelectedRoom.Name} is on {navigation.SelectedRoom.FloorName}; scan that floor's QR.";
        else if (hazardWarnings != null && hazardWarnings.CurrentMessage != null && !hazardWarnings.IsBannerVisible)
            message = "Caution: " + hazardWarnings.CurrentMessage;
        else if (navigation.IsPreparingScan || navigation.IsScanningDifferentFloor)
            message = (navigation.IsSharedPatternScan
                ? $"Selected floor: {navigation.DetectedFloorName}. "
                : $"{navigation.DetectedImageName} detected - {navigation.DetectedFloorName}. ") +
                (scanHint ?? "Fit the QR inside the frame.");
        else if (navigation.NeedsFloorScan)
            message = $"Scan the {navigation.SelectedRoom.FloorName} QR for {navigation.SelectedRoom.Name}.";
        else if (navigation.NavigationRequested && navigation.SelectedRoom != null && navigation.Destination != null)
            message = navigation.HasRoute
                ? $"Navigating to {navigation.SelectedRoom.Name} · {navigation.ActiveFloorName}"
                : $"{navigation.ActiveFloorName} ready. Finding a route to {navigation.SelectedRoom.Name}...";
        else if (placed)
            message = $"{navigation.ActiveFloorName} ready. Select a room.";
        else if (ARSession.state == ARSessionState.SessionInitializing)
            message = "Move your phone slowly to start AR.";
        else
            message = "Choose a room, or scan a floor QR.";

        if (instruction != null && instruction.text != message)
            instruction.SetText(message);
    }

    public void ResetScan()
    {
        hold?.Reset();
        currentImage = null;
        averagedSamples = 0;
        scanHint = null;
    }

    public bool TryGetStablePose(ARTrackedImage image, bool freshSample, out Pose acceptedPose)
    {
        acceptedPose = default;
        if (image == null || image.trackingState != TrackingState.Tracking)
        {
            ResetScan();
            return false;
        }
        if (currentImage != image)
        {
            ResetScan();
            currentImage = image;
        }
        if (!CheckImage(image, out string hint))
        {
            hold.Reset();
            averagedSamples = 0;
            scanHint = hint;
            return false;
        }
        float now = Time.unscaledTime;
        if (hold.Expire(now))
            averagedSamples = 0;
        if (!freshSample)
        {
            bool completed = hold.IsReady(now);
            scanHint = hold.Samples == 0 ? "Keep the QR inside the frame." :
                $"Hold briefly... {Mathf.RoundToInt(hold.GetProgress(now) * 100)}%";
            if (completed) acceptedPose = meanPose;
            return completed;
        }

        // ARAnchorManager accepts Unity world poses; image.pose itself is session-relative.
        Pose pose = new Pose(image.transform.position, image.transform.rotation);
        bool consistent = hold.Samples == 0 ||
            (Vector3.Distance(firstPose.position, pose.position) <= positionTolerance &&
             Quaternion.Angle(firstPose.rotation, pose.rotation) <= rotationTolerance);
        bool ready = hold.AddSample(now, consistent);
        if (hold.Samples == 1)
        {
            firstPose = meanPose = pose;
            averagedSamples = 1;
        }
        else if (hold.Samples > averagedSamples)
        {
            averagedSamples = hold.Samples;
            float weight = 1f / averagedSamples;
            meanPose.position = Vector3.Lerp(meanPose.position, pose.position, weight);
            meanPose.rotation = Quaternion.Slerp(meanPose.rotation, pose.rotation, weight);
        }
        scanHint = $"Hold briefly... {Mathf.RoundToInt(hold.Progress * 100)}%";
        if (ready) acceptedPose = meanPose;
        return ready;
    }

    // Visibility is for selecting a candidate and explaining the header, not accepting a scan.
    public bool IsImageVisible(ARTrackedImage image)
    {
        if (image == null || image.trackingState != TrackingState.Tracking || arCamera == null) return false;
        Vector3 point = arCamera.WorldToViewportPoint(image.transform.position);
        return point.z > arCamera.nearClipPlane && point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1;
    }

    public bool IsImageInsideFrame(ARTrackedImage image) =>
        image != null && image.trackingState == TrackingState.Tracking && CheckImage(image, out _);

    private bool CheckImage(ARTrackedImage image, out string hint)
    {
        hint = "Fit the whole QR inside the frame.";
        if (navigation.IsScanningPaused || arCamera == null || frame == null ||
            (keyboardLayout != null && keyboardLayout.IsKeyboardLayoutActive))
            return false;
        if (!FitFrameBetweenControls())
        {
            hint = "Close the map to scan a floor QR.";
            return false;
        }
        var canvas = frame.GetComponentInParent<Canvas>().rootCanvas;
        Camera uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        frame.GetWorldCorners(corners);
        Vector2 lower = RectTransformUtility.WorldToScreenPoint(uiCamera, corners[0]);
        Vector2 upper = RectTransformUtility.WorldToScreenPoint(uiCamera, corners[2]);
        Vector2 half = image.size * 0.5f;
        if (half.x <= 0 || half.y <= 0) return false;
        for (int i = 0; i < 4; ++i)
        {
            Vector3 local = new Vector3((i < 2 ? -1 : 1) * half.x, 0,
                (i == 1 || i == 2 ? 1 : -1) * half.y);
            Vector3 pixel = arCamera.WorldToScreenPoint(image.transform.TransformPoint(local));
            // A pixel of tolerance avoids rejecting an edge due to projection rounding.
            if (pixel.z <= arCamera.nearClipPlane || pixel.x < lower.x - 1 || pixel.x > upper.x + 1 ||
                pixel.y < lower.y - 1 || pixel.y > upper.y + 1)
                return false;
            projectedCorners[i] = new Vector2(pixel.x, pixel.y);
        }
        float shortest = float.PositiveInfinity;
        for (int i = 0; i < 4; ++i)
            shortest = Mathf.Min(shortest, Vector2.Distance(projectedCorners[i], projectedCorners[(i + 1) % 4]));
        if (shortest < Mathf.Min(arCamera.pixelWidth, arCamera.pixelHeight) * minimumImageFraction)
        {
            hint = "Move a little closer to the QR.";
            return false;
        }
        Vector3 toCamera = (arCamera.transform.position - image.transform.position).normalized;
        if (Mathf.Abs(Vector3.Dot(image.transform.up, toCamera)) < Mathf.Cos(maximumViewingAngle * Mathf.Deg2Rad))
        {
            hint = "Face the QR a little more directly.";
            return false;
        }
        return true;
    }

    private bool FitFrameBetweenControls()
    {
        Rect area = guideArea.rect;
        float top = area.yMax - spacing;
        float bottom = area.yMin + spacing;
        if (header != null && header.gameObject.activeInHierarchy)
            top = Mathf.Min(top, VerticalEdge(header, false) - spacing);
        if (minimapPanel != null && minimapPanel.gameObject.activeInHierarchy)
            top = Mathf.Min(top, VerticalEdge(minimapPanel, false) - spacing);
        if (destinationCard != null && destinationCard.gameObject.activeInHierarchy)
            bottom = Mathf.Max(bottom, VerticalEdge(destinationCard, true) + spacing);

        float size = Mathf.Min(area.width * widthFraction, top - bottom);
        // Hide an unusably small guide instead of covering the room controls.
        if (size < 120)
            return false;
        frame.sizeDelta = new Vector2(size, size);
        frame.anchoredPosition = new Vector2(0, (top + bottom) * 0.5f - area.center.y);
        return true;
    }

    private float VerticalEdge(RectTransform control, bool upper)
    {
        control.GetWorldCorners(corners);
        float edge = upper ? float.NegativeInfinity : float.PositiveInfinity;
        foreach (Vector3 corner in corners)
        {
            float y = guideArea.InverseTransformPoint(corner).y;
            edge = upper ? Mathf.Max(edge, y) : Mathf.Min(edge, y);
        }
        return edge;
    }

    private void OnDisable()
    {
        ResetScan();
        if (frame != null)
            frame.gameObject.SetActive(false);
        if (instruction != null && originalInstruction != null)
            instruction.SetText(originalInstruction);
    }
}
