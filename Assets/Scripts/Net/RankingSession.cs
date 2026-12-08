using System;
using System.Collections.Generic;
using Fps.Protocol;
using UnityEngine;

namespace Fps.Net
{
    /// <summary>
    /// Ranking requests (task C6, A78). One <c>ReqRanking</c> at a time (the server answers a second one
    /// with a busy error): a fetch asked for while one is in flight does not send again, its callback
    /// simply gets that reply (A96). Not live: the screen fetches on open and on Refresh.
    /// Added by <see cref="RoomSession"/> on the Network object, like <see cref="AuthSession"/>.
    /// </summary>
    [DefaultExecutionOrder(-90)]
    public sealed class RankingSession : MonoBehaviour
    {
        /// <summary>Top-list size the screen asks for (A78: 1-50).</summary>
        public const int PageSize = 50;
        public const string UnavailableText = "Ranking unavailable.";
        public const string BusyText = "Ranking is still loading. Try Refresh in a moment.";

        public static RankingSession Instance { get; private set; }

        /// <summary>One ranking row as the UI shows it.</summary>
        public struct Entry
        {
            public uint Rank;
            public string Nickname;
            public long Score; // Signed: scores may be negative (A75).
            public uint Kills;
            public uint Deaths;
        }

        /// <summary>A fetched page, or an error.</summary>
        public sealed class Page
        {
            public readonly List<Entry> Entries = new List<Entry>();
            public uint TotalPlayers;
            /// <summary>The caller's own row; null when the account has no score yet.</summary>
            public Entry? Self;
            /// <summary>Text to show instead of the list, or null on success.</summary>
            public string Error;
        }

        private NetClient net;
        private AuthSession auth;
        private bool inFlight;
        private readonly List<Action<Page>> waiting = new List<Action<Page>>();

        public bool Busy => inFlight;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            net = GetComponent<NetClient>();
            auth = GetComponent<AuthSession>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Fetches the top list and the caller's own row. The callback always runs once (on the main
        /// thread), with <see cref="Page.Error"/> set on failure.
        /// </summary>
        public void Fetch(Action<Page> onDone)
        {
            if (auth == null || !auth.LoggedIn) { onDone?.Invoke(new Page { Error = "Not logged in." }); return; }
            if (onDone != null) waiting.Add(onDone);
            if (inFlight) return;
            inFlight = true;
            Send(Deliver);
        }

        private void Deliver(Page page)
        {
            inFlight = false;
            var callbacks = waiting.ToArray();
            waiting.Clear();
            foreach (Action<Page> callback in callbacks)
            {
                try { callback(page); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        private void Send(Action<Page> onReply)
        {
            var request = new Envelope { ReqRanking = new ReqRanking { Offset = 0, Limit = PageSize } };
            net.Send(request, reply => onReply(ToPage(reply)));
        }

        /// <summary>
        /// Every failure shows "Ranking unavailable" (A78); the reason goes to the log. RANKING_BUSY can only
        /// follow a request that timed out here but is still running on the server.
        /// ERROR_NOT_AUTHENTICATED also ends the session (<see cref="AuthSession"/>), which closes the screen.
        /// </summary>
        private static Page ToPage(Envelope reply)
        {
            string why = reply == null ? "no reply (server not reachable or timed out)"
                       : reply.Error != ErrorCode.ErrorNone ? $"error {reply.Error}"
                       : reply.PayloadCase != Envelope.PayloadOneofCase.ResRanking ? $"unexpected reply {reply.PayloadCase}"
                       : null;
            if (why != null)
            {
                Debug.LogWarning($"[Ranking] Request failed: {why}.");
                return new Page { Error = UnavailableText };
            }

            ResRanking res = reply.ResRanking;
            if (res.Result != RankingResult.RankingOk)
            {
                Debug.LogWarning($"[Ranking] Server answered {res.Result}.");
                return new Page { Error = res.Result == RankingResult.RankingBusy ? BusyText : UnavailableText };
            }

            var page = new Page { TotalPlayers = res.TotalPlayers };
            foreach (RankingEntry e in res.Entries) page.Entries.Add(ToEntry(e));
            if (res.Self != null) page.Self = ToEntry(res.Self);
            return page;
        }

        private static Entry ToEntry(RankingEntry e) => new Entry
        {
            Rank = e.Rank, Nickname = e.Nickname ?? string.Empty, Score = e.Score, Kills = e.Kills, Deaths = e.Deaths,
        };
    }
}
