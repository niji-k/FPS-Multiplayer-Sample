using System;
using Fps.Protocol;
using UnityEngine;

namespace Fps.Net
{
    /// <summary>
    /// Match and gameplay protocol state for the current room (P5, P6; tasks C8–C10).
    /// Follows <see cref="RoomSession"/>: takes the match state and game config from the join reply,
    /// then the room topic's match and gameplay pushes. Sends ReqMove/ReqFire/ReqReload one-way.
    /// All events are raised on the main thread. Added at runtime by <c>Fps.Game.GameBootstrap</c>.
    /// </summary>
    public sealed class GameSession : MonoBehaviour
    {
        public static GameSession Instance { get; private set; }

        public uint RoomId => room != null && room.CurrentRoom != null ? room.CurrentRoom.RoomId : 0;
        public uint MyPlayerId => room != null ? room.MyPlayerId : 0;
        public bool InRoom => RoomId != 0;

        /// <summary>Latest match state, or null when not in a room.</summary>
        public MatchState Match { get; private set; }
        public MatchPhase Phase => Match != null ? Match.Phase : MatchPhase.PhaseUnspecified;
        public GameConfig Config { get; private set; }

        /// <summary>Seconds left in the current phase, counted down locally from the last state.</summary>
        public float RemainingSeconds =>
            Match == null ? 0f : Mathf.Max(0f, Match.RemainingMs / 1000f - (Time.unscaledTime - matchReceivedAt));

        public event Action Entered;
        public event Action Left;
        /// <summary>The match state changed (also raised once on entering a room).</summary>
        public event Action MatchChanged;
        public event Action<PlayerState> Spawned;
        public event Action<ResSnapshotPush> Snapshot;
        public event Action<ResBulletPush> BulletFired;
        public event Action<ResHitPush> Hit;
        public event Action<ResDeathPush> Died;

        private NetClient net;
        private RoomSession room;
        private float matchReceivedAt;
        // A match push for the room being joined, kept until the join reply arrives.
        private MatchState joiningMatch;
        private uint joiningMatchRoom;
        private float joiningMatchAt;
        private uint moveSeq;
        private uint shotSeq;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            net = GetComponent<NetClient>();
            room = GetComponent<RoomSession>();
        }

        private void Start()
        {
            if (Instance != this) return;
            net.PushReceived += OnPush;
            room.RoomEntered += OnRoomEntered;
            room.RoomLeft += OnRoomLeft;
            // Joined before this component started (not expected; the bootstrap runs on scene load).
            if (room.CurrentRoom != null) OnRoomEntered(room.CurrentRoom, null);
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            if (net != null) net.PushReceived -= OnPush;
            if (room != null)
            {
                room.RoomEntered -= OnRoomEntered;
                room.RoomLeft -= OnRoomLeft;
            }
            Instance = null;
        }

        // ---------- Requests (fire-and-forget, A16) ----------

        public void SendMove(Vector3 feet, float yaw, float pitch, Vector3 velocity)
        {
            if (!InRoom) return;
            net.SendOneWay(new Envelope
            {
                ReqMove = new ReqMove { Position = ToVec(feet), Yaw = yaw, Pitch = pitch, Velocity = ToVec(velocity), Seq = ++moveSeq }
            });
        }

        public void SendFire(Vector3 origin, Vector3 direction)
        {
            if (!InRoom) return;
            net.SendOneWay(new Envelope
            {
                ReqFire = new ReqFire { Origin = ToVec(origin), Direction = ToVec(direction.normalized), ShotSeq = ++shotSeq }
            });
        }

        public void SendReload()
        {
            if (!InRoom) return;
            net.SendOneWay(new Envelope { ReqReload = new ReqReload() });
        }

        /// <summary>Manual respawn while dead (U7); the server answers with ResSpawnPush or ignores it.</summary>
        public void SendRespawn()
        {
            if (!InRoom) return;
            net.SendOneWay(new Envelope { ReqRespawn = new ReqRespawn() });
        }

        // ---------- Room lifecycle ----------

        private void OnRoomEntered(RoomInfo info, System.Collections.Generic.IReadOnlyList<ChatMessage> _)
        {
            Config = room.JoinGameConfig ?? new GameConfig();
            CharacterCatalog.Apply(Config);
            Match = room.JoinMatch ?? new MatchState { Phase = MatchPhase.PhaseStarting };
            matchReceivedAt = Time.unscaledTime;
            // A push that arrived while joining wins if it is newer (see IsNewer).
            if (joiningMatch != null && joiningMatchRoom == info.RoomId && IsNewer(joiningMatch, Match))
            {
                Match = joiningMatch;
                matchReceivedAt = joiningMatchAt;
            }
            joiningMatch = null;
            Raise(Entered);
            Raise(MatchChanged);
        }

        private void OnRoomLeft()
        {
            Match = null;
            joiningMatch = null;
            Raise(Left);
        }

        /// <summary>
        /// Is <paramref name="a"/> newer than <paramref name="b"/> (U8, A42)? 1) The server's timestamp:
        /// the larger <c>sent_at_ms</c> is newer; 0 means unknown (an older server), so this step is
        /// skipped unless both are set and differ. 2) Phase order: the reply and a push received while
        /// joining are at most one phase apart, so the one whose phase follows the other's in the loop
        /// (STARTING → ONGOING → FINISHED → STARTING) is newer. 3) Same phase: less time left is newer.
        /// </summary>
        private static bool IsNewer(MatchState a, MatchState b)
        {
            if (a.SentAtMs > 0 && b.SentAtMs > 0 && a.SentAtMs != b.SentAtMs) return a.SentAtMs > b.SentAtMs;
            if (a.Phase == b.Phase) return a.RemainingMs < b.RemainingMs;
            return a.Phase == NextPhase(b.Phase);
        }

        private static MatchPhase NextPhase(MatchPhase phase)
        {
            switch (phase)
            {
                case MatchPhase.PhaseStarting: return MatchPhase.PhaseOngoing;
                case MatchPhase.PhaseOngoing: return MatchPhase.PhaseFinished;
                default: return MatchPhase.PhaseStarting;
            }
        }

        // ---------- Pushes ----------

        private void OnPush(string topic, Envelope push)
        {
            switch (push.PayloadCase)
            {
                case Envelope.PayloadOneofCase.ResMatchStatePush:
                {
                    var p = push.ResMatchStatePush;
                    if (p.State == null) return;
                    if (!InRoom)
                    {
                        if (p.RoomId == room.JoiningRoomId && p.RoomId != 0)
                        {
                            joiningMatch = p.State;
                            joiningMatchRoom = p.RoomId;
                            joiningMatchAt = Time.unscaledTime;
                        }
                        return;
                    }
                    if (p.RoomId != RoomId) return;
                    Match = p.State;
                    matchReceivedAt = Time.unscaledTime;
                    Raise(MatchChanged);
                    return;
                }
                case Envelope.PayloadOneofCase.ResSnapshotPush:
                    if (push.ResSnapshotPush.RoomId == RoomId && InRoom) Raise(Snapshot, push.ResSnapshotPush);
                    return;
                case Envelope.PayloadOneofCase.ResSpawnPush:
                    if (push.ResSpawnPush.RoomId == RoomId && InRoom && push.ResSpawnPush.Player != null)
                        Raise(Spawned, push.ResSpawnPush.Player);
                    return;
                case Envelope.PayloadOneofCase.ResBulletPush:
                    if (push.ResBulletPush.RoomId == RoomId && InRoom) Raise(BulletFired, push.ResBulletPush);
                    return;
                case Envelope.PayloadOneofCase.ResHitPush:
                    if (push.ResHitPush.RoomId == RoomId && InRoom) Raise(Hit, push.ResHitPush);
                    return;
                case Envelope.PayloadOneofCase.ResDeathPush:
                    if (push.ResDeathPush.RoomId == RoomId && InRoom) Raise(Died, push.ResDeathPush);
                    return;
            }
        }

        // ---------- Helpers ----------

        public static Vec3 ToVec(Vector3 v) => new Vec3 { X = v.x, Y = v.y, Z = v.z };
        public static Vector3 ToVector(Vec3 v) => v == null ? Vector3.zero : new Vector3(v.X, v.Y, v.Z);

        private static void Raise(Action handler)
        {
            try { handler?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private static void Raise<T>(Action<T> handler, T arg)
        {
            try { handler?.Invoke(arg); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }
}
