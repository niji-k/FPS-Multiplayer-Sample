using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Fps.Protocol;
using Google.Protobuf;
using NetMQ;
using NetMQ.Sockets;
using UnityEngine;

namespace Fps.Net
{
    /// <summary>
    /// Connection to the server (task C2).
    /// DEALER to the server's ROUTER: requests and replies. SUB to the server's PUB: pushes.
    /// NetMQ runs on its own poller thread. Replies and pushes are queued there and
    /// dispatched on Unity's main thread in Update, so all callbacks and events are main-thread.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class NetClient : MonoBehaviour
    {
        public const string GlobalTopic = "R00000000";

        /// <summary>Topic for a room: "R" + room id as 8 lowercase hex digits.</summary>
        public static string RoomTopic(uint roomId) => "R" + roomId.ToString("x8");

        public static NetClient Instance { get; private set; }

        [Header("Server (overridable: -server-host, -server-pub-port, -server-router-port)")]
        [SerializeField] private string host = "127.0.0.1";
        [SerializeField] private int pubPort = 10000;
        [SerializeField] private int routerPort = 10001;

        [Header("Timing (seconds)")]
        [SerializeField] private float requestTimeout = 5f;
        [SerializeField] private float pingInterval = 2f;

        /// <summary>True while the last ping got a reply.</summary>
        public bool IsConnected { get; private set; }
        public string Endpoint => $"{host} (PUB {pubPort}, ROUTER {routerPort})";

        public event Action<bool> ConnectionChanged;
        /// <summary>A push from the PUB socket: topic and envelope.</summary>
        public event Action<string, Envelope> PushReceived;
        /// <summary>
        /// A message on the DEALER with request_id 0: a per-connection push from the ROUTER,
        /// such as ResKickedPush (A71).
        /// </summary>
        public event Action<Envelope> DirectPushReceived;
        /// <summary>A reply carried ERROR_NOT_AUTHENTICATED (A71). Raised before the request's callback.</summary>
        public event Action NotAuthenticated;

        // Owned by the poller thread once it runs. Touch them only through `commands`.
        private NetMQPoller poller;
        private DealerSocket dealer;
        private SubscriberSocket subscriber;
        private NetMQQueue<Action> commands;

        private readonly ConcurrentQueue<Inbound> inbound = new ConcurrentQueue<Inbound>();
        private readonly Dictionary<uint, Pending> pending = new Dictionary<uint, Pending>();
        private readonly List<uint> expired = new List<uint>();
        private uint lastRequestId;
        private float nextPingTime;
        private bool pingInFlight;

        private struct Inbound
        {
            public string Topic;        // null for a DEALER reply
            public Envelope Envelope;   // null when FailedRequestId is set
            public uint FailedRequestId;
        }

        private struct Pending
        {
            public Action<Envelope> Callback;
            public float Deadline;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            transform.SetParent(null);
            DontDestroyOnLoad(gameObject);
            ApplyCommandLine();
            Open();
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Close();
            Instance = null;
        }

        private void OnApplicationQuit() => Close();

        /// <summary>
        /// Sends a request. The callback runs on the main thread with the reply, or with null
        /// when the server is unreachable or does not answer in time.
        /// </summary>
        public void Send(Envelope request, Action<Envelope> onReply)
        {
            if (commands == null)
            {
                onReply?.Invoke(null);
                return;
            }

            if (++lastRequestId == 0) ++lastRequestId; // 0 is reserved for pushes.
            uint id = lastRequestId;
            request.RequestId = id;
            byte[] bytes = request.ToByteArray();
            pending[id] = new Pending { Callback = onReply, Deadline = Time.unscaledTime + requestTimeout };

            commands.Enqueue(() =>
            {
                // DelayAttachOnConnect: with no live connection there is no pipe, so this fails
                // at once instead of queueing a stale request for when the server comes back.
                if (!dealer.TrySendFrame(TimeSpan.Zero, bytes))
                    inbound.Enqueue(new Inbound { FailedRequestId = id });
            });
        }

        /// <summary>
        /// Fire-and-forget send with request_id 0 (A16: only ReqMove, ReqFire, ReqReload). No reply,
        /// no timeout; dropped silently when offline.
        /// </summary>
        public void SendOneWay(Envelope message)
        {
            if (commands == null) return;
            message.RequestId = 0;
            byte[] bytes = message.ToByteArray();
            commands.Enqueue(() => dealer.TrySendFrame(TimeSpan.Zero, bytes));
        }

        public void Subscribe(string topic) => commands?.Enqueue(() => subscriber.Subscribe(topic));
        public void Unsubscribe(string topic) => commands?.Enqueue(() => subscriber.Unsubscribe(topic));

        private void Update()
        {
            while (inbound.TryDequeue(out Inbound item))
            {
                if (item.Envelope == null) Complete(item.FailedRequestId, null);
                else if (item.Topic != null) RaisePush(item.Topic, item.Envelope);
                else if (item.Envelope.RequestId != 0) CompleteReply(item.Envelope);
                else RaiseDirectPush(item.Envelope);
            }

            float now = Time.unscaledTime;
            expired.Clear();
            foreach (var pair in pending)
                if (now >= pair.Value.Deadline) expired.Add(pair.Key);
            foreach (uint id in expired) Complete(id, null);

            if (!pingInFlight && now >= nextPingTime && commands != null)
            {
                pingInFlight = true;
                Send(new Envelope { ReqPing = new ReqPing { ClientTimeMs = NowMs() } }, OnPong);
            }
        }

        private void OnPong(Envelope reply)
        {
            pingInFlight = false;
            nextPingTime = Time.unscaledTime + pingInterval;
            SetConnected(reply != null && reply.PayloadCase == Envelope.PayloadOneofCase.ResPing);
        }

        private void SetConnected(bool value)
        {
            if (IsConnected == value) return;
            IsConnected = value;
            Debug.Log(value ? $"[Net] Connected to {Endpoint}" : $"[Net] Lost connection to {Endpoint}");
            try { ConnectionChanged?.Invoke(value); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private void CompleteReply(Envelope reply)
        {
            if (reply.Error == Fps.Protocol.ErrorCode.ErrorNotAuthenticated)
            {
                try { NotAuthenticated?.Invoke(); }
                catch (Exception e) { Debug.LogException(e); }
            }
            Complete(reply.RequestId, reply);
        }

        private void RaiseDirectPush(Envelope push)
        {
            if (push.PayloadCase == Envelope.PayloadOneofCase.None)
            {
                Debug.LogWarning($"[Net] Reply without request id: error={push.Error}");
                return;
            }
            try { DirectPushReceived?.Invoke(push); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private void Complete(uint requestId, Envelope reply)
        {
            if (!pending.TryGetValue(requestId, out Pending p)) return; // Late reply after timeout.
            pending.Remove(requestId);
            try { p.Callback?.Invoke(reply); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private void RaisePush(string topic, Envelope push)
        {
            try { PushReceived?.Invoke(topic, push); }
            catch (Exception e) { Debug.LogException(e); }
        }

        private void Open()
        {
            // Needed for NetMQ under Unity's Mono runtime (avoids IOCP hangs on Windows).
            AsyncIO.ForceDotNet.Force();

            dealer = new DealerSocket();
            dealer.Options.Linger = TimeSpan.Zero;
            dealer.Options.DelayAttachOnConnect = true;
            subscriber = new SubscriberSocket();
            subscriber.Options.Linger = TimeSpan.Zero;
            commands = new NetMQQueue<Action>();

            dealer.ReceiveReady += (_, e) =>
            {
                List<byte[]> frames = null;
                while (e.Socket.TryReceiveMultipartBytes(TimeSpan.Zero, ref frames, 1))
                    Enqueue(null, frames[frames.Count - 1]); // [Envelope]
            };
            subscriber.ReceiveReady += (_, e) =>
            {
                List<byte[]> frames = null;
                while (e.Socket.TryReceiveMultipartBytes(TimeSpan.Zero, ref frames, 2))
                {
                    if (frames.Count < 2) continue; // Expect [topic][Envelope].
                    Enqueue(System.Text.Encoding.ASCII.GetString(frames[0]), frames[1]);
                }
            };
            commands.ReceiveReady += (_, e) =>
            {
                while (e.Queue.TryDequeue(out Action action, TimeSpan.Zero)) action();
            };

            dealer.Connect($"tcp://{host}:{routerPort}");
            subscriber.Connect($"tcp://{host}:{pubPort}");

            poller = new NetMQPoller { dealer, subscriber, commands };
            poller.RunAsync("NetClient poller");
            Debug.Log($"[Net] Connecting to {Endpoint}");
        }

        // Poller thread.
        private void Enqueue(string topic, byte[] bytes)
        {
            try
            {
                inbound.Enqueue(new Inbound { Topic = topic, Envelope = Envelope.Parser.ParseFrom(bytes) });
            }
            catch (InvalidProtocolBufferException e)
            {
                Debug.LogWarning($"[Net] Dropped a malformed message ({bytes.Length} bytes): {e.Message}");
            }
        }

        /// <summary>
        /// Optional last message sent when the client closes (Play Mode stop or quit), for example
        /// ReqLeaveRoom. Fire-and-forget: there is no reply. Return null to send nothing.
        /// </summary>
        public Func<Envelope> FarewellProvider { get; set; }

        private const int FarewellLingerMs = 250;

        private void Close()
        {
            if (poller == null) return;
            bool farewellSent = false;
            try
            {
                poller.Stop(); // Blocks until the poller thread exits; the main thread may now use the sockets.
                farewellSent = TrySendFarewell();
                poller.Dispose();
                dealer.Dispose();
                subscriber.Dispose();
                commands.Dispose();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                poller = null;
                dealer = null;
                subscriber = null;
                commands = null;
                pending.Clear();
                // Without this the Editor can hang when it reloads the domain or quits.
                // block = true only after a farewell, to flush it; Linger bounds the wait.
                NetMQConfig.Cleanup(farewellSent);
                IsConnected = false;
            }
        }

        private bool TrySendFarewell()
        {
            Envelope farewell = null;
            try { farewell = FarewellProvider?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
            if (farewell == null || !IsConnected) return false;

            if (++lastRequestId == 0) ++lastRequestId;
            farewell.RequestId = lastRequestId;
            dealer.Options.Linger = TimeSpan.FromMilliseconds(FarewellLingerMs);
            return dealer.TrySendFrame(TimeSpan.Zero, farewell.ToByteArray());
        }

        private void ApplyCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                switch (args[i])
                {
                    case "-server-host": host = args[i + 1]; break;
                    case "-server-pub-port": if (int.TryParse(args[i + 1], out int pub)) pubPort = pub; break;
                    case "-server-router-port": if (int.TryParse(args[i + 1], out int router)) routerPort = router; break;
                }
            }
        }

        private static ulong NowMs() => (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}
