using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Switches between the top-level menu panels (Main menu, Lobby menu, Room menu, Settings).
/// Also adds the main menu's runtime parts (A44, A45): Settings and Quit, and the Ranking notice.
/// </summary>
public class MenuController : MonoBehaviour
{
    [SerializeField] private GameObject mainMenu;
    [SerializeField] private GameObject lobbyMenu;
    [SerializeField] private GameObject roomMenu;

    private GameObject settingsMenu;
    private GameObject settingsReturn; // The panel Settings was opened from.
    private TMP_Text notice;
    private Coroutine noticeRoutine;

    /// <summary>Frame on which a panel already used Esc, so a second handler in the same frame skips it.</summary>
    public int EscHandledFrame { get; set; } = -1;

    private void Awake()
    {
        settingsMenu = SettingsScreen.Create(transform, this).gameObject;
        BuildMainMenuExtras();
        ShowMainMenu();
    }

    public void ShowMainMenu() => Show(mainMenu);

    public void ShowLobbyMenu() => Show(lobbyMenu);

    public void ShowRoomMenu() => Show(roomMenu);

    /// <summary>Opens Settings over the current panel; Back returns there (the room overlay in a game).</summary>
    public void ShowSettings()
    {
        GameObject current = CurrentPanel;
        if (current == settingsMenu) return;
        settingsReturn = current;
        Show(settingsMenu);
    }

    public void CloseSettings()
    {
        if (!SettingsVisible) return;
        Show(settingsReturn != null ? settingsReturn : mainMenu);
    }

    /// <summary>Hides every panel (in a room, the room menu is the Esc overlay over the game, C8).</summary>
    public void HideAll() => Show(null);

    public GameObject RoomMenuPanel => roomMenu;
    public bool RoomMenuVisible => roomMenu != null && roomMenu.activeSelf;
    public bool SettingsVisible => settingsMenu != null && settingsMenu.activeSelf;

    /// <summary>True while a panel covers the game: the room overlay, or Settings opened from it.</summary>
    public bool OverlayVisible => RoomMenuVisible || SettingsVisible;

    private GameObject CurrentPanel
    {
        get
        {
            foreach (GameObject panel in new[] { mainMenu, lobbyMenu, roomMenu, settingsMenu })
                if (panel != null && panel.activeSelf) return panel;
            return null;
        }
    }

    private void Show(GameObject panel)
    {
        SetActive(mainMenu, panel == mainMenu);
        SetActive(lobbyMenu, panel == lobbyMenu);
        SetActive(roomMenu, panel == roomMenu);
        SetActive(settingsMenu, panel == settingsMenu);
        if (panel != settingsMenu) settingsReturn = null;
    }

    private static void SetActive(GameObject panel, bool active)
    {
        if (panel != null)
        {
            panel.SetActive(active);
        }
    }

    // ---------- Main menu (C7, C11) ----------

    private void BuildMainMenuExtras()
    {
        if (mainMenu == null) return;
        Transform main = mainMenu.transform;

        Button settings = FindButton(main, "SettingsButton");
        if (settings != null) settings.onClick.AddListener(ShowSettings);

        // Ranking (C6) waits for D2/D4: say so instead of doing nothing.
        Button ranking = FindButton(main, "RankingButton");
        if (ranking != null) ranking.onClick.AddListener(() => ShowNotice("Ranking is coming soon."));

        Button quit = MenuUi.MakeButton("QuitButton", main, "Quit", 170f, 990f, 240f, 90f, 48f);
        quit.onClick.AddListener(Quit);

        notice = MenuUi.Text("Notice", main, "", 36f, false, TextAlignmentOptions.MidlineRight);
        MenuUi.PlaceTopLeft(notice.rectTransform, 1080f, 778f, 480f, 104f);
    }

    private static Button FindButton(Transform parent, string name)
    {
        Transform child = parent.Find(name);
        Button button = child != null ? child.GetComponent<Button>() : null;
        if (button == null) Debug.LogWarning($"[Menu] {parent.name}/{name} not found.");
        return button;
    }

    public void ShowNotice(string text)
    {
        if (notice == null) return;
        if (noticeRoutine != null) StopCoroutine(noticeRoutine);
        notice.text = text;
        noticeRoutine = StartCoroutine(ClearNotice());
    }

    private IEnumerator ClearNotice()
    {
        yield return new WaitForSecondsRealtime(3f);
        notice.text = string.Empty;
        noticeRoutine = null;
    }

    /// <summary>Quits the app; in the Editor, stops Play Mode.</summary>
    public static void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
