using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Hides the game-over UI at startup. Call <see cref="GameOver"/> only when the run should end
/// (e.g. from <see cref="CrownGoal"/> when the player reaches the crown).
/// </summary>
[DefaultExecutionOrder(-100)]
public class UIManager : MonoBehaviour
{
    [SerializeField] private GameObject gameOverScreen;
    [Tooltip("Same selection-arrow object as Homescreen. Shown with the game-over UI; leave unassigned if the arrow lives under the game-over panel.")]
    [SerializeField] private GameObject menuCursorRoot;
    [SerializeField] private AudioClip gameOverSound;
    [Tooltip("If true, freezes gameplay (Time.timeScale = 0) when the end screen appears. Off by default.")]
    [SerializeField] private bool pauseTimeWhenGameOverShows;

    private AudioSource audioSource;
    private bool _restartQueued;

    private void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        HideGameOverScreen();
    }

    private void Start()
    {
        HideGameOverScreen();
    }

    private void HideGameOverScreen()
    {
        if (gameOverScreen != null)
            gameOverScreen.SetActive(false);
    }

    #region Game Over Functions

    /// <summary>Shows the end screen and plays sound. Intended to be called only when the player wins (crown).</summary>
    public void GameOver()
    {
        if (gameOverScreen != null)
            gameOverScreen.SetActive(true);
        if (menuCursorRoot != null)
            menuCursorRoot.SetActive(true);
        if (gameOverSound != null && audioSource != null)
            audioSource.PlayOneShot(gameOverSound);
        if (pauseTimeWhenGameOverShows)
            Time.timeScale = 0f;
    }

    public void Restart()
    {
        if (_restartQueued)
            return;
        _restartQueued = true;
        Time.timeScale = 1f;
        PlayerPrefs.SetInt(Homescreen.SkipHomePlayerPrefsKey, 1);
        PlayerPrefs.Save();
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    /// <summary>Goes back to the home screen (build index 0).</summary>
    public void MainMenu()
    {
        GoToHomeScreen();
    }

    /// <summary>Same as <see cref="MainMenu"/> — wire your EXIT button here to return to the home page.</summary>
    public void Quit()
    {
        GoToHomeScreen();
    }

    private void GoToHomeScreen()
    {
        Time.timeScale = 1f;
        PlayerPrefs.DeleteKey(Homescreen.SkipHomePlayerPrefsKey);
        PlayerPrefs.Save();
        // Prevent the EXIT click/tap from immediately activating PLAY on the home screen.
        SelectionArrow.QueueConsumeNextConfirmOnEnable();
        SceneManager.LoadScene(0);
    }

    /// <summary>Closes the application (use only if you add a separate “Quit game” control).</summary>
    public void QuitApplication()
    {
        Time.timeScale = 1f;
        Application.Quit();

#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    #endregion
}
