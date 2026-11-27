using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Offers map preview or AR navigation after a room has been chosen.</summary>
public sealed class RoomSelectionPopup : MonoBehaviour
{
    [SerializeField] private IndoorNavigation navigation;
    [SerializeField] private GameObject dialog;
    [SerializeField] private TMP_Text title;
    [SerializeField] private TMP_Text description;
    [SerializeField] private Button mapButton;
    [SerializeField] private Button arButton;
    [SerializeField] private Button closeButton;

    private bool choosingRoom;
    public bool IsOpen => dialog.activeSelf;

    private void Awake()
    {
        mapButton.onClick.AddListener(navigation.PreviewSelectedRoom);
        arButton.onClick.AddListener(navigation.BeginArNavigation);
        closeButton.onClick.AddListener(Close);
        Hide();
    }

    public void ShowRoom(RoomChoice room)
    {
        choosingRoom = true;
        title.SetText(room.Name);
        bool located = navigation.ActiveEnvironment != null && navigation.ActiveFloorPrefab == room.FloorPrefab;
        description.SetText($"Located on {room.FloorName}.\n\n" + (located ?
            "View its location on the map, or start AR navigation from your current position." :
            $"View its location on the map, or scan the {room.FloorName} QR to start AR navigation."));
        mapButton.gameObject.SetActive(true);
        arButton.gameObject.SetActive(true);
        dialog.SetActive(true);
    }

    public void ShowMessage(string heading, string message)
    {
        choosingRoom = false;
        title.SetText(heading);
        description.SetText(message);
        mapButton.gameObject.SetActive(false);
        arButton.gameObject.SetActive(false);
        dialog.SetActive(true);
    }

    public void Hide() => dialog.SetActive(false);

    private void Close()
    {
        if (choosingRoom) navigation.BeginArNavigation();
        else Hide();
    }

    private void OnDestroy()
    {
        if (mapButton != null) mapButton.onClick.RemoveListener(navigation.PreviewSelectedRoom);
        if (arButton != null) arButton.onClick.RemoveListener(navigation.BeginArNavigation);
        if (closeButton != null) closeButton.onClick.RemoveListener(Close);
    }
}
