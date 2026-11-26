using System.Collections.Generic;
using System.Text;
using Fps.Net;
using Fps.Protocol;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Fps.Game
{
    /// <summary>
    /// The game view of a room (C8–C10). While in a room the arena (built at runtime from the synced
    /// map, A15) is shown behind the menus, and the room menu becomes an overlay toggled with Esc (A17).
    /// Follows <see cref="GameSession"/>: phases, spawns, snapshots, bullets, hits, deaths.
    /// Camera: first person while your character lives, otherwise the spectator camera (C9).
    /// FINISHED shows the results panel (C10) until STARTING begins.
    /// </summary>
    public sealed class GameWorld : MonoBehaviour
    {
        public static GameWorld Instance { get; private set; }

        public LocalPlayer Local => local;
        public IReadOnlyDictionary<uint, RemotePlayer> Remotes => remotes;
        public Hud Hud => hud;
        public ArenaMap Map => map;
        public bool OverlayOpen { get; private set; }
        public SpectatorCamera Spectator => spectator;

        private GameSession session;
        private RoomSession rooms;
        private MenuController menu;
        private Camera cam;
        private Vector3 camHomePosition;
        private Quaternion camHomeRotation;

        private ArenaMap map;
        private Transform mapRoot;
        private Transform charactersRoot;
        private LocalPlayer local;
        private readonly Dictionary<uint, RemotePlayer> remotes = new Dictionary<uint, RemotePlayer>();
        private readonly HashSet<uint> seen = new HashSet<uint>();
        private readonly List<uint> gone = new List<uint>();
        private readonly SortedDictionary<uint, Transform> followTargets = new SortedDictionary<uint, Transform>();
        private Bullets bullets;
        private Hud hud;
        private readonly SpectatorCamera spectator = new SpectatorCamera();
        private GameObject backdrop;
        private bool active;
        private int snapshotsWithoutMe;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
        }

        private void Start()
        {
            session = GameSession.Instance;
            rooms = RoomSession.Instance;
            menu = FindFirstObjectByType<MenuController>(FindObjectsInactive.Include);
            if (session == null || rooms == null)
            {
                Debug.LogError("[Game] GameSession/RoomSession missing; gameplay disabled.");
                enabled = false;
                return;
            }

            charactersRoot = new GameObject("Characters").transform;
            charactersRoot.SetParent(transform, false);
            var localGo = new GameObject("LocalPlayer", typeof(CharacterController));
            localGo.transform.SetParent(charactersRoot, false);
            localGo.layer = 2; // Ignore Raycast: name-plate sight lines (A20) never hit your own body.
            local = localGo.AddComponent<LocalPlayer>();
            localGo.SetActive(false);
            var bulletsGo = new GameObject("Bullets");
            bulletsGo.transform.SetParent(transform, false);
            bullets = bulletsGo.AddComponent<Bullets>();
            hud = Hud.Create();
            hud.transform.SetParent(transform, false);
            hud.gameObject.SetActive(false);

            session.Entered += OnEntered;
            session.Left += OnLeft;
            session.MatchChanged += OnMatchChanged;
            session.Spawned += OnSpawned;
            session.Snapshot += OnSnapshot;
            session.BulletFired += OnBullet;
            session.Hit += OnHit;
            session.Died += OnDied;
            if (session.InRoom) { OnEntered(); OnMatchChanged(); }
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            if (session == null) return;
            session.Entered -= OnEntered;
            session.Left -= OnLeft;
            session.MatchChanged -= OnMatchChanged;
            session.Spawned -= OnSpawned;
            session.Snapshot -= OnSnapshot;
            session.BulletFired -= OnBullet;
            session.Hit -= OnHit;
            session.Died -= OnDied;
        }

        // ---------- Room lifecycle ----------

        private void OnEntered()
        {
            active = true;
            cam = Camera.main;
            if (cam != null)
            {
                camHomePosition = cam.transform.position;
                camHomeRotation = cam.transform.rotation;
            }
            EnsureMap();
            if (mapRoot != null) mapRoot.gameObject.SetActive(true);
            hud.gameObject.SetActive(true);
            hud.HideResults();
            ResetSpectatorView();
            EnsureBackdrop();
            SetOverlay(true); // Pick a role/character first; Esc closes it.
        }

        private void OnLeft()
        {
            active = false;
            ClearCharacters();
            bullets.Clear();
            if (mapRoot != null) mapRoot.gameObject.SetActive(false);
            hud.HideResults();
            hud.gameObject.SetActive(false);
            if (cam != null) cam.transform.SetPositionAndRotation(camHomePosition, camHomeRotation);
            OverlayOpen = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (menu != null && !menu.RoomMenuVisible) menu.ShowLobbyMenu();
        }

        private void EnsureMap()
        {
            if (mapRoot != null) return;
            map = ArenaMap.LoadFromResources();
            mapRoot = new GameObject("Arena").transform;
            mapRoot.SetParent(transform, false);
            map?.Build(mapRoot);
        }

        /// <summary>A light backdrop behind the room menu, so the overlay stays readable over the arena.</summary>
        private void EnsureBackdrop()
        {
            if (backdrop != null || menu == null || menu.RoomMenuPanel == null) return;
            backdrop = new GameObject("OverlayBackdrop", typeof(RectTransform));
            var rt = (RectTransform)backdrop.transform;
            rt.SetParent(menu.RoomMenuPanel.transform, false);
            rt.SetAsFirstSibling();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(-4000f, -4000f); // Covers the screen at any aspect (the panel is 1920x1080).
            rt.offsetMax = new Vector2(4000f, 4000f);
            var image = backdrop.AddComponent<Image>();
            image.color = new Color(0.93f, 0.93f, 0.93f, 0.86f);
        }

        private void ResetSpectatorView()
        {
            Vector3 center = map != null ? map.Bounds.center : Vector3.zero;
            float extent = map != null ? Mathf.Max(map.Bounds.extents.x, map.Bounds.extents.z) : 20f;
            spectator.Reset(new Vector3(center.x, 14f, center.z - extent * 0.95f), 0f, 30f);
        }

        // ---------- Overlay ----------

        public void SetOverlay(bool open)
        {
            OverlayOpen = open;
            if (menu == null) return;
            if (open) menu.ShowRoomMenu();
            else
            {
                menu.HideAll();
                EventSystem.current?.SetSelectedGameObject(null);
            }
        }

        private static bool TypingInUi()
        {
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.GetComponent<TMPro.TMP_InputField>() is TMPro.TMP_InputField f && f.isFocused;
        }

        // ---------- Phases ----------

        private void OnMatchChanged()
        {
            if (!active) return;
            switch (session.Phase)
            {
                case MatchPhase.PhaseStarting:
                    ClearCharacters();
                    bullets.Clear();
                    hud.HideResults();
                    break;
                case MatchPhase.PhaseOngoing:
                    hud.HideResults();
                    break;
                case MatchPhase.PhaseFinished:
                    ClearCharacters();
                    bullets.Clear();
                    hud.ShowResults(session.Match, id => id == session.MyPlayerId);
                    break;
            }
        }

        private void ClearCharacters()
        {
            if (local != null && local.Alive) KillLocal(0);
            foreach (RemotePlayer r in remotes.Values) Destroy(r.gameObject);
            remotes.Clear();
        }

        // ---------- Gameplay pushes ----------

        private void OnSpawned(PlayerState state)
        {
            if (state.PlayerId == session.MyPlayerId)
            {
                SpawnLocal(state);
                return;
            }
            if (remotes.TryGetValue(state.PlayerId, out RemotePlayer r)) r.Reset(state);
            else remotes[state.PlayerId] = RemotePlayer.Create(charactersRoot, state);
        }

        private void SpawnLocal(PlayerState state)
        {
            local.Spawn(state);
            snapshotsWithoutMe = 0;
            // Into the game, unless the player is typing in the overlay.
            if (OverlayOpen && !TypingInUi()) SetOverlay(false);
        }

        private void KillLocal(uint killerId)
        {
            Vector3 eye = local.Eye;
            float yaw = local.Yaw;
            local.Kill();
            spectator.Reset(eye + Vector3.up * 0.5f, yaw, 20f);
            // Watch the killer (C9); a fall (killer 0) or a missing killer leaves free-fly.
            if (killerId != 0 && remotes.ContainsKey(killerId)) spectator.Follow(killerId);
        }

        private void OnSnapshot(ResSnapshotPush snapshot)
        {
            if (session.Phase != MatchPhase.PhaseOngoing) return;
            seen.Clear();
            bool meListed = false;
            foreach (PlayerState state in snapshot.Players)
            {
                if (!state.Alive) continue;
                if (state.PlayerId == session.MyPlayerId)
                {
                    meListed = true;
                    if (!local.Alive) SpawnLocal(state); // The spawn push was missed (e.g. joined just now).
                    else local.ApplyServerState(state);
                    continue;
                }
                seen.Add(state.PlayerId);
                if (remotes.TryGetValue(state.PlayerId, out RemotePlayer r)) r.AddSample(state);
                else remotes[state.PlayerId] = RemotePlayer.Create(charactersRoot, state);
            }

            // Snapshots carry living players only (A16): anyone missing is dead or gone.
            gone.Clear();
            foreach (uint id in remotes.Keys)
                if (!seen.Contains(id)) gone.Add(id);
            foreach (uint id in gone)
            {
                Destroy(remotes[id].gameObject);
                remotes.Remove(id);
            }

            // A missed death push: not listed for several snapshots in a row.
            snapshotsWithoutMe = meListed ? 0 : snapshotsWithoutMe + 1;
            if (local.Alive && snapshotsWithoutMe >= 10) KillLocal(0);
        }

        private void OnBullet(ResBulletPush push) => bullets.Spawn(push, session.Config);

        private void OnHit(ResHitPush hit)
        {
            bullets.Remove(hit.BulletId);
            if (hit.VictimId == 0) return;
            if (hit.VictimId == session.MyPlayerId) { if (local.Alive) local.ApplyHp(hit.HpAfter); }
            else if (remotes.TryGetValue(hit.VictimId, out RemotePlayer r)) r.ApplyHp(hit.HpAfter);
        }

        private void OnDied(ResDeathPush death)
        {
            if (death.VictimId == session.MyPlayerId)
            {
                if (local.Alive) KillLocal(death.KillerId);
                return;
            }
            if (remotes.TryGetValue(death.VictimId, out RemotePlayer r))
            {
                Destroy(r.gameObject);
                remotes.Remove(death.VictimId);
            }
        }

        // ---------- Frame ----------

        private void Update()
        {
            if (!active) return;
            var keyboard = Keyboard.current;

            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame && !hud.ChatFocused && !hud.ChatJustClosed)
                SetOverlay(!OverlayOpen);
            // RoomScreen's Exit or a drop may have changed panels behind our back.
            if (menu != null && OverlayOpen != menu.RoomMenuVisible) OverlayOpen = menu.RoomMenuVisible;

            bool playing = !OverlayOpen && !hud.ResultsVisible;
            bool inputEnabled = playing && !hud.ChatFocused && Application.isFocused;
            local.InputEnabled = inputEnabled;

            CursorLockMode wanted = playing ? CursorLockMode.Locked : CursorLockMode.None;
            if (Cursor.lockState != wanted)
            {
                Cursor.lockState = wanted;
                Cursor.visible = wanted != CursorLockMode.Locked;
            }

            hud.SetHidden(OverlayOpen); // The room overlay covers the whole HUD.
            hud.SetChatEnabled(!OverlayOpen);
            hud.SetPlayerHudVisible(local.Alive);
            if (local.Alive) hud.SetStats(local.Hp, local.MaxHp, local.Ammo, local.Magazine, local.Reloading);
        }

        private void LateUpdate()
        {
            if (!active || cam == null) return;
            if (local.Alive)
            {
                cam.transform.SetPositionAndRotation(local.Eye, local.LookRotation);
            }
            else
            {
                followTargets.Clear();
                foreach (var pair in remotes) followTargets[pair.Key] = pair.Value.transform;
                bool input = !OverlayOpen && !hud.ResultsVisible && !hud.ChatFocused && Application.isFocused;
                spectator.Tick(cam, input, followTargets);
            }
            hud.UpdatePlates(cam, remotes.Values, NameOf);
        }

        private string NameOf(uint playerId)
        {
            RoomInfo room = rooms.CurrentRoom;
            if (room != null)
                foreach (PlayerInfo p in room.Players)
                    if (p.PlayerId == playerId) return p.DisplayName;
            return "#" + playerId;
        }

        /// <summary>
        /// Agent/visual-check hook: shows the arena offline with your character at spawn 0 and one
        /// dummy of each character in front of it. No server traffic (not in a room). Leave Play Mode to end.
        /// </summary>
        public string DebugPreview(bool firstPerson)
        {
            cam = Camera.main;
            active = true;
            EnsureMap();
            mapRoot.gameObject.SetActive(true);
            hud.gameObject.SetActive(true);
            if (menu != null) menu.HideAll();
            OverlayOpen = false;
            ArenaMap.Spawn spawn = map.Spawns.Count > 0 ? map.Spawns[0] : new ArenaMap.Spawn();
            var me = new PlayerState { PlayerId = 9999, CharacterId = 1, Alive = true, Hp = 80, Ammo = 7, Position = GameSession.ToVec(spawn.Position), Yaw = spawn.Yaw };
            if (firstPerson) local.Spawn(me);
            else ResetSpectatorView();
            Quaternion facing = Quaternion.Euler(0f, spawn.Yaw, 0f);
            for (uint id = 1; id <= 3; id++)
            {
                Vector3 p = spawn.Position + facing * new Vector3((id - 2f) * 2.5f, 0f, 7f);
                var state = new PlayerState { PlayerId = id, CharacterId = id, Alive = true, Hp = (int)(CharacterCatalog.Def(id).MaxHp * (1f - 0.3f * (id - 1))), Position = GameSession.ToVec(p), Yaw = spawn.Yaw + 180f };
                OnSpawned(state);
            }
            bullets.Spawn(new ResBulletPush { BulletId = 1, Origin = GameSession.ToVec(spawn.Position + facing * new Vector3(0.5f, 1.4f, 3f)), Velocity = GameSession.ToVec(facing * Vector3.forward * 0.2f) }, null);
            return Describe();
        }

        /// <summary>One-line state for agent probes.</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append($"active={active} phase={session?.Phase} left={session?.RemainingSeconds:0.0}s overlay={OverlayOpen} ");
            if (local != null)
                sb.Append($"local(alive={local.Alive} char={local.CharacterId} hp={local.Hp}/{local.MaxHp} ammo={local.Ammo}/{local.Magazine} reloading={local.Reloading} pos={local.transform.position:F2} yaw={local.Yaw:F0}) ");
            sb.Append($"remotes=[");
            foreach (var pair in remotes) sb.Append($"{pair.Key}:char{pair.Value.CharacterId} hp{pair.Value.Hp} {pair.Value.transform.position:F1}; ");
            sb.Append($"] bullets={bullets?.Count} follow={spectator.Following} results={hud?.ResultsVisible}");
            if (cam != null) sb.Append($" cam={cam.transform.position:F1}");
            return sb.ToString();
        }
    }
}
