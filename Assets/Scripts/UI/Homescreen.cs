using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using UnityEngine.InputSystem;

/// <summary>
/// The first screen when the game starts. Put this on your home page object (or assign <see cref="homePage"/>).
/// Assign <see cref="levelRoot"/> to a parent of the player/level (required so the level stays off until PLAY).
/// Hook your PLAY button to <see cref="StartGame"/> or <see cref="PlayGame"/>.
/// </summary>
[DefaultExecutionOrder(-500)]
public class Homescreen : MonoBehaviour
{
    public const string SkipHomePlayerPrefsKey = "SkipHomeScreen";

    [Header("Input guard")]
    [Tooltip("Prevents input carryover (e.g. trackpad tap on EXIT) from instantly activating PLAY when returning to Home.")]
    [SerializeField] private bool guardStartOnShowHome = true;
    [Tooltip("After inputs are released, wait this long before allowing StartGame to work.")]
    [SerializeField] private float startGuardSeconds = 0.25f;

    [Tooltip("The home UI to show first. Leave empty to use this GameObject.")]
    [FormerlySerializedAs("homeScreenRoot")]
    [SerializeField] private GameObject homePage;

    [Tooltip("The level or player hierarchy to turn on when PLAY is pressed (usually off at start).")]
    [FormerlySerializedAs("gameplayRoot")]
    [SerializeField] private GameObject levelRoot;

    [Tooltip("The selection-arrow / menu cursor object. Shown only on the home screen; hidden during gameplay. Use the same object as UIManager’s menu cursor for game-over.")]
    [SerializeField] private GameObject menuCursorRoot;

    [Tooltip("Optional: drag your PLAY Button here so a normal UI click always calls StartGame (works even if SelectionArrow misses the hit).")]
    [SerializeField] private Button playButton;

    private GameObject Home => homePage != null ? homePage : gameObject;
    private bool _started;
    private bool _waitingForRelease;
    private float _startAllowedTime;

    private void Awake()
    {
        if (playButton != null)
            playButton.onClick.AddListener(StartGame);

        // Run in Awake (not Start) so the level can be disabled before other scripts' Start/Update.
        if (PlayerPrefs.GetInt(SkipHomePlayerPrefsKey, 0) == 1)
        {
            PlayerPrefs.DeleteKey(SkipHomePlayerPrefsKey);
            PlayerPrefs.Save();
            ShowLevel();
            return;
        }

        ShowHomeOnly();
    }

    private void OnEnable()
    {
        ArmStartGuard();
    }

    private void Update()
    {
        if (!guardStartOnShowHome)
            return;

        if (_waitingForRelease)
        {
            if (!AnyConfirmHeld())
            {
                _waitingForRelease = false;
                _startAllowedTime = Time.unscaledTime + Mathf.Max(0f, startGuardSeconds);
            }
        }
    }

    private void OnDestroy()
    {
        if (playButton != null)
            playButton.onClick.RemoveListener(StartGame);
    }

    private void ShowHomeOnly()
    {
        Home.SetActive(true);
        if (levelRoot != null)
            levelRoot.SetActive(false);
        if (menuCursorRoot != null)
            menuCursorRoot.SetActive(true);

        ArmStartGuard();
    }

    private void ShowLevel()
    {
        GameObject home = Home;

        // If level lived under the home UI, turning off Home would keep the level off. Move it out first.
        if (levelRoot != null && home != null && levelRoot.transform.IsChildOf(home.transform))
            levelRoot.transform.SetParent(home.transform.parent, true);

        if (levelRoot != null)
            levelRoot.SetActive(true);

        if (menuCursorRoot != null)
            menuCursorRoot.SetActive(false);

        if (home != null)
            home.SetActive(false);

        if (levelRoot == null)
            Debug.LogWarning("[Homescreen] Level Root is not assigned — nothing will be enabled when PLAY runs. Assign the parent of your player/level in the Inspector.", this);
    }

    /// <summary>Wire your PLAY button to this.</summary>
    public void StartGame()
    {
        if (guardStartOnShowHome && !CanStartNow())
            return;

        if (_started)
            return;
        _started = true;
        ShowLevel();
    }

    /// <summary>Same as <see cref="StartGame"/> — useful if your button still calls PlayGame.</summary>
    public void PlayGame() => StartGame();

    private void ArmStartGuard()
    {
        if (!guardStartOnShowHome)
            return;
        _waitingForRelease = true;
        _startAllowedTime = float.PositiveInfinity;
    }

    private bool CanStartNow()
    {
        if (_waitingForRelease)
            return false;
        return Time.unscaledTime >= _startAllowedTime;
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
}
