using System;
using System.Text;
using Fps.Protocol;
using UnityEngine;

namespace Fps.Net
{
    /// <summary>
    /// Login state of this connection (task C13; D2, D19, A70–A72). Register, login (with the D19 kick
    /// confirm), logout. Ends the session locally on a kick push, a lost connection or
    /// ERROR_NOT_AUTHENTICATED, and raises <see cref="LoggedOut"/> with a notice for the login screen.
    /// The login ID is only kept for the requests themselves; the UI shows <see cref="Nickname"/>.
    /// Added by <see cref="RoomSession"/> on the Network object.
    /// </summary>
    [DefaultExecutionOrder(-95)]
    public sealed class AuthSession : MonoBehaviour
    {
        // A72 limits (the server is authoritative; these give early, clear messages).
        public const int MinIdLength = 4;
        public const int MaxIdLength = 16;
        // D23: passwords are printable ASCII (0x20-0x7E), so characters and bytes are the same.
        public const int MinPasswordLength = 8;
        public const int MaxPasswordLength = 64;
        public const int MaxNicknameBytes = 16;

        public const string KickedNotice = "You were logged out: your account logged in somewhere else.";
        public const string ConnectionLostNotice = "Connection to the server was lost. Please log in again.";
        public const string SessionEndedNotice = "Your session has ended. Please log in again.";
        public const string LoggedOutNotice = "You logged out.";
        /// <summary>D23 wording for the client-side check and AUTH_INVALID_PASSWORD.</summary>
        public const string PasswordRuleMessage = "Password must be 8-64 characters: English letters, numbers and symbols only.";
        /// <summary>D23: shown when the password field refuses a typed character.</summary>
        public const string PasswordCharMessage = "English letters, numbers and symbols only.";

        // The provisional typed name from before C13; removed from PlayerPrefs on start.
        private const string OldDisplayNameKey = "fps.displayName";

        public static AuthSession Instance { get; private set; }

        public bool LoggedIn { get; private set; }
        /// <summary>The logged-in account's nickname (from ResLogin), or null.</summary>
        public string Nickname { get; private set; }
        /// <summary>True while a register, login or logout request is in flight.</summary>
        public bool Busy { get; private set; }

        public event Action LoggedInChanged;
        /// <summary>The session ended (logout, kick, lost connection, not authenticated). The text is the notice.</summary>
        public event Action<string> LoggedOut;

        private NetClient net;

        /// <summary>Outcome of a login or register attempt.</summary>
        public struct Outcome
        {
            /// <summary>The server's result; meaningful only when <see cref="Error"/> is null.</summary>
            public AuthResult Result;
            /// <summary>Text to show, or null on success.</summary>
            public string Error;
            public bool Ok => Error == null;
            /// <summary>D19: the account is online elsewhere; ask, then call Login again with kick = true.</summary>
            public bool NeedsKickConfirm => Error != null && Result == AuthResult.AuthAlreadyOnline;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            net = GetComponent<NetClient>();
            PlayerPrefs.DeleteKey(OldDisplayNameKey);
        }

        private void Start()
        {
            if (Instance != this) return;
            net.DirectPushReceived += OnDirectPush;
            net.NotAuthenticated += OnNotAuthenticated;
            net.ConnectionChanged += OnConnectionChanged;
        }

        /// <summary>
        /// A67: a frame gap this long (debugger, Editor pause, a frozen window) may outlast the server's
        /// idle timeout (S9, 10 s), which logs the connection out without telling it. Pings work without
        /// login, so they cannot show it; one authenticated request does (ERROR_NOT_AUTHENTICATED).
        /// </summary>
        private const float StallCheckSeconds = 5f;
        private float lastFrameRealtime = -1f;

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            bool stalled = lastFrameRealtime >= 0f && now - lastFrameRealtime >= StallCheckSeconds;
            lastFrameRealtime = now;
            if (!stalled || !LoggedIn || !net.IsConnected) return;
            Debug.Log("[Auth] Long stall; checking the session is still logged in.");
            net.Send(new Envelope { ReqRoomList = new ReqRoomList() }, null); // NotAuthenticated ends the session.
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            if (net != null)
            {
                net.DirectPushReceived -= OnDirectPush;
                net.NotAuthenticated -= OnNotAuthenticated;
                net.ConnectionChanged -= OnConnectionChanged;
            }
            Instance = null;
        }

        // ---------- Requests ----------

        /// <summary>
        /// Logs in. With <paramref name="kickExisting"/> the server removes this account's other session (D19).
        /// If this connection is still logged in on the server (A63), logs out once and retries.
        /// </summary>
        public void Login(string loginId, string password, bool kickExisting, Action<Outcome> onDone)
        {
            loginId = NormalizeId(loginId);
            string error = ValidateId(loginId) ?? ValidatePassword(password);
            if (error == null && LoggedIn) error = "You are already logged in.";
            if (error != null || !TryBeginBusy(out error)) { onDone?.Invoke(Fail(error)); return; }
            SendLogin(loginId, password, kickExisting, false, onDone);
        }

        private void SendLogin(string loginId, string password, bool kickExisting, bool retried, Action<Outcome> onDone)
        {
            var request = new Envelope
            {
                ReqLogin = new ReqLogin { LoginId = loginId, Password = password, KickExisting = kickExisting }
            };
            net.Send(request, reply =>
            {
                string err = CheckReply(reply, Envelope.PayloadOneofCase.ResLogin);
                if (err != null) { Busy = false; onDone?.Invoke(Fail(err)); return; }

                ResLogin res = reply.ResLogin;
                if (res.Result == AuthResult.AuthAlreadyLoggedIn && !retried)
                {
                    // The server still has this connection logged in (we dropped it locally, e.g. after
                    // a lost connection that came back). Log out there, then try again once.
                    net.Send(new Envelope { ReqLogout = new ReqLogout() },
                        _ => SendLogin(loginId, password, kickExisting, true, onDone));
                    return;
                }

                Busy = false;
                if (res.Result != AuthResult.AuthOk)
                {
                    onDone?.Invoke(new Outcome { Result = res.Result, Error = Describe(res.Result) });
                    return;
                }
                LoggedIn = true;
                Nickname = res.Nickname;
                Debug.Log($"[Auth] Logged in as {Nickname}");
                Raise(LoggedInChanged);
                onDone?.Invoke(new Outcome { Result = AuthResult.AuthOk });
            });
        }

        /// <summary>Registers an account. Does not log in (A70); the caller logs in on success.</summary>
        public void Register(string loginId, string password, string nickname, Action<Outcome> onDone)
        {
            loginId = NormalizeId(loginId);
            nickname = SanitizeNickname(nickname);
            string error = ValidateId(loginId) ?? ValidatePassword(password) ?? ValidateNickname(nickname);
            if (error == null && LoggedIn) error = "Log out first.";
            if (error != null || !TryBeginBusy(out error)) { onDone?.Invoke(Fail(error)); return; }

            var request = new Envelope
            {
                ReqRegister = new ReqRegister { LoginId = loginId, Password = password, Nickname = nickname }
            };
            net.Send(request, reply =>
            {
                Busy = false;
                string err = CheckReply(reply, Envelope.PayloadOneofCase.ResRegister);
                if (err != null) { onDone?.Invoke(Fail(err)); return; }
                AuthResult result = reply.ResRegister.Result;
                onDone?.Invoke(new Outcome { Result = result, Error = result == AuthResult.AuthOk ? null : Describe(result) });
            });
        }

        /// <summary>
        /// Logs out (the server leaves the room first, A70). The session ends locally when the reply
        /// arrives or the request fails, so the player always gets back to the login screen.
        /// </summary>
        public void Logout()
        {
            if (!LoggedIn || Busy) return;
            Busy = true;
            net.Send(new Envelope { ReqLogout = new ReqLogout() }, _ =>
            {
                Busy = false;
                EndSession(LoggedOutNotice);
            });
        }

        /// <summary>Farewell for <see cref="NetClient.FarewellProvider"/>: frees the account at once on quit.</summary>
        public Envelope Farewell() => LoggedIn ? new Envelope { ReqLogout = new ReqLogout() } : null;

        // ---------- Session end ----------

        private void OnDirectPush(Envelope push)
        {
            if (push.PayloadCase != Envelope.PayloadOneofCase.ResKickedPush) return;
            Debug.Log("[Auth] Kicked: the account logged in elsewhere.");
            EndSession(KickedNotice);
        }

        private void OnNotAuthenticated() => EndSession(SessionEndedNotice);

        private void OnConnectionChanged(bool connected)
        {
            if (!connected) EndSession(ConnectionLostNotice);
        }

        /// <summary>Ends the session locally: clears the room (no request; the server already left it) and notifies.</summary>
        private void EndSession(string notice)
        {
            if (!LoggedIn) return;
            LoggedIn = false;
            Nickname = null;
            RoomSession.Instance?.ResetLocal();
            Raise(LoggedInChanged);
            try { LoggedOut?.Invoke(notice); }
            catch (Exception e) { Debug.LogException(e); }
        }

        // ---------- Validation (A72) ----------

        /// <summary>IDs are case-insensitive: the server lowercases them first (A72).</summary>
        public static string NormalizeId(string id) => (id ?? string.Empty).Trim().ToLowerInvariant();

        public static bool IsIdChar(char c) => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';

        public static string ValidateId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "Enter your ID.";
            foreach (char c in id)
                if (!IsIdChar(c)) return "ID may use only a-z, 0-9 and _.";
            if (id.Length < MinIdLength || id.Length > MaxIdLength)
                return $"ID must be {MinIdLength}-{MaxIdLength} characters.";
            return null;
        }

        /// <summary>D23: printable ASCII, space included.</summary>
        public static bool IsPasswordChar(char c) => c >= '\x20' && c <= '\x7E';

        public static string ValidatePassword(string password)
        {
            if (string.IsNullOrEmpty(password)) return "Enter your password.";
            if (password.Length < MinPasswordLength || password.Length > MaxPasswordLength) return PasswordRuleMessage;
            foreach (char c in password)
                if (!IsPasswordChar(c)) return PasswordRuleMessage;
            return null;
        }

        /// <summary>Same as the server's chat sanitizing: control characters become spaces, then trim.</summary>
        public static string SanitizeNickname(string nickname)
        {
            var sb = new StringBuilder(nickname ?? string.Empty);
            for (int i = 0; i < sb.Length; i++)
                if (char.IsControl(sb[i])) sb[i] = ' ';
            return sb.ToString().Trim();
        }

        public static string ValidateNickname(string nickname)
        {
            int bytes = Encoding.UTF8.GetByteCount(nickname ?? string.Empty);
            if (bytes == 0) return "Enter a nickname.";
            if (bytes > MaxNicknameBytes) return $"Nickname is too long (max {MaxNicknameBytes} bytes; Korean letters use 3).";
            return null;
        }

        public static string Describe(AuthResult result)
        {
            switch (result)
            {
                case AuthResult.AuthOk: return null;
                case AuthResult.AuthBadCredentials: return "Wrong ID or password.";
                case AuthResult.AuthIdTaken: return "That ID is already taken.";
                case AuthResult.AuthNicknameTaken: return "That nickname is already taken.";
                case AuthResult.AuthInvalidId: return $"ID must be {MinIdLength}-{MaxIdLength} characters: a-z, 0-9 and _.";
                case AuthResult.AuthInvalidPassword: return PasswordRuleMessage;
                case AuthResult.AuthInvalidNickname: return $"Nickname must be 1-{MaxNicknameBytes} bytes.";
                case AuthResult.AuthAlreadyOnline: return "This account is already online.";
                case AuthResult.AuthAlreadyLoggedIn: return "You are already logged in.";
                case AuthResult.AuthUnavailable: return "Login is unavailable right now. Try again later.";
                default: return $"Login failed: {result}.";
            }
        }

        // ---------- Helpers ----------

        private bool TryBeginBusy(out string error)
        {
            error = Busy ? "Please wait..."
                  : !net.IsConnected ? "Server not reachable."
                  : null;
            if (error != null) return false;
            Busy = true;
            return true;
        }

        private static Outcome Fail(string error) => new Outcome { Result = AuthResult.AuthOk, Error = error };

        private static string CheckReply(Envelope reply, Envelope.PayloadOneofCase expected)
        {
            if (reply == null) return "Server not reachable.";
            if (reply.Error != ErrorCode.ErrorNone) return $"Server error: {reply.Error}.";
            if (reply.PayloadCase != expected) return $"Unexpected reply: {reply.PayloadCase}.";
            return null;
        }

        private static void Raise(Action handler)
        {
            try { handler?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }
}
