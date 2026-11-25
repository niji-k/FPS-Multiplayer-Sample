using System;
using System.Collections.Generic;
using System.Text;
using Fps.Protocol;
using UnityEngine;

namespace Fps.Net
{
    /// <summary>One line of the room chat: a member's message or a local join/leave line.</summary>
    public sealed class ChatEntry
    {
        /// <summary>Room sequence number; 0 for local system lines.</summary>
        public uint Seq;
        public uint PlayerId;
        /// <summary>Sender name for messages; empty for system lines.</summary>
        public string Name;
        public string Text;
        public bool IsSystem => Seq == 0;
    }

    /// <summary>
    /// Room chat state (task C5, schema A3, rules A4) on top of <see cref="RoomSession"/>.
    /// Messages come from <c>ResChatPush</c> (deduplicated by seq); the room's history comes from
    /// <c>ResJoinRoom.recent_chat</c>; join/leave lines are made locally from the room pushes.
    /// Everything is cleared when the client leaves the room.
    /// </summary>
    [RequireComponent(typeof(RoomSession))]
    [DefaultExecutionOrder(-80)]
    public sealed class ChatSession : MonoBehaviour
    {
        public const int MaxTextBytes = 200;
        /// <summary>Oldest entries are dropped beyond this.</summary>
        public const int MaxEntries = 200;

        public static ChatSession Instance { get; private set; }

        public IReadOnlyList<ChatEntry> Entries => entries;
        /// <summary>True while a sent message waits for its reply.</summary>
        public bool Sending { get; private set; }

        public event Action<ChatEntry> EntryAdded;
        /// <summary>All entries were removed (room left or entered).</summary>
        public event Action Cleared;

        private NetClient net;
        private RoomSession room;
        private readonly List<ChatEntry> entries = new List<ChatEntry>();
        private readonly HashSet<uint> seenSeq = new HashSet<uint>();
        // Chat pushes for the room being joined, replayed after the join reply's history.
        private readonly List<ResChatPush> buffered = new List<ResChatPush>();

        private void Awake()
        {
            if (Instance != null && Instance != this) return; // NetClient destroys the duplicate object.
            Instance = this;
            net = GetComponent<NetClient>();
            room = GetComponent<RoomSession>();
        }

        private void Start()
        {
            if (Instance != this) return;
            net.PushReceived += OnPush;
            room.RoomEntered += OnRoomEntered;
            room.RoomLeft += Clear;
            room.MemberJoined += OnMemberJoined;
            room.MemberLeft += OnMemberLeft;
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            net.PushReceived -= OnPush;
            room.RoomEntered -= OnRoomEntered;
            room.RoomLeft -= Clear;
            room.MemberJoined -= OnMemberJoined;
            room.MemberLeft -= OnMemberLeft;
            Instance = null;
        }

        // ---------- Sending ----------

        /// <summary>
        /// Sends a message. The callback gets null on success, or a short notice to show.
        /// The server is the authority on the rules; the checks here only save a round trip.
        /// </summary>
        public void Send(string text, Action<string> onDone)
        {
            text = (text ?? string.Empty).Trim();
            string error = room.CurrentRoom == null ? "You are not in a lobby."
                : Sending ? "Please wait."
                : text.Length == 0 ? null // Nothing to send; not worth a notice.
                : Encoding.UTF8.GetByteCount(text) > MaxTextBytes ? $"Message is too long (max {MaxTextBytes} bytes)."
                : null;
            if (error != null || text.Length == 0) { onDone?.Invoke(error); return; }

            Sending = true;
            uint roomId = room.CurrentRoom.RoomId;
            net.Send(new Envelope { ReqChat = new ReqChat { Text = text } }, reply =>
            {
                Sending = false;
                string err;
                if (reply == null) err = "Server not reachable.";
                else if (reply.Error != ErrorCode.ErrorNone) err = $"Server error: {reply.Error}.";
                else if (reply.PayloadCase != Envelope.PayloadOneofCase.ResChat) err = $"Unexpected reply: {reply.PayloadCase}.";
                else
                {
                    ResChat res = reply.ResChat;
                    err = Describe(res.Result);
                    // Fallback in case the push was missed; dedup by seq makes this harmless.
                    if (res.Result == ChatResult.ChatOk && res.Message != null
                        && room.CurrentRoom != null && room.CurrentRoom.RoomId == roomId)
                        AddMessage(res.Message);
                    // The server no longer has this client in a room (A6): back to the lobby list.
                    if (res.Result == ChatResult.ChatNotInRoom)
                        room.DropFromRoom("You are no longer in that lobby.");
                }
                onDone?.Invoke(err);
            });
        }

        public static string Describe(ChatResult result)
        {
            switch (result)
            {
                case ChatResult.ChatOk: return null;
                case ChatResult.ChatNotInRoom: return "You are not in a lobby.";
                case ChatResult.ChatEmpty: return "Message is empty.";
                case ChatResult.ChatTooLong: return $"Message is too long (max {MaxTextBytes} bytes).";
                case ChatResult.ChatRateLimited: return "You are sending too fast. Wait a moment.";
                default: return $"Chat failed: {result}.";
            }
        }

        /// <summary>Replaces control characters (below 0x20, and 0x7F) with spaces, like the server (A4).</summary>
        public static string ReplaceControlChars(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            char[] chars = null;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] >= 0x20 && text[i] != 0x7F) continue;
                chars ??= text.ToCharArray();
                chars[i] = ' ';
            }
            return chars == null ? text : new string(chars);
        }

        /// <summary>Longest prefix of <paramref name="text"/> within <paramref name="maxBytes"/> UTF-8 bytes.</summary>
        public static string ClampUtf8(string text, int maxBytes)
        {
            if (string.IsNullOrEmpty(text) || Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
            int bytes = 0, i = 0;
            while (i < text.Length)
            {
                int len = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                int size = Encoding.UTF8.GetByteCount(text.ToCharArray(), i, len);
                if (bytes + size > maxBytes) break;
                bytes += size;
                i += len;
            }
            return text.Substring(0, i);
        }

        // ---------- Receiving ----------

        private void OnPush(string topic, Envelope push)
        {
            if (push.PayloadCase != Envelope.PayloadOneofCase.ResChatPush) return;
            ResChatPush chat = push.ResChatPush;
            if (room.CurrentRoom != null && room.CurrentRoom.RoomId == chat.RoomId)
                AddMessage(chat.Message);
            else if (room.CurrentRoom == null && room.JoiningRoomId != 0 && room.JoiningRoomId == chat.RoomId)
                buffered.Add(chat);
        }

        private void OnRoomEntered(RoomInfo info, IReadOnlyList<ChatMessage> history)
        {
            Clear();
            foreach (ChatMessage m in history) AddMessage(m);
            foreach (ResChatPush p in buffered)
                if (p.RoomId == info.RoomId) AddMessage(p.Message);
            buffered.Clear();
        }

        private void OnMemberJoined(PlayerInfo p) => AddSystem($"{p.DisplayName} joined.");

        private void OnMemberLeft(PlayerInfo p) => AddSystem($"{p.DisplayName} left.");

        private void AddMessage(ChatMessage m)
        {
            if (m == null || m.Seq == 0 || !seenSeq.Add(m.Seq)) return;
            Add(new ChatEntry { Seq = m.Seq, PlayerId = m.PlayerId, Name = m.DisplayName, Text = m.Text });
        }

        private void AddSystem(string text) => Add(new ChatEntry { Name = string.Empty, Text = text });

        private void Add(ChatEntry entry)
        {
            entries.Add(entry);
            if (entries.Count > MaxEntries) entries.RemoveAt(0); // seenSeq keeps the seq, so it is not re-added.
            try { EntryAdded?.Invoke(entry); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private void Clear()
        {
            buffered.Clear();
            if (entries.Count == 0 && seenSeq.Count == 0) return;
            entries.Clear();
            seenSeq.Clear();
            Sending = false;
            try { Cleared?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }
}
