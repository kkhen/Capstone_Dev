using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Click target without a Selectable: typing focus and the keyboard stay on RoomInput during list gestures.</summary>
public sealed class RoomSuggestionItem : MonoBehaviour, IPointerDownHandler, IPointerClickHandler,
    IPointerEnterHandler, IPointerExitHandler
{
    private RoomInputSuggestions owner;
    private RoomChoice room;
    private TMP_Text label;
    private Image background;

    public void Initialize(RoomInputSuggestions suggestions, TMP_Text text, Image image)
    { owner = suggestions; label = text; background = image; }

    public void SetRoom(RoomChoice choice)
    {
        room = choice;
        label.SetText(choice.SuggestionLabel);
        background.color = Color.white;
    }

    public void OnPointerDown(PointerEventData eventData) { }
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && !eventData.dragging) owner.Select(room);
    }
    public void OnPointerEnter(PointerEventData eventData) => background.color = new Color(0.96f, 0.91f, 0.85f);
    public void OnPointerExit(PointerEventData eventData) => background.color = Color.white;
}
