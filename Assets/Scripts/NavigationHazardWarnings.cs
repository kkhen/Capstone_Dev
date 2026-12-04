using System;
using TMPro;
using UnityEngine;

/// <summary>Warns about confirmed hazards close to the player and the active route.</summary>
public sealed class NavigationHazardWarnings : MonoBehaviour
{
    [SerializeField] private IndoorNavigation navigation;
    [SerializeField] private Transform player;
    [SerializeField] private LineRenderer navigationLine;
    [SerializeField] private NavigationPrivacySafety notice;
    [SerializeField] private NavigationMinimap minimap;
    [SerializeField] private NavigationKeyboardLayout keyboardLayout;
    [SerializeField] private RectTransform banner;
    [SerializeField] private TMP_Text message;
    private Transform environment;
    private NavigationHazard[] hazards = Array.Empty<NavigationHazard>();
    private NavigationHazard showing;
    private Transform lastDestination;
    private Vector3[] route = new Vector3[64];
    private double nextCheck;
    private float bannerWidth = -1;
    private string lastWarning;

    public string CurrentMessage => showing != null ? showing.Message : null;
    public bool IsBannerVisible => banner != null && banner.gameObject.activeSelf;

    private void Update()
    {
        if (lastDestination != navigation.Destination)
        {
            lastDestination = navigation.Destination;
            showing = null;
            nextCheck = 0;
        }
        if (environment != navigation.ActiveEnvironment)
        {
            environment = navigation.ActiveEnvironment;
            hazards = environment != null ? environment.GetComponentsInChildren<NavigationHazard>(true) : Array.Empty<NavigationHazard>();
            showing = null;
            nextCheck = 0;
        }
        if (hazards.Length == 0 || !navigation.NavigationRequested || !navigation.HasRoute || !navigation.CanUseAr || notice.IsOpen || navigation.IsScanningPaused)
        {
            showing = null;
            return;
        }
        if (Time.unscaledTimeAsDouble < nextCheck) return;
        nextCheck = Time.unscaledTimeAsDouble + 0.1;
        int count = navigationLine.positionCount;
        if (route.Length < count) Array.Resize(ref route, count);
        navigationLine.GetPositions(route);
        if (!navigationLine.useWorldSpace)
            for (int i = 0; i < count; i++) route[i] = navigationLine.transform.TransformPoint(route[i]);
        Vector3 position = player.position;
        NavigationHazard best = null;
        float closest = float.PositiveInfinity;
        foreach (NavigationHazard hazard in hazards)
        {
            if (hazard == null || !hazard.IsConfirmed) continue;
            Vector3 point = hazard.transform.position;
            float distance = HazardProximity.DistanceSquared(point.x, point.z, position.x, position.z);
            if (!HazardProximity.WithinRange(distance, hazard.WarningDistance, hazard.ExitBuffer, showing == hazard)) continue;
            bool onPath = false;
            for (int i = 1; i < count; i++)
                if (HazardProximity.SegmentDistanceSquared(point.x, point.z, route[i - 1].x, route[i - 1].z,
                    route[i].x, route[i].z) <= hazard.PathProximity * hazard.PathProximity)
                { onPath = true; break; }
            // Hold an existing warning until the exit radius even after the first
            // path corner passes the hazard; this prevents flicker at the step.
            if ((!onPath && showing != hazard) || distance >= closest) continue;
            best = hazard;
            closest = distance;
        }
        showing = best;
    }

    private void LateUpdate()
    {
        bool visible = showing != null && !(keyboardLayout != null && keyboardLayout.IsKeyboardLayoutActive) &&
            !minimap.IsExpanded && !notice.IsOpen;
        if (visible)
        {
            // Left column beside the compact minimap, below the camera controls.
            Rect area = ((RectTransform)banner.parent).rect;
            float width = Mathf.Min(420, (area.width - 144) * 0.5f);
            if (bannerWidth != width)
            {
                banner.sizeDelta = new Vector2(Mathf.Max(1, width), 128);
                bannerWidth = width;
            }
            if (lastWarning != showing.Message)
            {
                lastWarning = showing.Message;
                message.SetText("CAUTION\n" + lastWarning);
            }
            visible = width >= 220 && area.height >= 1050;
        }
        if (banner.gameObject.activeSelf != visible) banner.gameObject.SetActive(visible);
    }
}
