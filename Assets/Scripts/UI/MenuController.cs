using UnityEngine;

/// <summary>
/// Switches between the top-level menu panels (Main menu, Lobby menu, Room menu).
/// </summary>
public class MenuController : MonoBehaviour
{
    [SerializeField] private GameObject mainMenu;
    [SerializeField] private GameObject lobbyMenu;
    [SerializeField] private GameObject roomMenu;

    private void Awake()
    {
        ShowMainMenu();
    }

    public void ShowMainMenu() => Show(mainMenu);

    public void ShowLobbyMenu() => Show(lobbyMenu);

    public void ShowRoomMenu() => Show(roomMenu);

    /// <summary>Hides every panel (in a room, the room menu is the Esc overlay over the game, C8).</summary>
    public void HideAll() => Show(null);

    public GameObject RoomMenuPanel => roomMenu;
    public bool RoomMenuVisible => roomMenu != null && roomMenu.activeSelf;

    private void Show(GameObject panel)
    {
        SetActive(mainMenu, panel == mainMenu);
        SetActive(lobbyMenu, panel == lobbyMenu);
        SetActive(roomMenu, panel == roomMenu);
    }

    private static void SetActive(GameObject panel, bool active)
    {
        if (panel != null)
        {
            panel.SetActive(active);
        }
    }
}
