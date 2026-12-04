using TMPro;
using UnityEngine;

/// <summary>Moves the destination controls above the Android keyboard while typing.</summary>
public sealed class NavigationKeyboardLayout : MonoBehaviour
{
    [SerializeField] private TMP_InputField roomInput;
    [SerializeField] private RectTransform destinationCard;
    [SerializeField] private RectTransform header;
    [SerializeField] private RectTransform cardHeading;
    [SerializeField] private RectTransform cardAccent;
    [SerializeField] private RectTransform cardHint;
    [SerializeField] private RectTransform dropdownLabel;
    [SerializeField] private RectTransform roomDropdown;
    [SerializeField] private RectTransform inputLabel;

    private RectTransform inputRect;
    private Canvas rootCanvas;
    private Vector2 cardNormalPosition;
    private Vector2 cardNormalSize;
    private Vector2 dropdownLabelNormalPosition;
    private Vector2 dropdownNormalPosition;
    private Vector2 inputLabelNormalPosition;
    private Vector2 inputNormalPosition;
    private bool keyboardLayoutActive;
    private bool inputOnlyLayoutActive;

    public bool IsKeyboardLayoutActive => keyboardLayoutActive;

#if UNITY_ANDROID && !UNITY_EDITOR
    private AndroidJavaObject decorView;
    private AndroidJavaObject visibleFrame;
#endif

    private void Awake()
    {
        inputRect = roomInput.GetComponent<RectTransform>();
        rootCanvas = destinationCard.GetComponentInParent<Canvas>().rootCanvas;
        cardNormalPosition = destinationCard.anchoredPosition;
        cardNormalSize = destinationCard.sizeDelta;
        dropdownLabelNormalPosition = dropdownLabel.anchoredPosition;
        dropdownNormalPosition = roomDropdown.anchoredPosition;
        inputLabelNormalPosition = inputLabel.anchoredPosition;
        inputNormalPosition = inputRect.anchoredPosition;

#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var window = activity.Call<AndroidJavaObject>("getWindow"))
            {
                decorView = window.Call<AndroidJavaObject>("getDecorView");
                visibleFrame = new AndroidJavaObject("android.graphics.Rect");
            }
        }
        catch (AndroidJavaException exception)
        {
            Debug.LogWarning($"Could not measure the Android keyboard: {exception.Message}");
        }
#endif
    }

    private void LateUpdate()
    {
        // JNI/window measurements are only needed while this field is being edited.
        float keyboardHeight = roomInput.isFocused ? GetKeyboardHeightInScreenPixels() : 0;
        bool typing = roomInput.isFocused && (keyboardHeight > 0 ||
            (TouchScreenKeyboard.isSupported && TouchScreenKeyboard.visible));

        if (typing != keyboardLayoutActive)
            SetKeyboardLayout(typing);

        if (!typing)
            return;

        float canvasScale = rootCanvas.scaleFactor;
        if (canvasScale <= 0)
            return;

        // The card's parent is already inset by NavigationSafeArea.
        float keyboardTop = Mathf.Max(0, keyboardHeight - Screen.safeArea.yMin) / canvasScale;
        float availableHeight = ((RectTransform)destinationCard.parent).rect.height - keyboardTop - 48;
        bool inputOnly = availableHeight < 456;
        if (inputOnly != inputOnlyLayoutActive)
            SetInputOnlyLayout(inputOnly);

        float desiredBottom = keyboardTop + 24;
        float highestBottom = ((RectTransform)destinationCard.parent).rect.height -
            destinationCard.rect.height - 24;
        float bottom = Mathf.Clamp(desiredBottom, cardNormalPosition.y,
            Mathf.Max(cardNormalPosition.y, highestBottom));
        destinationCard.anchoredPosition = new Vector2(cardNormalPosition.x, bottom);
    }

    private void SetKeyboardLayout(bool active)
    {
        keyboardLayoutActive = active;
        header.gameObject.SetActive(!active);
        cardHeading.gameObject.SetActive(!active);
        cardAccent.gameObject.SetActive(!active);
        cardHint.gameObject.SetActive(!active);

        if (active)
        {
            destinationCard.sizeDelta = new Vector2(cardNormalSize.x, 456);
            dropdownLabel.anchoredPosition = new Vector2(dropdownLabelNormalPosition.x, -54);
            roomDropdown.anchoredPosition = new Vector2(dropdownNormalPosition.x, -156);
            inputLabel.anchoredPosition = new Vector2(inputLabelNormalPosition.x, -252);
            inputRect.anchoredPosition = new Vector2(inputNormalPosition.x, -354);
        }
        else
        {
            SetInputOnlyLayout(false);
            destinationCard.sizeDelta = cardNormalSize;
            destinationCard.anchoredPosition = cardNormalPosition;
            dropdownLabel.anchoredPosition = dropdownLabelNormalPosition;
            roomDropdown.anchoredPosition = dropdownNormalPosition;
            inputLabel.anchoredPosition = inputLabelNormalPosition;
            inputRect.anchoredPosition = inputNormalPosition;
        }
    }

    private void SetInputOnlyLayout(bool active)
    {
        inputOnlyLayoutActive = active;
        dropdownLabel.gameObject.SetActive(!active);
        roomDropdown.gameObject.SetActive(!active);
        destinationCard.sizeDelta = new Vector2(cardNormalSize.x, active ? 228 : 456);
        inputLabel.anchoredPosition = new Vector2(inputLabelNormalPosition.x, active ? -50 : -252);
        inputRect.anchoredPosition = new Vector2(inputNormalPosition.x, active ? -146 : -354);
    }

    private float GetKeyboardHeightInScreenPixels()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (decorView != null && visibleFrame != null)
        {
            try
            {
                decorView.Call("getWindowVisibleDisplayFrame", visibleFrame);
                using (var rootView = decorView.Call<AndroidJavaObject>("getRootView"))
                {
                    int rootHeight = rootView.Call<int>("getHeight");
                    int visibleHeight = visibleFrame.Get<int>("bottom") - visibleFrame.Get<int>("top");
                    if (rootHeight > 0 && visibleHeight > 0)
                    {
                        // Some Android window modes resize Unity itself when the keyboard opens.
                        if (Screen.height <= visibleHeight + 4)
                            return 0;

                        int coveredHeight = Mathf.Max(0, rootHeight - visibleFrame.Get<int>("bottom"));
                        return coveredHeight * (Screen.height / (float)rootHeight);
                    }
                }
            }
            catch (AndroidJavaException exception)
            {
                Debug.LogWarning($"Could not update the Android keyboard layout: {exception.Message}");
                decorView.Dispose();
                decorView = null;
            }
        }
#endif
        // Other supported platforms may report the keyboard area directly.
        return TouchScreenKeyboard.isSupported ? TouchScreenKeyboard.area.height : 0;
    }

    private void OnDestroy()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        decorView?.Dispose();
        visibleFrame?.Dispose();
#endif
    }
}
