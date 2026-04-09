using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Software cursor for menu screens (home, game over): follows the pointer, optional keyboard list navigation,
/// activates the hovered/selected <see cref="Button"/> on Enter / E / left-click.
/// Wire each entry in <see cref="buttons"/> to a menu row; assign the same <c>menuCursorRoot</c> on <see cref="Homescreen"/> / <see cref="UIManager"/> so it only shows on those screens.
/// </summary>
public class SelectionArrow : MonoBehaviour
{
    [Header("Cursor")]
    [SerializeField] private bool hideHardwareCursorWhileActive = true;

    [Header("Layout")]
    [SerializeField] private bool keepOnTopLayer = true;
    [SerializeField] private int topmostSortingOrder = 32767;

    [Header("Menu")]
    [SerializeField] private RectTransform[] buttons;
    [Tooltip("Drag the Homescreen component here so PLAY still starts the level if the Button’s OnClick isn’t wired or raycasts miss.")]
    [SerializeField] private Homescreen homescreen;
    [Tooltip("Index in Buttons for PLAY (default 0). Used with Homescreen fallback.")]
    [SerializeField] private int startGameButtonIndex;
    [Tooltip("Drag the UIManager here so EXIT on the GameOver screen can return to home even if the Button’s OnClick isn’t wired.")]
    [SerializeField] private UIManager uiManager;
    [Tooltip("Index in Buttons for RESTART (GameOver screen). Used with UIManager fallback.")]
    [SerializeField] private int restartButtonIndex = 0;
    [Tooltip("Index in Buttons for EXIT (GameOver screen). Used with UIManager fallback.")]
    [SerializeField] private int exitButtonIndex = 1;
    [SerializeField] private AudioClip changeSound;
    [SerializeField] private AudioClip interactSound;
    [SerializeField] private AudioSource audioSource;

    [Header("Pointer")]
    [FormerlySerializedAs("mouseHotspotOffset")]
    [SerializeField] private Vector2 hotspotOffset;
    [Tooltip("Pixels before pointer movement switches back from keyboard selection to mouse follow.")]
    [FormerlySerializedAs("mouseMoveThreshold")]
    [SerializeField] private float mouseWakePixels = 2f;

    [Header("Keyboard")]
    [FormerlySerializedAs("buttonSnapOffset")]
    [SerializeField] private Vector2 snapOffsetLocal;

    [Header("Click")]
    [SerializeField] private bool leftClickInvokesButton = true;

    [Header("Input gating")]
    [Tooltip("Prevents the same key press that activated EXIT from immediately activating PLAY after returning home.")]
    [SerializeField] private float inputLockSecondsOnEnable = 0.2f;

    private RectTransform _arrow;
    private Canvas _rootCanvas;
    private int _index;
    private Vector3 _lastPointerScreen;
    private bool _followPointer = true;
    private float _inputUnlockTime;
    private bool _waitingForRelease;
    private bool _consumeNextConfirm;

    private static int s_hideOsCursor;
    private static List<RaycastResult> s_raycastScratch;
    private static bool s_consumeNextConfirmOnEnableOnce;

    /// <summary>
    /// Call right before showing a menu cursor again (e.g. when returning to Home)
    /// to prevent a trackpad tap / confirm press from activating the first menu row.
    /// </summary>
    public static void QueueConsumeNextConfirmOnEnable()
    {
        s_consumeNextConfirmOnEnableOnce = true;
    }

    private void Awake()
    {
        _arrow = GetComponent<RectTransform>();
        Canvas any = GetComponentInParent<Canvas>();
        _rootCanvas = any != null ? any.rootCanvas : null;

        if (keepOnTopLayer && GetComponent<Canvas>() == null)
        {
            Canvas c = gameObject.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = topmostSortingOrder;
        }

        if (TryGetComponent(out Graphic g))
            g.raycastTarget = false;

        if (audioSource == null)
            audioSource = GetComponent<AudioSource>();
    }

    private void Start()
    {
        ResolveHomescreen();
        ResolveUIManager();
    }

    private void ResolveHomescreen()
    {
        if (homescreen != null)
            return;
        Homescreen[] found = Object.FindObjectsByType<Homescreen>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (found != null && found.Length > 0)
            homescreen = found[0];
    }

    private void ResolveUIManager()
    {
        if (uiManager != null)
            return;
        UIManager[] found = Object.FindObjectsByType<UIManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (found != null && found.Length > 0)
            uiManager = found[0];
    }

    private void OnEnable()
    {
        if (hideHardwareCursorWhileActive)
        {
            s_hideOsCursor++;
            RefreshOsCursorVisibility();
        }

        _index = 0;
        _followPointer = true;
        _waitingForRelease = true;
        _consumeNextConfirm = s_consumeNextConfirmOnEnableOnce;
        s_consumeNextConfirmOnEnableOnce = false;
        _inputUnlockTime = Time.unscaledTime + Mathf.Max(0f, inputLockSecondsOnEnable);
        _lastPointerScreen = ReadPointerScreen();
        if (ScreenToArrowLocal(_lastPointerScreen, out Vector2 local))
            _arrow.anchoredPosition = local + hotspotOffset;
    }

    private void OnDisable()
    {
        if (hideHardwareCursorWhileActive)
        {
            s_hideOsCursor = Mathf.Max(0, s_hideOsCursor - 1);
            RefreshOsCursorVisibility();
        }
    }

    private static void RefreshOsCursorVisibility()
    {
        Cursor.visible = s_hideOsCursor <= 0;
    }

    private void Update()
    {
        if (ParentRect() == null)
            return;

        // Strong gating: require "confirm/click" to be released after enabling,
        // then wait a short time window before accepting presses.
        if (_waitingForRelease)
        {
            if (!AnyConfirmHeld())
            {
                _waitingForRelease = false;
                _inputUnlockTime = Time.unscaledTime + Mathf.Max(0f, inputLockSecondsOnEnable);
            }
        }

        bool inputsUnlocked = !_waitingForRelease && Time.unscaledTime >= _inputUnlockTime;
        Vector2 pointer = ReadPointerScreen();
        float wake = mouseWakePixels * mouseWakePixels;
        if ((pointer - (Vector2)_lastPointerScreen).sqrMagnitude > wake)
            _followPointer = true;
        _lastPointerScreen = pointer;

        bool hasMenu = buttons != null && buttons.Length > 0;

        // Trackpad taps can register as a quick "pressed this frame" without being held.
        // Consume the first confirm/click after enabling so EXIT can't chain into PLAY on return to home.
        bool consumedThisFrame = false;
        if (inputsUnlocked && _consumeNextConfirm && AnyConfirmPressedThisFrame())
        {
            _consumeNextConfirm = false;
            consumedThisFrame = true;
        }

        if (hasMenu)
        {
            if (WasPressed(Key.UpArrow) || WasPressed(Key.W))
            {
                _followPointer = false;
                StepSelection(-1);
            }
            if (WasPressed(Key.DownArrow) || WasPressed(Key.S))
            {
                _followPointer = false;
                StepSelection(1);
            }
            if (!consumedThisFrame && inputsUnlocked && (WasPressed(Key.Enter) || WasPressed(Key.NumpadEnter) || WasPressed(Key.E)))
                PressCurrentButton();
        }

        if (_followPointer)
        {
            if (ScreenToArrowLocal(pointer, out Vector2 local))
                _arrow.anchoredPosition = local + hotspotOffset;

            if (hasMenu)
            {
                int h = HitButtonIndex(pointer);
                if (h >= 0)
                    SelectIndex(h, playSound: true);
            }
        }
        else if (hasMenu)
        {
            RectTransform row = buttons[Mathf.Clamp(_index, 0, buttons.Length - 1)];
            if (row != null)
                SnapArrowTo(row);
        }

        if (!consumedThisFrame && inputsUnlocked && leftClickInvokesButton && ClickPressedThisFrame())
        {
            ResolveHomescreen();
            int hit = HitButtonIndex(pointer);
            if (hit >= 0 && hasMenu)
            {
                _index = hit;
                PressCurrentButton();
            }
            else if (hasMenu && homescreen != null && PointerOverStartGameRow(pointer))
            {
                _index = startGameButtonIndex;
                PressCurrentButton();
            }
        }
    }

    private static bool AnyConfirmHeld()
    {
        if (Keyboard.current != null)
        {
            if (Keyboard.current[Key.Enter].isPressed || Keyboard.current[Key.NumpadEnter].isPressed || Keyboard.current[Key.E].isPressed)
                return true;
        }

        if (Mouse.current != null && Mouse.current.leftButton.isPressed)
            return true;
        if (UnityEngine.InputSystem.Pointer.current != null && UnityEngine.InputSystem.Pointer.current.press.isPressed)
            return true;

        return false;
    }

    private static bool AnyConfirmPressedThisFrame()
    {
        if (Keyboard.current != null)
        {
            if (Keyboard.current[Key.Enter].wasPressedThisFrame || Keyboard.current[Key.NumpadEnter].wasPressedThisFrame || Keyboard.current[Key.E].wasPressedThisFrame)
                return true;
        }

        if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            return true;
        if (UnityEngine.InputSystem.Pointer.current != null && UnityEngine.InputSystem.Pointer.current.press.wasPressedThisFrame)
            return true;

        return false;
    }

    private bool PointerOverStartGameRow(Vector2 screen)
    {
        if (buttons == null || startGameButtonIndex < 0 || startGameButtonIndex >= buttons.Length)
            return false;
        RectTransform row = buttons[startGameButtonIndex];
        if (row == null)
            return false;
        Camera cam = EventCameraFor(row);
        return RectTransformUtility.RectangleContainsScreenPoint(row, screen, cam);
    }

    private void LateUpdate()
    {
        if (!keepOnTopLayer || _rootCanvas == null)
            return;
        Transform t = transform;
        while (t != null && t.parent != null && t.parent != _rootCanvas.transform)
            t = t.parent;
        if (t != null && t.parent == _rootCanvas.transform)
            t.SetAsLastSibling();
    }

    private RectTransform ParentRect()
    {
        if (_arrow != null && _arrow.parent is RectTransform p)
            return p;
        return _rootCanvas != null ? _rootCanvas.transform as RectTransform : null;
    }

    private static Camera EventCameraFor(RectTransform rt)
    {
        Canvas c = rt.GetComponentInParent<Canvas>();
        if (c == null || c.renderMode == RenderMode.ScreenSpaceOverlay)
            return null;
        return c.worldCamera != null ? c.worldCamera : Camera.main;
    }

    private bool ScreenToArrowLocal(Vector2 screen, out Vector2 local)
    {
        local = default;
        RectTransform plane = ParentRect();
        if (plane == null)
            return false;
        Camera cam = EventCameraFor(plane);
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(plane, screen, cam, out local);
    }

    private int HitButtonIndex(Vector2 screen)
    {
        if (buttons == null || buttons.Length == 0)
            return -1;

        // Same hit-test as the UI EventSystem (works when RectangleContainsScreenPoint misses scaled/nested canvases).
        if (EventSystem.current != null)
        {
            if (s_raycastScratch == null)
                s_raycastScratch = new List<RaycastResult>(24);
            else
                s_raycastScratch.Clear();

            var ped = new PointerEventData(EventSystem.current) { position = screen };
            EventSystem.current.RaycastAll(ped, s_raycastScratch);
            foreach (RaycastResult hit in s_raycastScratch)
            {
                Transform t = hit.gameObject.transform;
                for (int i = 0; i < buttons.Length; i++)
                {
                    RectTransform row = buttons[i];
                    if (row == null)
                        continue;
                    if (t == row || t.IsChildOf(row))
                        return i;
                }
            }
        }

        for (int i = 0; i < buttons.Length; i++)
        {
            RectTransform rt = buttons[i];
            if (rt == null)
                continue;
            Camera cam = EventCameraFor(rt);
            if (RectTransformUtility.RectangleContainsScreenPoint(rt, screen, cam))
                return i;
        }
        return -1;
    }

    private void SnapArrowTo(RectTransform row)
    {
        Vector3 world = row.TransformPoint(new Vector3(snapOffsetLocal.x, snapOffsetLocal.y, 0f));
        Camera cam = EventCameraFor(row);
        Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, world);
        if (ScreenToArrowLocal(screen, out Vector2 local))
            _arrow.anchoredPosition = local + hotspotOffset;
    }

    private void StepSelection(int delta)
    {
        if (buttons == null || buttons.Length == 0 || delta == 0)
            return;
        int n = buttons.Length;
        int i = _index + delta;
        if (i < 0)
            i = n - 1;
        else if (i >= n)
            i = 0;
        SelectIndex(i, playSound: true);
    }

    private void SelectIndex(int i, bool playSound)
    {
        i = Mathf.Clamp(i, 0, buttons.Length - 1);
        if (i == _index)
            return;
        _index = i;
        if (playSound && changeSound != null && audioSource != null)
            audioSource.PlayOneShot(changeSound);
    }

    private void PressCurrentButton()
    {
        if (buttons == null || _index < 0 || _index >= buttons.Length)
            return;

        Button b = ResolveButton(buttons[_index]);
        if (b != null && b.interactable)
        {
            if (interactSound != null && audioSource != null)
                audioSource.PlayOneShot(interactSound);
            b.onClick.Invoke();
        }

        if (homescreen != null && _index == startGameButtonIndex && (b == null || b.interactable))
            homescreen.StartGame();

        // GameOver fallback: if RESTART isn't wired, restart the level immediately (skips home via PlayerPrefs).
        if (uiManager != null && _index == restartButtonIndex && (b == null || b.interactable))
            uiManager.Restart();

        // GameOver fallback: if EXIT isn't wired, go back to the home screen.
        if (uiManager != null && _index == exitButtonIndex && (b == null || b.interactable))
            uiManager.Quit();
    }

    private static Button ResolveButton(RectTransform rt)
    {
        if (rt == null)
            return null;
        return rt.GetComponent<Button>()
               ?? rt.GetComponentInParent<Button>()
               ?? rt.GetComponentInChildren<Button>(true);
    }

    private static Vector3 ReadPointerScreen()
    {
        if (Mouse.current != null)
            return Mouse.current.position.ReadValue();
        if (UnityEngine.InputSystem.Pointer.current != null)
            return UnityEngine.InputSystem.Pointer.current.position.ReadValue();
        if (Pen.current != null)
            return Pen.current.position.ReadValue();
        if (Touchscreen.current != null)
            return Touchscreen.current.primaryTouch.position.ReadValue();
        return Vector3.zero;
    }

    private static bool ClickPressedThisFrame()
    {
        if (Mouse.current != null)
            return Mouse.current.leftButton.wasPressedThisFrame;
        if (UnityEngine.InputSystem.Pointer.current != null)
            return UnityEngine.InputSystem.Pointer.current.press.wasPressedThisFrame;
        return false;
    }

    private static bool WasPressed(Key key)
    {
        return Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame;
    }
}
