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
    /// Drops back to the lobby list when the server no longer has this client in its room (A6).
    /// Identity is the logged-in account (C13, A71): the server fills in the nickname; no name is sent.
    /// All callbacks take an error message: null means success.
    /// </summary>
    [RequireComponent(typeof(NetClient))]
    [DefaultExecutionOrder(-90)]
    public sealed class RoomSession : MonoBehaviour
    {
        public const int MaxRoomNameBytes = 32;

        public static RoomSession Instance { get; private set; }

        public IReadOnlyList<RoomSummary> Rooms => rooms;
        /// <summary>The room this client is in, or null. Players are kept in join order.</summary>
        public RoomInfo CurrentRoom { get; private set; }
        public uint MyPlayerId { get; private set; }
        /// <summary>True while a create, join or leave request is in flight.</summary>
        public bool Busy { get; private set; }

        public event Action RoomsChanged;
        /// <summary>Entered, left, or a member changed.</summary>
        public event Action RoomChanged;
        /// <summary>
        /// Entered a room (create or join). The list is the room's recent chat, oldest first
        /// (empty after a create). Raised before <see cref="RoomChanged"/>.
        /// </summary>
        public event Action<RoomInfo, IReadOnlyList<ChatMessage>> RoomEntered;
        /// <summary>Left the current room: by request, or dropped by the server.</summary>
        public event Action RoomLeft;
        /// <summary>Another member entered the current room.</summary>
        public event Action<PlayerInfo> MemberJoined;
        /// <summary>Another member left the current room (the info is from before removal).</summary>
        public event Action<PlayerInfo> MemberLeft;

        /// <summary>Room this client is joining right now (0 when none): pushes for it are buffered.</summary>
        public uint JoiningRoomId => joiningRoomId;

        /// <summary>Match state from the create/join reply (A16). Set before RoomEntered is raised.</summary>
        public MatchState JoinMatch { get; private set; }
        /// <summary>Game config from the create/join reply (A16). Set before RoomEntered is raised.</summary>
        public GameConfig JoinGameConfig { get; private set; }

        private NetClient net;
        private AuthSession auth;
        private readonly List<RoomSummary> rooms = new List<RoomSummary>();

        // Join in flight: pushes for this room arrive on the SUB socket before the reply may,
        // so they are buffered and replayed on top of the reply's snapshot.
        private uint joiningRoomId;
        private readonly List<Envelope> bufferedPushes = new List<Envelope>();
        // A leave request is in flight: the server's leave push about this client is expected.
        private bool leaving;
        // Why the server dropped this client from its room; shown once by the lobby screen.
        private string pendingNotice;

        public PlayerInfo Me => CurrentRoom == null ? null : FindPlayer(MyPlayerId);

        private void Awake()
        {
            if (Instance != null && Instance != this) return; // NetClient destroys the duplicate object.
            Instance = this;
            net = GetComponent<NetClient>();
            // MainMenu.unity is not edited for this (A44), so the auth component is added here (A61).
            auth = GetComponent<AuthSession>();
            if (auth == null) auth = gameObject.AddComponent<AuthSession>();
            // C6: ranking requests, added the same way (after AuthSession, which it reads in Awake).
            if (GetComponent<RankingSession>() == null) gameObject.AddComponent<RankingSession>();
        }

        private void Start()
        {
            if (Instance != this) return;
            net.PushReceived += OnPush;
            net.ConnectionChanged += OnConnectionChanged;
            auth.LoggedInChanged += OnLoggedInChanged;
            net.Subscribe(NetClient.GlobalTopic);
            // Log out (which leaves the room, A70) when Play Mode stops or the app quits; otherwise the
            // server keeps this account online and in the room until it detects the disconnect (S9).
            net.FarewellProvider = () => auth.Farewell()
                ?? (CurrentRoom != null || joiningRoomId != 0 ? new Envelope { ReqLeaveRoom = new ReqLeaveRoom() } : null);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            net.PushReceived -= OnPush;
            net.ConnectionChanged -= OnConnectionChanged;
            if (auth != null) auth.LoggedInChanged -= OnLoggedInChanged;
            Instance = null;
        }

        private bool LoggedIn => auth != null && auth.LoggedIn;

        private void OnConnectionChanged(bool connected)
        {
            if (connected && LoggedIn) RefreshRooms();
        }

        private void OnLoggedInChanged()
        {
            if (LoggedIn) RefreshRooms();
        }

        // ---------- Requests ----------

        public void RefreshRooms(Action<string> onDone = null)
        {
            // Every request but ping/register/login needs a login (A71).
            if (!LoggedIn) { onDone?.Invoke("Not logged in."); return; }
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
            string error = ValidateName(roomName, MaxRoomNameBytes, "Lobby name");
            if (error != null || !TryBeginBusy(out error)) { onDone?.Invoke(error); return; }

            var request = new Envelope
            {
                ReqCreateRoom = new ReqCreateRoom { RoomName = roomName }
            };
            SendWithLeaveRetry(request, Envelope.PayloadOneofCase.ResCreateRoom, reply =>
            {
                var res = reply.ResCreateRoom;
                // Room id is unknown until now, so subscribe after the reply (see P3 notes).
                net.Subscribe(NetClient.RoomTopic(res.Room.RoomId));
                EnterRoom(res.Room, res.YourPlayerId, null, res.Match, res.Game);
            }, onDone);
        }

        public void JoinRoom(uint roomId, Action<string> onDone)
        {
            if (!TryBeginBusy(out string error)) { onDone?.Invoke(error); return; }

            // Subscribe first, so pushes sent while the join is processed are not lost.
            joiningRoomId = roomId;
            bufferedPushes.Clear();
            net.Subscribe(NetClient.RoomTopic(roomId));

            var request = new Envelope
            {
                ReqJoinRoom = new ReqJoinRoom { RoomId = roomId }
            };
            SendWithLeaveRetry(request, Envelope.PayloadOneofCase.ResJoinRoom, reply =>
            {
                var res = reply.ResJoinRoom;
                EnterRoom(res.Room, res.YourPlayerId, res.RecentChat, res.Match, res.Game);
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
            leaving = true;
            net.Send(new Envelope { ReqLeaveRoom = new ReqLeaveRoom() }, reply =>
            {
                Busy = false;
                leaving = false;
                string err = CheckReply(reply, Envelope.PayloadOneofCase.ResLeaveRoom);
                if (err == null && reply.ResLeaveRoom.Result != RoomResult.RoomOk
                    && reply.ResLeaveRoom.Result != RoomResult.RoomNotInRoom)
                    err = Describe(reply.ResLeaveRoom.Result);
                // Dropped by the server while the request was in flight: already cleared.
                if (CurrentRoom != null && CurrentRoom.RoomId == roomId) ClearRoom();
                onDone?.Invoke(err);
            });
        }

        /// <summary>
        /// The server no longer has this client in its room (decision A6: timed out, or a reply
        /// said "not in room"). Clears the room locally and leaves a notice for the lobby screen.
        /// </summary>
        public void DropFromRoom(string notice)
        {
            if (CurrentRoom == null) return;
            pendingNotice = notice;
            ClearRoom();
        }

        /// <summary>Returns and clears the notice left by <see cref="DropFromRoom"/>.</summary>
        public string TakeNotice()
        {
            string notice = pendingNotice;
            pendingNotice = null;
            return notice;
        }

        /// <summary>
        /// The session ended (logout, kick, lost connection; C13): forget the room and any join in
        /// flight without a request. The server has already removed this client from its room.
        /// </summary>
        public void ResetLocal()
        {
            if (joiningRoomId != 0 && (CurrentRoom == null || CurrentRoom.RoomId != joiningRoomId))
                net.Unsubscribe(NetClient.RoomTopic(joiningRoomId));
            joiningRoomId = 0;
            bufferedPushes.Clear();
            leaving = false;
            pendingNotice = null;
            if (CurrentRoom != null) ClearRoom();
        }

        private void ClearRoom()
        {
            net.Unsubscribe(NetClient.RoomTopic(CurrentRoom.RoomId));
            CurrentRoom = null;
            MyPlayerId = 0;
            Raise(RoomLeft);
            RaiseRoomChanged();
            RefreshRooms();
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
                    if (res.Result == RoomResult.RoomNotInRoom)
                    {
                        DropFromRoom("You are no longer in that lobby.");
                        err = null;
                    }
                    else
                    {
                        if (res.Result != RoomResult.RoomOk) err = Describe(res.Result);
                        RaiseRoomChanged();
                    }
                }
                onDone?.Invoke(err);
            });
        }

        // ---------- Helpers ----------

        private bool TryBeginBusy(out string error)
        {
            error = Busy ? "Please wait for the previous request."
                  : !net.IsConnected ? "Server not reachable."
                  : !LoggedIn ? "Not logged in."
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

        private void EnterRoom(RoomInfo room, uint myPlayerId, IReadOnlyList<ChatMessage> recentChat,
            MatchState match, GameConfig game)
        {
            if (!LoggedIn)
            {
                // The session ended while the create/join was in flight; the server dropped us already.
                net.Unsubscribe(NetClient.RoomTopic(room.RoomId));
                joiningRoomId = 0;
                bufferedPushes.Clear();
                return;
            }
            CurrentRoom = room.Clone();
            MyPlayerId = myPlayerId;
            JoinMatch = match?.Clone();
            JoinGameConfig = game?.Clone();
            pendingNotice = null;
            try { RoomEntered?.Invoke(CurrentRoom, recentChat ?? (IReadOnlyList<ChatMessage>)Array.Empty<ChatMessage>()); }
            catch (Exception e) { Debug.LogException(e); }
            // Replay pushes that arrived during the join. Skip leave pushes about this client: they
            // come from the leave-and-retry in SendWithLeaveRetry (same player id, same room).
            foreach (Envelope push in bufferedPushes)
                if (push.PayloadCase != Envelope.PayloadOneofCase.ResLeaveRoomPush
                    || push.ResLeaveRoomPush.PlayerId != myPlayerId)
                    Apply(push);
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
                    // Apply may drop this client (a leave push about itself); RoomChanged was raised then.
                    else if (CurrentRoom != null && CurrentRoom.RoomId == roomId && Apply(push)
                             && CurrentRoom != null)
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
                    if (id == MyPlayerId)
                    {
                        // Our own leave request causes this push too; only an unrequested one is a drop.
                        if (!leaving) DropFromRoom("You were removed from the lobby (connection timed out).");
                        return false;
                    }
                    var players = CurrentRoom.Players;
                    for (int i = 0; i < players.Count; i++)
                    {
                        if (players[i].PlayerId != id) continue;
                        PlayerInfo left = players[i];
                        players.RemoveAt(i);
                        try { MemberLeft?.Invoke(left); }
                        catch (Exception e) { Debug.LogException(e); }
                        return true;
                    }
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
            if (player.PlayerId != MyPlayerId)
            {
                try { MemberJoined?.Invoke(player); }
                catch (Exception e) { Debug.LogException(e); }
            }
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

        private static void Raise(Action handler)
        {
            try { handler?.Invoke(); }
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
                case RoomResult.RoomInvalidDisplayName: return "Your nickname is not valid.";
                case RoomResult.RoomInvalidMaxPlayers: return "Invalid player limit.";
                case RoomResult.RoomInvalidCharacter: return "Pick a character first.";
                default: return $"Request failed: {result}.";
            }
        }
    }
}
