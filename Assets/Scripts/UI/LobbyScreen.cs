using System.Text;
using Fps.Net;
using Fps.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Lobby list screen (tasks C1, C3): shows the server's lobbies, or sample rows when offline,
/// and wires up Join lobby and Make lobby. Back (or Esc) returns to the main menu (C11, A45).
/// </summary>
public class LobbyScreen : MonoBehaviour
{
    [SerializeField] private MenuController menu;
    [SerializeField] private LobbyListView listView;
    [SerializeField] private Button joinButton;
    [SerializeField] private Button makeButton;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private MakeLobbyDialog makeDialog;

    private Button backButton;
    private RoomSession session;
    private NetClient net;
    private string message; // Last error or action result; cleared on refresh.

    private void Awake()
    {
        joinButton.onClick.AddListener(JoinSelected);
        makeButton.onClick.AddListener(OpenMakeDialog);
        listView.RowActivated += room => Join(room);
        backButton = MenuUi.MakeButton("BackButton", transform, "Back", 170f, 100f, 240f, 90f, 48f);
        backButton.onClick.AddListener(Back);
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame || menu.EscHandledFrame == Time.frameCount) return;
        menu.EscHandledFrame = Time.frameCount;
        if (makeDialog.gameObject.activeSelf) makeDialog.Close(); // Esc backs out of the dialog first.
        else Back();
    }

    private void Back()
    {
        if (session != null && session.Busy) return; // A join or create is on its way; let it finish.
        makeDialog.Close();
        menu.ShowMainMenu();
    }

    private void OnEnable()
    {
        session = RoomSession.Instance;
        net = NetClient.Instance;
        if (session == null || net == null)
        {
            listView.Show(LobbyListView.PlaceholderRooms());
            statusText.text = "No network client in the scene.";
            return;
        }
        session.RoomsChanged += Refresh;
        net.ConnectionChanged += OnConnectionChanged;
        makeDialog.Close();
        // A notice when the server dropped this client from its room (A6), else nothing.
        message = session.TakeNotice();
        if (net.IsConnected) session.RefreshRooms();
        Refresh();
    }

    private void OnDisable()
    {
        if (session != null) session.RoomsChanged -= Refresh;
        if (net != null) net.ConnectionChanged -= OnConnectionChanged;
    }

    private void OnConnectionChanged(bool connected)
    {
        message = null;
        Refresh();
    }

    private void Refresh()
    {
        bool online = net.IsConnected;
        listView.Show(online ? session.Rooms : LobbyListView.PlaceholderRooms());

        PlayerText.Plain(statusText); // Messages can contain a room name (A68).
        if (message != null) statusText.text = message;
        else if (!online) statusText.text = "Offline. Showing sample lobbies.\nServer: " + net.Endpoint;
        else if (session.Rooms.Count == 0) statusText.text = "No lobbies yet. Make one!";
        else statusText.text = $"{session.Rooms.Count} lobbies";

        joinButton.interactable = !session.Busy;
        makeButton.interactable = !session.Busy;
        backButton.interactable = !session.Busy;
    }

    private void SetMessage(string text)
    {
        message = text;
        Refresh();
    }

    private void JoinSelected()
    {
        RoomSummary room = listView.Selected;
        if (room == null) SetMessage("Select a lobby first.");
        else Join(room);
    }

    private void Join(RoomSummary room)
    {
        if (!net.IsConnected) { SetMessage("Server not reachable. These are sample lobbies."); return; }
        SetMessage($"Joining \"{room.Name}\"...");
        session.JoinRoom(room.RoomId, error =>
        {
            if (error == null) menu.ShowRoomMenu();
            else SetMessage(error);
        });
    }

    private void OpenMakeDialog()
    {
        if (!net.IsConnected) { SetMessage("Server not reachable."); return; }
        message = null;
        Refresh();
        makeDialog.Open(DefaultRoomName(AuthSession.Instance != null ? AuthSession.Instance.Nickname : null), CreateRoom);
    }

    private void CreateRoom(string roomName)
    {
        makeDialog.SetBusy(true);
        session.CreateRoom(roomName, error =>
        {
            makeDialog.SetBusy(false);
            if (error != null) { makeDialog.SetError(error); return; }
            makeDialog.Close();
            menu.ShowRoomMenu();
        });
    }

    private static string DefaultRoomName(string nickname)
    {
        if (string.IsNullOrEmpty(nickname)) return "New lobby";
        string name = nickname + "'s lobby";
        while (Encoding.UTF8.GetByteCount(name) > RoomSession.MaxRoomNameBytes)
            name = name.Substring(0, name.Length - 1);
        return name;
    }
}
