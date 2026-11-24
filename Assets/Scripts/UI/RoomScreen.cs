using System.Collections.Generic;
using Fps.Net;
using Fps.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// In-lobby screen (task C4): member list, spectate or play, character select, and exit.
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
            var label = characterButtons[i].GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = CharacterCatalog.Name(id);
        }
        exitButton.onClick.AddListener(Exit);
    }

    private void OnEnable()
    {
        session = RoomSession.Instance;
        if (session == null) return;
        session.RoomChanged += Refresh;
        statusText.text = string.Empty;
        Refresh();
    }

    private void OnDisable()
    {
        if (session != null) session.RoomChanged -= Refresh;
    }

    private void Refresh()
    {
        RoomInfo room = session.CurrentRoom;
        if (room == null)
        {
            menu.ShowLobbyMenu();
            return;
        }

        int playing = 0;
        foreach (PlayerInfo p in room.Players)
            if (p.Role == PlayerRole.RolePlayer) playing++;
        titleText.text = room.Name;
        infoText.text = $"{playing}/{room.MaxPlayers} playing, {room.Players.Count} inside";

        while (rows.Count < room.Players.Count) rows.Add(Instantiate(playerRowPrefab, playerContent));
        while (rows.Count > room.Players.Count)
        {
            Destroy(rows[rows.Count - 1].gameObject);
            rows.RemoveAt(rows.Count - 1);
        }
        for (int i = 0; i < room.Players.Count; i++)
            rows[i].Bind(room.Players[i], room.Players[i].PlayerId == session.MyPlayerId);

        PlayerInfo me = session.Me;
        bool spectating = me == null || me.Role == PlayerRole.RoleSpectator;
        Tint(spectateButton, spectating);
        for (int i = 0; i < characterButtons.Length; i++)
            Tint(characterButtons[i], !spectating && me.CharacterId == i + 1);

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
