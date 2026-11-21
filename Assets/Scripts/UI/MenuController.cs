using UnityEngine;

/// <summary>
/// Switches between the top-level menu panels (Main menu, Lobby menu).
/// </summary>
public class MenuController : MonoBehaviour
{
    [SerializeField] private GameObject mainMenu;
    [SerializeField] private GameObject lobbyMenu;

    private void Awake()
    {
        ShowMainMenu();
    }

    public void ShowMainMenu()
    {
        SetActive(mainMenu, true);
        SetActive(lobbyMenu, false);
    }

    public void ShowLobbyMenu()
    {
        SetActive(mainMenu, false);
        SetActive(lobbyMenu, true);
    }

    private static void SetActive(GameObject panel, bool active)
    {
        if (panel != null)
        {
            panel.SetActive(active);
        }
    }
}
