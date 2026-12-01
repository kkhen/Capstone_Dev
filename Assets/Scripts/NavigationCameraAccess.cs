using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;

/// <summary>Starts AR only after the notice and camera permission; never resets its anchors.</summary>
[DefaultExecutionOrder(-1000)]
public sealed class NavigationCameraAccess : MonoBehaviour
{
    [SerializeField] private ARSession session;
    [SerializeField] private ARCameraManager cameraManager;
    [SerializeField] private ARCameraBackground cameraBackground;
    [SerializeField] private Behaviour[] arFeatures;
    [SerializeField] private NavigationPrivacySafety notice;
    [SerializeField] private Button cameraButton;
    [SerializeField] private TMP_Text cameraButtonLabel;
    [SerializeField] private TMP_Text cameraStatus;
    [SerializeField] private RectTransform controls;
    [SerializeField] private NavigationMinimap minimap;
    [SerializeField] private NavigationKeyboardLayout keyboardLayout;
    [SerializeField] private GameObject cameraOffBackdrop;
    [SerializeField] private RoomSelectionPopup roomPopup;

    private bool wantsAr;
    private bool suspended;
    private bool applicationPaused;
    private bool hasFocus = true;
    private bool permissionPending;
    private bool cameraPermissionGranted;
    private float controlsWidth = -1;
    private Action pendingReady;
    private string statusMessage;
#if UNITY_ANDROID && !UNITY_EDITOR
    private UnityEngine.Android.PermissionCallbacks permissionCallbacks;
#endif
    public bool IsRunning => wantsAr && !suspended && session.enabled && cameraManager.enabled && cameraPermissionGranted;
    public bool IsRequestPending => wantsAr && !IsRunning;
    public string StatusMessage => statusMessage;

    private static bool HasPermission
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Camera);
#else
            return true;
#endif
        }
    }

    private void Awake()
    {
        // Also serialized disabled in SampleScene, before any provider can start.
        SetFeatures(false);
        cameraButton.onClick.AddListener(OnCameraButton);
        SetStatus("Camera off. Map preview is available.");
    }

    public void RequestAr(Action onReady = null)
    {
        if (onReady != null) pendingReady = onReady;
        wantsAr = true;
        if (!notice.HasAcknowledged)
        {
            notice.Show();
            return;
        }
        if (HasPermission)
        {
            EnableAr();
            return;
        }
        if (permissionPending) return;
#if UNITY_ANDROID && !UNITY_EDITOR
        permissionPending = true;
        SetStatus("Waiting for camera permission. Map preview remains available.");
        permissionCallbacks = new UnityEngine.Android.PermissionCallbacks();
        permissionCallbacks.PermissionGranted += OnPermissionGranted;
        permissionCallbacks.PermissionDenied += OnPermissionDenied;
        UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Camera, permissionCallbacks);
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private void OnPermissionGranted(string permission)
    {
        permissionPending = false;
        permissionCallbacks = null;
        // Choosing map-only while the OS dialog is open must win over a late grant.
        if (wantsAr) EnableAr();
    }

    private void OnPermissionDenied(string permission)
    {
        permissionPending = false;
        permissionCallbacks = null;
        if (!wantsAr) return;
        wantsAr = false;
        SetFeatures(false);
        SetStatus("Camera permission was not granted. You can still preview room maps.");
        notice.ShowPermissionHelp();
    }
#endif

    private void EnableAr()
    {
        if (suspended || !wantsAr) return;
        cameraPermissionGranted = HasPermission;
        if (!cameraPermissionGranted) return;
        SetFeatures(true);
        SetStatus("Camera enabled for AR position tracking.");
        Action ready = pendingReady;
        pendingReady = null;
        ready?.Invoke();
    }

    public void CancelPendingNavigation() => pendingReady = null;

    public void StopAr()
    {
        wantsAr = false;
        pendingReady = null;
        SetFeatures(false);
        SetStatus("Camera off. Map preview is available.");
    }

    private void SetFeatures(bool active)
    {
        // Stopping the session releases the provider's camera. Hiding the camera
        // background alone would leave ARCore capturing frames for tracking.
        if (!active) session.enabled = false;
        foreach (Behaviour feature in arFeatures)
            if (feature != null) feature.enabled = active;
        cameraManager.enabled = active;
        cameraBackground.enabled = active;
        if (active) session.enabled = true;
    }

    private void OnCameraButton()
    {
        if (IsRunning) notice.Show();
        else RequestAr();
    }

    private void LateUpdate()
    {
        if (wantsAr && !permissionPending && ARSession.state == ARSessionState.Unsupported)
        {
            StopAr();
            SetStatus("AR is not supported on this device. Map preview is available.");
        }
        if (cameraOffBackdrop.activeSelf == IsRunning) cameraOffBackdrop.SetActive(!IsRunning);
        Rect area = ((RectTransform)controls.parent).rect;
        float width = Mathf.Max(1, Mathf.Min(420, (area.width - 144) * 0.5f));
        if (controlsWidth != width)
        {
            controls.sizeDelta = new Vector2(width, 100);
            controlsWidth = width;
        }
        bool visible = area.height >= 1100 && !minimap.IsExpanded && !keyboardLayout.IsKeyboardLayoutActive && !roomPopup.IsOpen;
        if (controls.gameObject.activeSelf != visible) controls.gameObject.SetActive(visible);
    }

    private void SetStatus(string value)
    {
        statusMessage = value;
        if (cameraStatus != null) cameraStatus.SetText(value);
        if (cameraButtonLabel != null)
            cameraButtonLabel.SetText(IsRunning ? "Camera on - controls" : "Enable AR camera");
    }

    private void OnApplicationPause(bool paused)
    {
        applicationPaused = paused;
        Suspend(applicationPaused || !hasFocus);
    }

    private void OnApplicationFocus(bool focused)
    {
        hasFocus = focused;
        Suspend(applicationPaused || !hasFocus);
    }

    private void Suspend(bool value)
    {
        suspended = value;
        if (value)
        {
            SetFeatures(false);
            return;
        }
        if (!wantsAr) return;
        if (HasPermission) EnableAr();
        else if (!permissionPending)
        {
            StopAr();
            SetStatus("Camera access is unavailable. Enable it in Android settings to use AR.");
        }
    }

    public void OpenAppSettings()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
        using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
        using (var uriClass = new AndroidJavaClass("android.net.Uri"))
        using (var uri = uriClass.CallStatic<AndroidJavaObject>("parse", "package:" + Application.identifier))
        using (var intent = new AndroidJavaObject("android.content.Intent", "android.settings.APPLICATION_DETAILS_SETTINGS", uri))
            activity.Call("startActivity", intent);
#endif
    }

    private void OnDestroy()
    {
        pendingReady = null;
        if (cameraButton != null) cameraButton.onClick.RemoveListener(OnCameraButton);
    }
}
