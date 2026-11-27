using Fps.Net;
using Fps.Protocol;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Fps.Game
{
    /// <summary>
    /// Own character (C8, A12: client-authoritative movement). CharacterController with gravity and jump;
    /// WASD, mouse look, Space jump, LMB fire (held = repeat at the fire interval), R reload.
    /// Sends ReqMove at ~20 Hz. Hp/ammo/reloading follow the server's snapshots; ammo is predicted
    /// between snapshots. Not drawn in first person (A17).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class LocalPlayer : MonoBehaviour
    {
        public uint CharacterId { get; private set; }
        public CharacterDef Def => CharacterCatalog.Def(CharacterId);
        public bool Alive { get; private set; }
        public int Hp { get; private set; }
        public int MaxHp => Def != null ? Def.MaxHp : 100;
        public int Ammo { get; private set; }
        public int Magazine => Def != null ? Def.Magazine : 0;
        public bool Reloading { get; private set; }
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        public Vector3 Eye => transform.position + Vector3.up * GameConstants.EyeHeight;
        public Quaternion LookRotation => Quaternion.Euler(Pitch, Yaw, 0f);

        /// <summary>False while chat or an overlay has the input.</summary>
        public bool InputEnabled { get; set; }

        private CharacterController controller;
        private float verticalSpeed;
        private Vector3 velocity;
        private float nextMoveSend;
        private float nextFireTime;
        private float reloadRequestedAt = -10f;

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            controller.radius = GameConstants.PlayerRadius;
            controller.height = GameConstants.PlayerHeight;
            controller.center = new Vector3(0f, GameConstants.PlayerHeight / 2f, 0f);
            controller.slopeLimit = 45f;
            controller.stepOffset = 0.3f;
            controller.skinWidth = 0.03f;
            controller.minMoveDistance = 0f;
        }

        /// <summary>Teleports here alive with full stats (ResSpawnPush, or a snapshot when the push was missed).</summary>
        public void Spawn(PlayerState state)
        {
            CharacterId = state.CharacterId;
            Teleport(GameSession.ToVector(state.Position));
            Yaw = state.Yaw;
            Pitch = 0f;
            verticalSpeed = 0f;
            velocity = Vector3.zero;
            Alive = true;
            Hp = state.Hp > 0 ? state.Hp : MaxHp;
            Ammo = state.Ammo;
            Reloading = state.Reloading;
            nextFireTime = 0f;
            nextMoveSend = 0f;
            gameObject.SetActive(true);
        }

        public void Kill()
        {
            Alive = false;
            Hp = 0;
            gameObject.SetActive(false);
        }

        /// <summary>Server truth for stats (snapshot). The pose stays client-owned (A12).</summary>
        public void ApplyServerState(PlayerState state)
        {
            Hp = state.Hp;
            Ammo = state.Ammo;
            Reloading = state.Reloading;
            if (state.CharacterId != 0) CharacterId = state.CharacterId;
        }

        public void ApplyHp(int hp) => Hp = hp;

        private void Teleport(Vector3 feet)
        {
            controller.enabled = false;
            transform.position = feet;
            controller.enabled = true;
        }

        // Agent test hooks: batch-mode Editors have no keyboard or mouse, so tests drive these.
        /// <summary>Overrides WASD when set (x = strafe, y = forward).</summary>
        public Vector2? ScriptMove { get; set; }
        /// <summary>Holds the trigger while true.</summary>
        public bool ScriptFire { get; set; }
        public void ScriptAim(float yaw, float pitch)
        {
            Yaw = Mathf.Repeat(yaw, 360f);
            Pitch = Mathf.Clamp(pitch, -89f, 89f);
        }
        public void ScriptReload() => RequestReload();

        private void Update()
        {
            if (!Alive) return;
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            bool input = InputEnabled && keyboard != null && mouse != null;

            if (input)
            {
                Vector2 look = mouse.delta.ReadValue() * GameSettings.LookDegreesPerPixel;
                Yaw = Mathf.Repeat(Yaw + look.x, 360f);
                Pitch = Mathf.Clamp(Pitch - look.y, -89f, 89f);
            }

            // Horizontal move relative to the view's yaw.
            Vector2 move = Vector2.zero;
            if (ScriptMove.HasValue) move = ScriptMove.Value;
            else if (input)
            {
                if (keyboard.wKey.isPressed) move.y += 1f;
                if (keyboard.sKey.isPressed) move.y -= 1f;
                if (keyboard.dKey.isPressed) move.x += 1f;
                if (keyboard.aKey.isPressed) move.x -= 1f;
            }
            move = Vector2.ClampMagnitude(move, 1f);
            float speed = Def != null ? Def.MoveSpeed : 5f;
            Vector3 horizontal = Quaternion.Euler(0f, Yaw, 0f) * new Vector3(move.x, 0f, move.y) * speed;

            if (controller.isGrounded)
            {
                verticalSpeed = -2f; // Keep contact with slopes and ramps.
                if (input && keyboard.spaceKey.wasPressedThisFrame)
                    verticalSpeed = Mathf.Sqrt(2f * GameConstants.Gravity * GameConstants.JumpHeight);
            }
            else
            {
                verticalSpeed -= GameConstants.Gravity * Time.deltaTime;
            }

            Vector3 before = transform.position;
            controller.Move((horizontal + Vector3.up * verticalSpeed) * Time.deltaTime);
            velocity = Time.deltaTime > 0f ? (transform.position - before) / Time.deltaTime : Vector3.zero;

            if (input && keyboard.rKey.wasPressedThisFrame && !Reloading && Ammo < Magazine) RequestReload();
            if ((input && mouse.leftButton.isPressed) || ScriptFire) TryFire();

            if (Time.unscaledTime >= nextMoveSend)
            {
                nextMoveSend = Time.unscaledTime + 1f / GameConstants.MoveSendHz;
                GameSession.Instance?.SendMove(transform.position, Yaw, Pitch, velocity);
            }
        }

        private void TryFire()
        {
            if (Time.unscaledTime < nextFireTime) return;
            float interval = Def != null ? Def.FireIntervalMs / 1000f : 0.25f;
            nextFireTime = Time.unscaledTime + interval;
            if (Reloading) return;
            if (Ammo <= 0)
            {
                RequestReload(); // The server also auto-reloads on an empty fire (A16).
                return;
            }
            Ammo--; // Prediction; the next snapshot corrects it.
            GameSession.Instance?.SendFire(Eye, LookRotation * Vector3.forward);
        }

        private void RequestReload()
        {
            if (Time.unscaledTime - reloadRequestedAt < 0.5f) return;
            reloadRequestedAt = Time.unscaledTime;
            Reloading = true; // Prediction; the snapshot confirms.
            GameSession.Instance?.SendReload();
        }
    }
}
