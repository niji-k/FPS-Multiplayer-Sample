using System;
using Fps.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>One row of the lobby list (task C1). Click selects; double-click joins.</summary>
public class LobbyRow : MonoBehaviour, IPointerClickHandler
{
    [SerializeField] private Image background;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text playersText;
    [SerializeField] private TMP_Text membersText;
    [SerializeField] private Color normalColor = new Color32(0xE6, 0xE6, 0xE6, 0xFF);
    [SerializeField] private Color selectedColor = new Color32(0x9C, 0xC3, 0xF0, 0xFF);

    public RoomSummary Room { get; private set; }

    public event Action<LobbyRow> Clicked;
    public event Action<LobbyRow> DoubleClicked;

    public void Bind(RoomSummary room)
    {
        Room = room;
        PlayerText.Set(nameText, room.Name); // Player-supplied (A68).
        playersText.text = $"{room.PlayerCount}/{room.MaxPlayers} playing";
        membersText.text = $"{room.MemberCount} inside";
    }

    public void SetSelected(bool selected)
    {
        background.color = selected ? selectedColor : normalColor;
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        Clicked?.Invoke(this);
        if (eventData.clickCount == 2) DoubleClicked?.Invoke(this);
    }
}
