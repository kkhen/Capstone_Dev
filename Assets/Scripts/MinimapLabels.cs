using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Projects map-only anchors into crisp, upright UI labels at the map's existing refresh rate.</summary>
public sealed class MinimapLabels : MonoBehaviour
{
    [SerializeField] private RectTransform layer;
    [SerializeField] private GameObject labelTemplate;
    private sealed class LabelView
    {
        public MinimapAnnotation Anchor;
        public RectTransform Rect;
        public TMP_Text Text;
        public Image Background;
        public RectTransform Leader;
        public int Priority;
        public float Distance;
        public Vector2 Desired, Size;
        public Vector2 AnchorPoint;
        public string PreviousText;
        public float PreviousFont, PreviousWidth;
        public bool Wanted;
        public string SourceLabel, ShortLabel, HazardLabel;
    }
    private readonly List<LabelView> views = new List<LabelView>();
    private readonly List<LabelView> candidates = new List<LabelView>();
    private readonly List<MinimapLabelBox> occupied = new List<MinimapLabelBox>();
    private static readonly Comparison<LabelView> Compare = CompareViews;
    private static readonly Color Maroon = new Color(0.44f, 0.11f, 0.20f);

    public void SetFloor(Transform floor)
    {
        foreach (LabelView view in views)
        {
            if (view.Rect != null) { view.Rect.gameObject.SetActive(false); Destroy(view.Rect.gameObject); }
            if (view.Leader != null) { view.Leader.gameObject.SetActive(false); Destroy(view.Leader.gameObject); }
        }
        views.Clear();
        if (floor == null) return;
        foreach (MinimapAnnotation anchor in floor.GetComponentsInChildren<MinimapAnnotation>(true))
        {
            GameObject copy = Instantiate(labelTemplate, layer, false);
            copy.name = "Label - " + anchor.Label;
            copy.SetActive(false);
            var leader = new GameObject("Leader - " + anchor.Label, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            leader.layer = layer.gameObject.layer;
            var leaderRect = (RectTransform)leader.transform;
            leaderRect.SetParent(layer, false);
            leaderRect.SetAsFirstSibling();
            leaderRect.anchorMin = leaderRect.anchorMax = new Vector2(0.5f, 0.5f);
            leaderRect.pivot = new Vector2(0, 0.5f);
            Image stroke = leader.GetComponent<Image>();
            stroke.raycastTarget = false;
            stroke.color = new Color(0.38f, 0.32f, 0.33f, 0.7f);
            leader.SetActive(false);
            views.Add(new LabelView { Anchor = anchor, Rect = (RectTransform)copy.transform,
                Text = copy.GetComponentInChildren<TMP_Text>(true), Background = copy.GetComponent<Image>(), Leader = leaderRect });
        }
    }

    public void HideAll()
    {
        foreach (LabelView view in views)
        {
            if (view.Rect != null && view.Rect.gameObject.activeSelf) view.Rect.gameObject.SetActive(false);
            if (view.Leader != null && view.Leader.gameObject.activeSelf) view.Leader.gameObject.SetActive(false);
        }
    }

    public void Render(Camera camera, string selectedPath, bool expanded, RectTransform userArrow, RectTransform destinationPin)
    {
        Vector2 size = layer.rect.size;
        if (size.x < 48 || size.y < 48) { HideAll(); return; }
        candidates.Clear();
        occupied.Clear();
        Reserve(userArrow);
        Reserve(destinationPin);
        foreach (LabelView view in views)
        {
            view.Wanted = false;
            MinimapAnnotation anchor = view.Anchor;
            if (anchor == null || !anchor.isActiveAndEnabled) continue;
            bool selected = !string.IsNullOrEmpty(selectedPath) && anchor.TargetPath == selectedPath;
            if (!expanded && !anchor.ShowInCompact && !selected) continue;
            Vector3 point = camera.WorldToViewportPoint(anchor.transform.position);
            if (point.z <= camera.nearClipPlane || point.x < 0 || point.x > 1 || point.y < 0 || point.y > 1) continue;
            view.Priority = selected ? 0 : anchor.Kind == MinimapAnnotationKind.Hazard ? 1 :
                anchor.Kind == MinimapAnnotationKind.Hallway ? 2 :
                anchor.Kind == MinimapAnnotationKind.Elevator || anchor.Kind == MinimapAnnotationKind.Restroom ? 2 :
                3;
            view.AnchorPoint = new Vector2((point.x - 0.5f) * size.x, (point.y - 0.5f) * size.y);
            view.Desired = view.AnchorPoint + anchor.LabelOffset;
            view.Distance = view.Desired.sqrMagnitude;
            if (view.SourceLabel != anchor.Label)
            {
                view.SourceLabel = anchor.Label;
                view.ShortLabel = MinimapLabelLayout.RoomNumber(anchor.Label);
                view.HazardLabel = "! " + anchor.Label;
            }
            string label = anchor.Kind == MinimapAnnotationKind.Hazard ? view.HazardLabel :
                selected ? view.SourceLabel : view.ShortLabel;
            if (anchor.Kind == MinimapAnnotationKind.Restroom && !selected)
                label = view.SourceLabel.IndexOf("Faculty", StringComparison.OrdinalIgnoreCase) >= 0 ? "Faculty CR" :
                    view.SourceLabel.IndexOf("Right Wing", StringComparison.OrdinalIgnoreCase) >= 0 ? "CR Right Wing" : "CR";
            if (anchor.Kind == MinimapAnnotationKind.Elevator && !selected) label = "Lift";
            float font = expanded ? (selected ? 30 : anchor.Kind == MinimapAnnotationKind.Hallway ? 22 : 26) : 25;
            float maxWidth = Mathf.Min(selected ? 220 : 160, size.x - 12);
            if (view.PreviousText != label || view.PreviousFont != font || view.PreviousWidth != maxWidth)
            {
                view.Text.fontSize = font;
                view.Text.SetText(label);
                Vector2 preferred = view.Text.GetPreferredValues(label, Mathf.Max(1, maxWidth - 20), 160);
                view.Size = new Vector2(Mathf.Min(maxWidth, Mathf.Max(42, preferred.x + 20)), Mathf.Max(36, preferred.y + 12));
                view.Rect.sizeDelta = view.Size;
                view.PreviousText = label;
                view.PreviousFont = font;
                view.PreviousWidth = maxWidth;
            }
            view.Background.color = selected ? new Color(0.92f, 0.75f, 0.38f, 0.98f) :
                anchor.Kind == MinimapAnnotationKind.Hazard ? new Color(1, 0.79f, 0.32f, 0.98f) :
                anchor.Kind == MinimapAnnotationKind.Restroom ? new Color(0.80f, 0.93f, 0.91f, 0.96f) :
                anchor.Kind == MinimapAnnotationKind.Elevator ? new Color(0.94f, 0.84f, 0.87f, 0.96f) :
                anchor.Kind == MinimapAnnotationKind.Hallway ? new Color(0.97f, 0.94f, 0.79f, 0.88f) :
                new Color(1, 1, 0.98f, 0.92f);
            view.Text.color = selected ? Maroon : new Color(0.16f, 0.16f, 0.18f);
            candidates.Add(view);
        }
        candidates.Sort(Compare);
        int shown = 0;
        foreach (LabelView view in candidates)
        {
            if (!expanded && shown >= 8) break;
            if (!MinimapLabelLayout.TryPlace(view.Desired.x, view.Desired.y, view.Size.x, view.Size.y, size.x, size.y,
                occupied, out MinimapLabelBox box)) continue;
            occupied.Add(box);
            Vector2 position = new Vector2(box.X, box.Y);
            if (view.Rect.anchoredPosition != position) view.Rect.anchoredPosition = position;
            view.Wanted = true;
            Vector2 delta = position - view.AnchorPoint;
            bool leaderVisible = delta.sqrMagnitude > 100;
            if (view.Leader.gameObject.activeSelf != leaderVisible) view.Leader.gameObject.SetActive(leaderVisible);
            if (leaderVisible)
            {
                if (view.Leader.anchoredPosition != view.AnchorPoint) view.Leader.anchoredPosition = view.AnchorPoint;
                Vector2 lineSize = new Vector2(delta.magnitude, 1.5f);
                if (view.Leader.sizeDelta != lineSize) view.Leader.sizeDelta = lineSize;
                Quaternion rotation = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
                if (view.Leader.localRotation != rotation) view.Leader.localRotation = rotation;
            }
            shown++;
        }
        foreach (LabelView view in views)
        {
            if (view.Rect.gameObject.activeSelf != view.Wanted) view.Rect.gameObject.SetActive(view.Wanted);
            if (!view.Wanted && view.Leader.gameObject.activeSelf) view.Leader.gameObject.SetActive(false);
        }
    }

    private void Reserve(RectTransform marker)
    {
        if (marker == null || !marker.gameObject.activeInHierarchy) return;
        occupied.Add(new MinimapLabelBox(marker.anchoredPosition.x, marker.anchoredPosition.y, marker.rect.width, marker.rect.height));
    }

    private static int CompareViews(LabelView left, LabelView right)
    {
        int priority = left.Priority.CompareTo(right.Priority);
        return priority != 0 ? priority : left.Distance.CompareTo(right.Distance);
    }
}
