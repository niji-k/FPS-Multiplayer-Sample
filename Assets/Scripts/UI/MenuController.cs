using Fps.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Switches between the top-level menu panels (Login, Main menu, Lobby menu, Room menu, Settings, Ranking).
/// Also adds the main menu's runtime parts (A44, A45): Settings and Quit, the Ranking screen (C6), and (C13)
/// the logged-in nickname and Log out. The app starts on the login screen and returns there whenever
/// the session ends (<see cref="AuthSession.LoggedOut"/>).
/// </summary>
public class MenuController : MonoBehaviour
{
    [SerializeField] private GameObject mainMenu;
    [SerializeField] private GameObject lobbyMenu;
    [SerializeField] private GameObject roomMenu;

    private GameObject settingsMenu;
    private RankingScreen rankingScreen;
    private GameObject rankingMenu;
    private LoginScreen loginScreen;
    private GameObject loginMenu;
    private TMP_Text nicknameText;
    private Button logoutButton;
    private AuthSession auth;
    private GameObject settingsReturn; // The panel Settings was opened from.

    /// <summary>Frame on which a panel already used Esc, so a second handler in the same frame skips it.</summary>
    public int EscHandledFrame { get; set; } = -1;

    private void Awake()
    {
        settingsMenu = SettingsScreen.Create(transform, this).gameObject;
        rankingScreen = RankingScreen.Create(transform, this);
        rankingMenu = rankingScreen.gameObject;
        loginScreen = LoginScreen.Create(transform, this);
        loginMenu = loginScreen.gameObject;
        BuildMainMenuExtras();
        ShowLogin(null);
    }

    private void Start()
    {
        auth = AuthSession.Instance;
        if (auth != null) auth.LoggedOut += OnLoggedOut;
    }

    private void OnDestroy()
    {
        if (auth != null) auth.LoggedOut -= OnLoggedOut;
    }

    /// <summary>Shows the main menu; without a login, the login screen instead (C13).</summary>
    public void ShowMainMenu()
    {
        if (AuthSession.Instance != null && !AuthSession.Instance.LoggedIn) { ShowLogin(null); return; }
        PlayerText.Set(nicknameText, AuthSession.Instance != null ? AuthSession.Instance.Nickname : string.Empty); // A68
        if (logoutButton != null) logoutButton.interactable = true;
        Show(mainMenu);
    }

    /// <summary>Shows the login screen, with an optional notice (why the session ended).</summary>
    public void ShowLogin(string notice)
    {
        loginScreen.SetNotice(notice);
        Show(loginMenu);
    }

    /// <summary>Called by the login screen after a successful login.</summary>
    public void OnLoggedIn() => ShowMainMenu();

    // The session ended. Room and game have been left already (AuthSession resets RoomSession first).
    private void OnLoggedOut(string notice) => ShowLogin(notice);

    public bool LoginVisible => loginMenu != null && loginMenu.activeSelf;
    public LoginScreen Login => loginScreen;

    public void ShowLobbyMenu() => Show(lobbyMenu);

    public void ShowRoomMenu() => Show(roomMenu);

    /// <summary>Opens the Ranking screen (C6); it fetches on open. Needs a login, like the main menu.</summary>
    public void ShowRanking()
    {
        if (AuthSession.Instance != null && !AuthSession.Instance.LoggedIn) { ShowLogin(null); return; }
        Show(rankingMenu);
    }

    public bool RankingVisible => rankingMenu != null && rankingMenu.activeSelf;
    public RankingScreen Ranking => rankingScreen;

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
            foreach (GameObject panel in new[] { loginMenu, mainMenu, lobbyMenu, roomMenu, settingsMenu, rankingMenu })
                if (panel != null && panel.activeSelf) return panel;
            return null;
        }
    }

    private void Show(GameObject panel)
    {
        SetActive(loginMenu, panel == loginMenu);
        SetActive(mainMenu, panel == mainMenu);
        SetActive(lobbyMenu, panel == lobbyMenu);
        SetActive(roomMenu, panel == roomMenu);
        SetActive(settingsMenu, panel == settingsMenu);
        SetActive(rankingMenu, panel == rankingMenu);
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

        Button ranking = FindButton(main, "RankingButton");
        if (ranking != null) ranking.onClick.AddListener(ShowRanking); // C6

        Button quit = MenuUi.MakeButton("QuitButton", main, "Quit", 170f, 990f, 240f, 90f, 48f);
        quit.onClick.AddListener(Quit);

        // C13: the typed display name is gone; the account's nickname shows where it was.
        foreach (string old in new[] { "NameLabel", "NameField" })
        {
            Transform t = main.Find(old);
            if (t != null) Destroy(t.gameObject);
        }
        TMP_Text loggedInAs = MenuUi.Text("LoggedInAs", main, "Logged in as", 36f, false);
        MenuUi.PlaceTopLeft(loggedInAs.rectTransform, 1532f, 412f, 520f, 50f);
        nicknameText = MenuUi.Text("Nickname", main, "", 48f, true);
        MenuUi.PlaceTopLeft(nicknameText.rectTransform, 1532f, 476f, 520f, 70f);

        logoutButton = MenuUi.MakeButton("LogoutButton", main, "Log out", 1750f, 100f, 240f, 90f, 48f);
        logoutButton.onClick.AddListener(Logout);
    }

    private void Logout()
    {
        if (AuthSession.Instance == null || !AuthSession.Instance.LoggedIn) { ShowLogin(null); return; }
        logoutButton.interactable = false; // The reply (or a timeout) brings up the login screen.
        AuthSession.Instance.Logout();
    }

    private static Button FindButton(Transform parent, string name)
    {
        Transform child = parent.Find(name);
        Button button = child != null ? child.GetComponent<Button>() : null;
        if (button == null) Debug.LogWarning($"[Menu] {parent.name}/{name} not found.");
        return button;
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
