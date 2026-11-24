using Fps.Net;
using TMPro;
using UnityEngine;

/// <summary>
/// Main menu field for the player's display name. Provisional identity until D2 is decided.
/// </summary>
[RequireComponent(typeof(TMP_InputField))]
public class DisplayNameField : MonoBehaviour
{
    private TMP_InputField input;

    private void Awake()
    {
        input = GetComponent<TMP_InputField>();
        input.characterLimit = RoomSession.MaxDisplayNameBytes; // Byte limit is checked on send.
        input.onEndEdit.AddListener(Save);
    }

    private void OnEnable()
    {
        if (RoomSession.Instance != null) input.text = RoomSession.Instance.DisplayName;
    }

    private void Save(string value)
    {
        RoomSession session = RoomSession.Instance;
        if (session == null) return;
        if (string.IsNullOrWhiteSpace(value)) input.text = session.DisplayName; // Keep the old name.
        else session.DisplayName = value;
    }
}
