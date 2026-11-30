using System.Collections.Generic;
using Fps.Net;
using Fps.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// In-lobby screen (task C4): member list, spectate or play, character select, and exit.
/// In a game it is the Esc overlay; its Settings button opens <see cref="SettingsScreen"/> over it (C7).
/// Everything is driven by <see cref="RoomSession"/>, which follows the server's pushes.
/// </summary>
public class RoomScreen : MonoBehaviour
{
    [SerializeField] private MenuController menu;
    [SerializeField] private TMP_Text titleText;
    [SerializeField] private TMP_Text infoText;
    [SerializeField] private RectTransform playerContent;
    [SerializeField] private PlayerRow playerRowPrefab;
    [SerializeField] private Button spectateButton;
    [SerializeField] private Button[] characterButtons; // Index i = character id i + 1.
    [SerializeField] private Button exitButton;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private Color normalColor = new Color32(0xC0, 0xC0, 0xC0, 0xFF);
    [SerializeField] private Color chosenColor = new Color32(0x9C, 0xC3, 0xF0, 0xFF);

    private const string PendingNotice = "Your change applies when your character dies.";

    private readonly List<PlayerRow> rows = new List<PlayerRow>();
    private RoomSession session;
    private bool requestInFlight;

    private void Awake()
    {
        spectateButton.onClick.AddListener(() => SetState(PlayerRole.RoleSpectator, 0));
        for (int i = 0; i < characterButtons.Length; i++)
        {
            uint id = (uint)(i + 1);
            characterButtons[i].onClick.AddListener(() => SetState(PlayerRole.RolePlayer, id));
        }
        UpdateLabels();
        exitButton.onClick.AddListener(Exit);
        Button settings = MenuUi.MakeButton("SettingsButton", transform, "Settings", 1560f, 830f, 380f, 90f);
        settings.onClick.AddListener(menu.ShowSettings);
    }

    private void OnEnable()
    {
        session = RoomSession.Instance;
        if (session == null) return;
        session.RoomChanged += Refresh;
        CharacterCatalog.Changed += UpdateLabels;
        statusText.text = string.Empty;
        UpdateLabels();
        Refresh();
    }

    private void OnDisable()
    {
        if (session != null) session.RoomChanged -= Refresh;
        CharacterCatalog.Changed -= UpdateLabels;
    }

    private void UpdateLabels()
    {
        for (int i = 0; i < characterButtons.Length; i++)
        {
            var label = characterButtons[i].GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = CharacterCatalog.Name((uint)(i + 1));
        }
    }

    // Phase and time left (A17: shown in the Esc overlay only), refreshed a few times a second.
    private float nextInfoTime;

    private void Update()
    {
        if (session == null || session.CurrentRoom == null || Time.unscaledTime < nextInfoTime) return;
        nextInfoTime = Time.unscaledTime + 0.25f;
        infoText.text = InfoLine(session.CurrentRoom);
    }

    private static string InfoLine(RoomInfo room)
    {
        int playing = 0;
        foreach (PlayerInfo p in room.Players)
            if (p.Role == PlayerRole.RolePlayer) playing++;
        string line = $"{playing}/{room.MaxPlayers} playing, {room.Players.Count} inside";
        GameSession game = GameSession.Instance;
        if (game == null || game.Match == null) return line;
        string phase;
        switch (game.Phase)
        {
            case MatchPhase.PhaseStarting: phase = "Starting"; break;
            case MatchPhase.PhaseOngoing: phase = "In progress"; break;
            case MatchPhase.PhaseFinished: phase = "Finished"; break;
            default: return line;
        }
        int seconds = Mathf.CeilToInt(game.RemainingSeconds);
        return $"{line}  |  {phase}, {seconds / 60}:{seconds % 60:00} left";
    }

    private void Refresh()
    {
        RoomInfo room = session.CurrentRoom;
        if (room == null)
        {
            menu.ShowLobbyMenu();
            return;
        }

        PlayerText.Set(titleText, room.Name); // A68
        infoText.text = InfoLine(room);

        while (rows.Count < room.Players.Count) rows.Add(Instantiate(playerRowPrefab, playerContent));
        while (rows.Count > room.Players.Count)
        {
            Destroy(rows[rows.Count - 1].gameObject);
            rows.RemoveAt(rows.Count - 1);
        }
        for (int i = 0; i < room.Players.Count; i++)
            rows[i].Bind(room.Players[i], room.Players[i].PlayerId == session.MyPlayerId);

        // A change made while your character lives is pending until it dies (A13); show the choice.
        PlayerInfo me = session.Me;
        PlayerRole role = me == null ? PlayerRole.RoleSpectator : me.HasPendingChange ? me.PendingRole : me.Role;
        uint character = me == null ? 0 : me.HasPendingChange ? me.PendingCharacterId : me.CharacterId;
        bool spectating = role == PlayerRole.RoleSpectator;
        Tint(spectateButton, spectating);
        for (int i = 0; i < characterButtons.Length; i++)
            Tint(characterButtons[i], !spectating && character == i + 1);
        if (me != null && me.HasPendingChange && !requestInFlight && string.IsNullOrEmpty(statusText.text))
            statusText.text = PendingNotice;
        else if ((me == null || !me.HasPendingChange) && statusText.text == PendingNotice)
            statusText.text = string.Empty;

        bool idle = !requestInFlight && !session.Busy;
        spectateButton.interactable = idle;
        foreach (Button b in characterButtons) b.interactable = idle;
        exitButton.interactable = !session.Busy;
    }

    private void Tint(Button button, bool chosen)
    {
        button.targetGraphic.color = chosen ? chosenColor : normalColor;
    }

    private void SetState(PlayerRole role, uint characterId)
    {
        requestInFlight = true;
        statusText.text = string.Empty;
        Refresh();
        session.SetLobbyState(role, characterId, error =>
        {
            requestInFlight = false;
            statusText.text = error ?? string.Empty;
            if (isActiveAndEnabled) Refresh();
        });
    }

    private void Exit()
    {
        statusText.text = "Leaving...";
        session.LeaveRoom(_ => menu.ShowLobbyMenu());
    }
}
