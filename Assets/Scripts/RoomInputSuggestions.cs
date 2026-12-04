using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>A pooled, scrollable list above RoomInput. Uses the existing destination catalog and selection flow.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TMP_InputField))]
[DefaultExecutionOrder(50)]
public sealed class RoomInputSuggestions : MonoBehaviour
{
    private const float RowHeight = 88, HeaderHeight = 48, Padding = 8, Gap = 8;
    private TMP_InputField input;
    private IReadOnlyList<RoomChoice> catalog;
    private Action<RoomChoice> choose;
    private readonly List<RoomChoice> matches = new List<RoomChoice>();
    private readonly List<RoomSuggestionItem> rows = new List<RoomSuggestionItem>();
    private RectTransform inputRect, panel, content, viewport;
    private Canvas rootCanvas;
    private ScrollRect scroll;
    private TMP_Text heading;
    private Image inputBackground;
    private bool wantsVisible;

    public void Initialize(TMP_InputField field, IReadOnlyList<RoomChoice> rooms, Action<RoomChoice> onChoose)
    {
        input = field;
        catalog = rooms;
        choose = onChoose;
        inputRect = (RectTransform)input.transform;
        rootCanvas = input.GetComponentInParent<Canvas>().rootCanvas;
        inputBackground = input.targetGraphic as Image;
        BuildPanel();
        input.onValueChanged.AddListener(Filter);
        input.onSelect.AddListener(Filter);
    }

    private void BuildPanel()
    {
        // A child of the input keeps EventSystem selection on the input while tapping or scrolling.
        // The text viewport's mask is a sibling, so it does not clip this list.
        panel = Rect("Room Suggestions", inputRect);
        panel.anchorMin = new Vector2(0, 1);
        panel.anchorMax = new Vector2(1, 1);
        panel.pivot = new Vector2(0.5f, 0);
        panel.anchoredPosition = new Vector2(0, Gap);
        Background(panel, new Color(1, 0.98f, 0.94f));
        var overlay = panel.gameObject.AddComponent<Canvas>();
        overlay.overrideSorting = true;
        overlay.sortingOrder = rootCanvas.sortingOrder + 20;
        panel.gameObject.AddComponent<GraphicRaycaster>();

        heading = Text("Matching rooms", panel, 25);
        heading.rectTransform.anchorMin = new Vector2(0, 1);
        heading.rectTransform.anchorMax = new Vector2(1, 1);
        heading.rectTransform.pivot = new Vector2(0.5f, 1);
        heading.rectTransform.offsetMin = new Vector2(20, -HeaderHeight);
        heading.rectTransform.offsetMax = new Vector2(-20, 0);
        heading.color = new Color(0.44f, 0.11f, 0.20f);

        viewport = Rect("Viewport", panel);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(Padding, Padding);
        viewport.offsetMax = new Vector2(-Padding, -HeaderHeight);
        viewport.gameObject.AddComponent<RectMask2D>();
        var hitArea = viewport.gameObject.AddComponent<Image>();
        hitArea.color = Color.clear;

        content = Rect("Content", viewport);
        content.anchorMin = new Vector2(0, 1);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1);
        scroll = panel.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = RowHeight;
        panel.gameObject.SetActive(false);
    }

    private void Filter(string text)
    {
        if (!isActiveAndEnabled) return;
        RoomSearch.FindPrefixMatches(catalog, text, room => room.SearchName, matches);
        wantsVisible = !string.IsNullOrWhiteSpace(RoomSearch.Normalize(text));
        if (!wantsVisible) { Hide(); return; }
        while (rows.Count < matches.Count) rows.Add(CreateRow(rows.Count));
        for (int i = 0; i < rows.Count; i++)
        {
            bool used = i < matches.Count;
            if (used) rows[i].SetRoom(matches[i]);
            if (rows[i].gameObject.activeSelf != used) rows[i].gameObject.SetActive(used);
        }
        heading.SetText(matches.Count == 0 ? "No matching rooms" : $"{matches.Count} matching rooms · swipe for more");
        content.sizeDelta = new Vector2(0, matches.Count * RowHeight);
        content.anchoredPosition = Vector2.zero;
        scroll.StopMovement();
        Layout();
    }

    private RoomSuggestionItem CreateRow(int index)
    {
        RectTransform rect = Rect("Room suggestion " + (index + 1), content);
        rect.anchorMin = new Vector2(0, 1);
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 1);
        rect.anchoredPosition = new Vector2(0, -index * RowHeight);
        rect.sizeDelta = new Vector2(0, RowHeight - 4);
        Image background = Background(rect, Color.white);
        TMP_Text label = Text("Room", rect, 29);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(16, 4);
        label.rectTransform.offsetMax = new Vector2(-16, -4);
        var item = rect.gameObject.AddComponent<RoomSuggestionItem>();
        item.Initialize(this, label, background);
        return item;
    }

    private void LateUpdate()
    {
        if (input == null || !wantsVisible) return;
        if (!input.isFocused || !input.IsInteractable()) { Hide(); return; }
        Layout(); // Runs after NavigationKeyboardLayout has moved the input above the keyboard.
    }

    private void Layout()
    {
        Camera camera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
        Rect safe = Screen.safeArea;
        float top = safe.height > 0 ? safe.yMax : Screen.height;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(inputRect,
            new Vector2(Screen.width * 0.5f, top), camera, out Vector2 safeTop);
        float available = safeTop.y - inputRect.rect.yMax - Gap - Padding;
        float desired = HeaderHeight + Padding + Mathf.Min(4, matches.Count) * RowHeight;
        float height = Mathf.Min(desired, available);
        bool visible = wantsVisible && input.isFocused && height >= HeaderHeight + Padding + (matches.Count > 0 ? RowHeight : 0);
        if (panel.gameObject.activeSelf != visible) panel.gameObject.SetActive(visible);
        if (!visible) return;
        Vector2 size = new Vector2(0, height);
        if (panel.sizeDelta != size) panel.sizeDelta = size;
    }

    public void Hide()
    {
        wantsVisible = false;
        if (panel != null && panel.gameObject.activeSelf) panel.gameObject.SetActive(false);
    }

    public void Select(RoomChoice room)
    {
        Hide();
        choose?.Invoke(room);
    }

    private RectTransform Rect(string name, Transform parent)
    {
        var child = new GameObject(name, typeof(RectTransform));
        child.layer = input.gameObject.layer;
        var rect = (RectTransform)child.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    private Image Background(RectTransform rect, Color color)
    {
        Image image = rect.gameObject.AddComponent<Image>();
        if (inputBackground != null)
        {
            image.sprite = inputBackground.sprite;
            image.type = inputBackground.type;
            image.pixelsPerUnitMultiplier = inputBackground.pixelsPerUnitMultiplier;
        }
        image.color = color;
        return image;
    }

    private TMP_Text Text(string name, Transform parent, float fontSize)
    {
        var text = Rect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = input.textComponent.font;
        text.fontSharedMaterial = input.textComponent.fontSharedMaterial;
        text.fontSize = fontSize;
        text.color = new Color(0.22f, 0.16f, 0.18f);
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.richText = false;
        text.raycastTarget = false;
        return text;
    }

    private void OnDisable() => Hide();

    private void OnDestroy()
    {
        if (input != null)
        {
            input.onValueChanged.RemoveListener(Filter);
            input.onSelect.RemoveListener(Filter);
        }
        if (panel != null) Destroy(panel.gameObject);
    }
}
