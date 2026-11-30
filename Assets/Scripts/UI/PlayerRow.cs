using Fps.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>One member row in the in-lobby player list (task C4).</summary>
public class PlayerRow : MonoBehaviour
{
    [SerializeField] private Image background;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text roleText;
    [SerializeField] private TMP_Text characterText;
    [SerializeField] private Color normalColor = new Color32(0xE6, 0xE6, 0xE6, 0xFF);
    [SerializeField] private Color meColor = new Color32(0xF5, 0xE6, 0xA8, 0xFF);

    public void Bind(PlayerInfo player, bool isMe)
    {
        PlayerText.Set(nameText, isMe ? player.DisplayName + " (you)" : player.DisplayName); // A68
        bool playing = player.Role == PlayerRole.RolePlayer;
        roleText.text = playing ? "Player" : "Spectator";
        characterText.text = playing ? CharacterCatalog.Name(player.CharacterId) : "-";
        if (player.HasPendingChange) // A13: applied when the character dies.
        {
            string next = player.PendingRole == PlayerRole.RolePlayer ? CharacterCatalog.Name(player.PendingCharacterId) : "Spectator";
            characterText.text = "-> " + next; // The column is narrow; the current character is in the game.
        }
        background.color = isMe ? meColor : normalColor;
    }
}
