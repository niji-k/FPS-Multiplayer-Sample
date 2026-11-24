using System;
using System.Collections.Generic;
using System.Text;
using Fps.Protocol;
using UnityEngine;

namespace Fps.Net
{
    /// <summary>
    /// Client-side lobby and room state on top of <see cref="NetClient"/> (tasks C3, C4).
    /// Keeps the lobby list and the current room in sync with replies and pushes (schema P3).
    /// All callbacks take an error message: null means success.
    /// </summary>
    [RequireComponent(typeof(NetClient))]
    [DefaultExecutionOrder(-90)]
    public sealed class RoomSession : MonoBehaviour
    {
        public const int MaxRoomNameBytes = 32;
        public const int MaxDisplayNameBytes = 16;
        private const string DisplayNameKey = "fps.displayName";

        public static RoomSession Instance { get; private set; }

        /// <summary>Provisional identity (D2 open): a display name stored in PlayerPrefs.</summary>
        public string DisplayName
        {
            get => displayName;
            set
            {
                displayName = (value ?? string.Empty).Trim();
                PlayerPrefs.SetString(DisplayNameKey, displayName);
            }
        }

        public IReadOnlyList<RoomSummary> Rooms => rooms;
        /// <summary>The room this client is in, or null. Players are kept in join order.</summary>
        public RoomInfo CurrentRoom { get; private set; }
        public uint MyPlayerId { get; private set; }
        /// <summary>True while a create, join or leave request is in flight.</summary>
        public bool Busy { get; private set; }

        public event Action RoomsChanged;
        /// <summary>Entered, left, or a member changed.</summary>
        public event Action RoomChanged;

        private NetClient net;
        private string displayName;
        private readonly List<RoomSummary> rooms = new List<RoomSummary>();

        // Join in flight: pushes for this room arrive on the SUB socket before the reply may,
        // so they are buffered and replayed on top of the reply's snapshot.
        private uint joiningRoomId;
        private readonly List<Envelope> bufferedPushes = new List<Envelope>();

        public PlayerInfo Me => CurrentRoom == null ? null : FindPlayer(MyPlayerId);

        private void Awake()
        {
            if (Instance != null && Instance != this) return; // NetClient destroys the duplicate object.
            Instance = this;
            net = GetComponent<NetClient>();
            displayName = PlayerPrefs.GetString(DisplayNameKey, string.Empty);
            if (string.IsNullOrEmpty(displayName))
                DisplayName = "Player" + UnityEngine.Random.Range(1000, 10000);
        }

        private void Start()
        {
            if (Instance != this) return;
            net.PushReceived += OnPush;
            net.ConnectionChanged += OnConnectionChanged;
            net.Subscribe(NetClient.GlobalTopic);
            // Leave the room when Play Mode stops or the app quits; otherwise the server keeps
            // this player in the room until it detects the disconnect (S9).
            net.FarewellProvider = () => CurrentRoom != null || joiningRoomId != 0
                ? new Envelope { ReqLeaveRoom = new ReqLeaveRoom() }
                : null;
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            net.PushReceived -= OnPush;
            net.ConnectionChanged -= OnConnectionChanged;
            Instance = null;
        }

        private void OnConnectionChanged(bool connected)
        {
            if (connected) RefreshRooms();
        }

        // ---------- Requests ----------

        public void RefreshRooms(Action<string> onDone = null)
        {
            net.Send(new Envelope { ReqRoomList = new ReqRoomList() }, reply =>
            {
                string error = CheckReply(reply, Envelope.PayloadOneofCase.ResRoomList);
                if (error == null) SetRooms(reply.ResRoomList.Rooms);
                onDone?.Invoke(error);
            });
        }

        public void CreateRoom(string roomName, Action<string> onDone)
        {
            roomName = (roomName ?? string.Empty).Trim();
            string error = ValidateName(roomName, MaxRoomNameBytes, "Lobby name")
                           ?? ValidateName(DisplayName, MaxDisplayNameBytes, "Your name");
            if (error != null || !TryBeginBusy(out error)) { onDone?.Invoke(error); return; }

            var request = new Envelope
            {
                ReqCreateRoom = new ReqCreateRoom { RoomName = roomName, DisplayName = DisplayName }
            };
            SendWithLeaveRetry(request, Envelope.PayloadOneofCase.ResCreateRoom, reply =>
            {
                var res = reply.ResCreateRoom;
                // Room id is unknown until now, so subscribe after the reply (see P3 notes).
                net.Subscribe(NetClient.RoomTopic(res.Room.RoomId));
                EnterRoom(res.Room, res.YourPlayerId);
            }, onDone);
        }

        public void JoinRoom(uint roomId, Action<string> onDone)
        {
            string error = ValidateName(DisplayName, MaxDisplayNameBytes, "Your name");
            if (error != null || !TryBeginBusy(out error)) { onDone?.Invoke(error); return; }

            // Subscribe first, so pushes sent while the join is processed are not lost.
            joiningRoomId = roomId;
            bufferedPushes.Clear();
            net.Subscribe(NetClient.RoomTopic(roomId));

            var request = new Envelope
            {
                ReqJoinRoom = new ReqJoinRoom { RoomId = roomId, DisplayName = DisplayName }
            };
            SendWithLeaveRetry(request, Envelope.PayloadOneofCase.ResJoinRoom, reply =>
            {
                var res = reply.ResJoinRoom;
                EnterRoom(res.Room, res.YourPlayerId);
            }, err =>
            {
                if (err != null && CurrentRoom == null) net.Unsubscribe(NetClient.RoomTopic(roomId));
                joiningRoomId = 0;
                bufferedPushes.Clear();
                onDone?.Invoke(err);
            });
        }

        /// <summary>Leaves the current room. Local state is cleared even if the server does not answer.</summary>
        public void LeaveRoom(Action<string> onDone = null)
        {
            if (CurrentRoom == null) { onDone?.Invoke(null); return; }
            if (!TryBeginBusy(out string error)) { onDone?.Invoke(error); return; }

            uint roomId = CurrentRoom.RoomId;
            net.Send(new Envelope { ReqLeaveRoom = new ReqLeaveRoom() }, reply =>
            {
                Busy = false;
                string err = CheckReply(reply, Envelope.PayloadOneofCase.ResLeaveRoom);
                if (err == null && reply.ResLeaveRoom.Result != RoomResult.RoomOk
                    && reply.ResLeaveRoom.Result != RoomResult.RoomNotInRoom)
                    err = Describe(reply.ResLeaveRoom.Result);
                net.Unsubscribe(NetClient.RoomTopic(roomId));
                CurrentRoom = null;
                MyPlayerId = 0;
                RaiseRoomChanged();
                RefreshRooms();
                onDone?.Invoke(err);
            });
        }

        /// <summary>Spectate (characterId ignored) or play with a character (characterId != 0).</summary>
        public void SetLobbyState(PlayerRole role, uint characterId, Action<string> onDone = null)
        {
            if (CurrentRoom == null) { onDone?.Invoke("You are not in a lobby."); return; }

            var request = new Envelope
            {
                ReqSetLobbyState = new ReqSetLobbyState
                {
                    Role = role,
                    CharacterId = role == PlayerRole.RolePlayer ? characterId : 0
                }
            };
            net.Send(request, reply =>
            {
                string err = CheckReply(reply, Envelope.PayloadOneofCase.ResSetLobbyState);
                if (err == null)
                {
                    var res = reply.ResSetLobbyState;
                    if (res.You != null && CurrentRoom != null) Upsert(res.You);
                    if (res.Result != RoomResult.RoomOk) err = Describe(res.Result);
                    RaiseRoomChanged();
                }
                onDone?.Invoke(err);
            });
        }

        // ---------- Helpers ----------

        private bool TryBeginBusy(out string error)
        {
            error = Busy ? "Please wait for the previous request."
                  : !net.IsConnected ? "Server not reachable."
                  : null;
            if (error != null) return false;
            Busy = true;
            return true;
        }

        /// <summary>
        /// Sends a create or join. If the server still has this client in a room (for example after
        /// a reply timed out), leaves that room once and retries.
        /// </summary>
        private void SendWithLeaveRetry(Envelope request, Envelope.PayloadOneofCase expected,
            Action<Envelope> onOk, Action<string> onDone, bool retried = false)
        {
            net.Send(request, reply =>
            {
                string err = CheckReply(reply, expected);
                RoomResult result = err == null ? ResultOf(reply) : RoomResult.RoomOk;

                if (err == null && result == RoomResult.RoomAlreadyInRoom && !retried)
                {
                    net.Send(new Envelope { ReqLeaveRoom = new ReqLeaveRoom() },
                        _ => SendWithLeaveRetry(request.Clone(), expected, onOk, onDone, true));
                    return;
                }

                Busy = false;
                if (err == null && result != RoomResult.RoomOk) err = Describe(result);
                if (err == null) onOk(reply);
                onDone?.Invoke(err);
            });
        }

        private static RoomResult ResultOf(Envelope reply)
        {
            switch (reply.PayloadCase)
            {
                case Envelope.PayloadOneofCase.ResCreateRoom: return reply.ResCreateRoom.Result;
                case Envelope.PayloadOneofCase.ResJoinRoom: return reply.ResJoinRoom.Result;
                default: return RoomResult.RoomOk;
            }
        }

        private void EnterRoom(RoomInfo room, uint myPlayerId)
        {
            CurrentRoom = room.Clone();
            MyPlayerId = myPlayerId;
            foreach (Envelope push in bufferedPushes) Apply(push);
            bufferedPushes.Clear();
            joiningRoomId = 0;
            RaiseRoomChanged();
        }

        private void OnPush(string topic, Envelope push)
        {
            switch (push.PayloadCase)
            {
                case Envelope.PayloadOneofCase.ResRoomListPush:
                    SetRooms(push.ResRoomListPush.Rooms);
                    return;
                case Envelope.PayloadOneofCase.ResEnterRoomPush:
                case Envelope.PayloadOneofCase.ResLeaveRoomPush:
                case Envelope.PayloadOneofCase.ResLobbyStatePush:
                    uint roomId = RoomIdOf(push);
                    if (CurrentRoom == null && roomId == joiningRoomId && joiningRoomId != 0)
                        bufferedPushes.Add(push);
                    else if (CurrentRoom != null && CurrentRoom.RoomId == roomId && Apply(push))
                        RaiseRoomChanged();
                    return;
            }
        }

        private static uint RoomIdOf(Envelope push)
        {
            switch (push.PayloadCase)
            {
                case Envelope.PayloadOneofCase.ResEnterRoomPush: return push.ResEnterRoomPush.RoomId;
                case Envelope.PayloadOneofCase.ResLeaveRoomPush: return push.ResLeaveRoomPush.RoomId;
                case Envelope.PayloadOneofCase.ResLobbyStatePush: return push.ResLobbyStatePush.RoomId;
                default: return 0;
            }
        }

        // Pushes are idempotent here (upsert / remove), so replaying them over a snapshot is safe.
        private bool Apply(Envelope push)
        {
            switch (push.PayloadCase)
            {
                case Envelope.PayloadOneofCase.ResEnterRoomPush:
                    return Upsert(push.ResEnterRoomPush.Player);
                case Envelope.PayloadOneofCase.ResLobbyStatePush:
                    return Upsert(push.ResLobbyStatePush.Player);
                case Envelope.PayloadOneofCase.ResLeaveRoomPush:
                    uint id = push.ResLeaveRoomPush.PlayerId;
                    if (id == MyPlayerId) return false;
                    var players = CurrentRoom.Players;
                    for (int i = 0; i < players.Count; i++)
                        if (players[i].PlayerId == id) { players.RemoveAt(i); return true; }
                    return false;
                default:
                    return false;
            }
        }

        private bool Upsert(PlayerInfo player)
        {
            if (player == null) return false;
            var players = CurrentRoom.Players;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i].PlayerId != player.PlayerId) continue;
                if (players[i].Equals(player)) return false;
                players[i] = player.Clone();
                return true;
            }
            players.Add(player.Clone());
            return true;
        }

        private PlayerInfo FindPlayer(uint playerId)
        {
            foreach (PlayerInfo p in CurrentRoom.Players)
                if (p.PlayerId == playerId) return p;
            return null;
        }

        private void SetRooms(IEnumerable<RoomSummary> list)
        {
            rooms.Clear();
            rooms.AddRange(list);
            try { RoomsChanged?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private void RaiseRoomChanged()
        {
            try { RoomChanged?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private static string CheckReply(Envelope reply, Envelope.PayloadOneofCase expected)
        {
            if (reply == null) return "Server not reachable.";
            if (reply.Error != ErrorCode.ErrorNone) return $"Server error: {reply.Error}.";
            if (reply.PayloadCase != expected) return $"Unexpected reply: {reply.PayloadCase}.";
            return null;
        }

        private static string ValidateName(string value, int maxBytes, string label)
        {
            int bytes = Encoding.UTF8.GetByteCount(value ?? string.Empty);
            if (bytes == 0) return $"{label} is empty.";
            if (bytes > maxBytes) return $"{label} is too long (max {maxBytes} bytes).";
            return null;
        }

        public static string Describe(RoomResult result)
        {
            switch (result)
            {
                case RoomResult.RoomOk: return null;
                case RoomResult.RoomNotFound: return "That lobby no longer exists.";
                case RoomResult.RoomFull: return "That lobby is full.";
                case RoomResult.RoomPlayersFull: return "All player slots are taken.";
                case RoomResult.RoomAlreadyInRoom: return "You are already in a lobby.";
                case RoomResult.RoomNotInRoom: return "You are not in a lobby.";
                case RoomResult.RoomInvalidRoomName: return $"Lobby name must be 1-{MaxRoomNameBytes} bytes.";
                case RoomResult.RoomInvalidDisplayName: return $"Your name must be 1-{MaxDisplayNameBytes} bytes.";
                case RoomResult.RoomInvalidMaxPlayers: return "Invalid player limit.";
                case RoomResult.RoomInvalidCharacter: return "Pick a character first.";
                default: return $"Request failed: {result}.";
            }
        }
    }
}
