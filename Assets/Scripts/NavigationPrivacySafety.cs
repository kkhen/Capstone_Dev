using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Editable notice and camera-denial help. Stores only the acknowledged notice version.</summary>
public sealed class NavigationPrivacySafety : MonoBehaviour
{
    private const string AcknowledgedVersionKey = "Capstone.PrivacySafety.NoticeVersion";
    [SerializeField] private int noticeVersion = 1;
    [SerializeField] private NavigationCameraAccess cameraAccess;
    [SerializeField] private IndoorNavigation navigation;
    [SerializeField] private GameObject dialog;
    [SerializeField] private RectTransform panel;
    [SerializeField] private ScrollRect bodyScroll;
    [SerializeField] private TMP_Text body;
    [SerializeField] private TMP_Text status;
    [SerializeField] private Button openButton;
    [SerializeField] private Button useArButton;
    [SerializeField] private Button mapButton;
    [SerializeField] private Button closeButton;
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button googlePrivacyButton;
    [SerializeField] private Button arCoreButton;
    private float lastTextWidth = -1;
    private string lastNoticeText;

    public bool IsOpen => dialog != null && dialog.activeSelf;
    public bool HasAcknowledged => PlayerPrefs.GetInt(AcknowledgedVersionKey, 0) >= noticeVersion;

    private void Awake()
    {
        openButton.onClick.AddListener(Show);
        useArButton.onClick.AddListener(UseAr);
        mapButton.onClick.AddListener(UseMap);
        closeButton.onClick.AddListener(Close);
        settingsButton.onClick.AddListener(cameraAccess.OpenAppSettings);
        googlePrivacyButton.onClick.AddListener(OpenGooglePrivacy);
        arCoreButton.onClick.AddListener(OpenArCore);
        dialog.SetActive(false);
    }

    private void Start()
    {
        if (!HasAcknowledged) Show();
    }

    public void Show()
    {
        status.SetText("Choose map preview without a camera, or enable AR when you are ready.");
        settingsButton.gameObject.SetActive(false);
        Open();
    }

    public void ShowPermissionHelp()
    {
        status.SetText("Camera permission was denied. Try Use AR again, or open Android settings if permission requests are blocked.");
        settingsButton.gameObject.SetActive(true);
        Open();
    }

    private void Open()
    {
        dialog.SetActive(true);
        dialog.transform.SetAsLastSibling();
        bodyScroll.verticalNormalizedPosition = 1;
        FitPanel();
    }

    private void LateUpdate()
    {
        if (IsOpen) FitPanel();
    }

    private void FitPanel()
    {
        Rect space = ((RectTransform)panel.parent).rect;
        Vector2 size = new Vector2(Mathf.Max(1, Mathf.Min(940, space.width - 48)),
            Mathf.Max(1, Mathf.Min(1320, space.height - 48)));
        if (panel.sizeDelta != size) panel.sizeDelta = size;
        // Body scrolls on shorter/landscape screens; action buttons stay reachable.
        float width = Mathf.Max(1, bodyScroll.viewport.rect.width - 16);
        if (lastTextWidth == width && lastNoticeText == body.text) return;
        lastTextWidth = width;
        lastNoticeText = body.text;
        float height = body.GetPreferredValues(body.text, width, float.PositiveInfinity).y + 24;
        body.rectTransform.sizeDelta = new Vector2(-16, height);
    }

    private void Acknowledge()
    {
        PlayerPrefs.SetInt(AcknowledgedVersionKey, noticeVersion);
        PlayerPrefs.Save();
        dialog.SetActive(false);
    }

    private void UseAr()
    {
        Acknowledge();
        cameraAccess.RequestAr();
    }

    private void UseMap()
    {
        Acknowledge();
        cameraAccess.StopAr();
        navigation.UseMapOnly();
    }

    private void Close()
    {
        if (cameraAccess.IsRunning) Acknowledge();
        else UseMap();
    }

    private static void OpenGooglePrivacy() => Application.OpenURL("https://policies.google.com/privacy");
    private static void OpenArCore() => Application.OpenURL("https://play.google.com/store/apps/details?id=com.google.ar.core");

    private void OnDestroy()
    {
        if (openButton != null) openButton.onClick.RemoveListener(Show);
        if (useArButton != null) useArButton.onClick.RemoveListener(UseAr);
        if (mapButton != null) mapButton.onClick.RemoveListener(UseMap);
        if (closeButton != null) closeButton.onClick.RemoveListener(Close);
        if (settingsButton != null && cameraAccess != null) settingsButton.onClick.RemoveListener(cameraAccess.OpenAppSettings);
        if (googlePrivacyButton != null) googlePrivacyButton.onClick.RemoveListener(OpenGooglePrivacy);
        if (arCoreButton != null) arCoreButton.onClick.RemoveListener(OpenArCore);
    }
}
