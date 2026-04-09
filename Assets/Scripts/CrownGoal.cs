using UnityEngine;

/// <summary>
/// Attach to the same GameObject as your crown trigger — e.g. <b>NEW crown pixel</b> if that object has the collider.
/// Requires a <see cref="Collider2D"/> with <b>Is Trigger</b> on <i>this</i> object (or put this script on whichever object owns that trigger).
/// When the player enters, calls <see cref="UIManager.GameOver"/> once.
/// </summary>
public class CrownGoal : MonoBehaviour
{
    [SerializeField] private UIManager uiManager;
    [SerializeField] private string playerTag = "Player";

    private bool triggered;

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (triggered || !other.CompareTag(playerTag))
            return;

        if (uiManager == null)
            uiManager = Object.FindFirstObjectByType<UIManager>();
        if (uiManager == null)
            return;

        triggered = true;
        uiManager.GameOver();
    }
}
