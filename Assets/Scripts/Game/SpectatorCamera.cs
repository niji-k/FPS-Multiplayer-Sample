using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Fps.Game
{
    /// <summary>
    /// Spectator camera (C9, A17) for STARTING, FINISHED, spectators and dead players.
    /// Free-fly: WASD, mouse look, Space/E up, Ctrl/Q down, Shift faster.
    /// Tab or LMB: follow the next living player (third person); after the last one, back to free-fly.
    /// A dead player (U7) gets no free-fly: the camera follows the killer or stays where you died,
    /// the mouse still looks around, Tab/LMB still cycles, and Space is left for respawning.
    /// </summary>
    public sealed class SpectatorCamera
    {
        public const float FlySpeed = 8f;
        public const float FastMultiplier = 3f;

        /// <summary>Player being followed, or 0 in free-fly.</summary>
        public uint Following { get; private set; }

        private float yaw;
        private float pitch;
        private Vector3 position;
        private Vector3 followPosition;
        private bool followSnapped;

        public void Reset(Vector3 at, float yawDeg, float pitchDeg)
        {
            position = at;
            yaw = yawDeg;
            pitch = pitchDeg;
            Following = 0;
        }

        /// <summary>Follow this player now (e.g. your killer); 0 = free-fly.</summary>
        public void Follow(uint playerId)
        {
            Following = playerId;
            followSnapped = false;
        }

        /// <param name="targets">Living players that can be followed, by id (ordered by id).</param>
        /// <param name="freeFly">False while dead and waiting to respawn: no flying.</param>
        public void Tick(Camera cam, bool inputEnabled, SortedDictionary<uint, Transform> targets, bool freeFly = true)
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            bool input = inputEnabled && keyboard != null && mouse != null;

            if (Following != 0 && !targets.ContainsKey(Following)) StopFollowing(cam);

            if (input)
            {
                if (keyboard.tabKey.wasPressedThisFrame || mouse.leftButton.wasPressedThisFrame) Cycle(cam, targets);
                Vector2 look = mouse.delta.ReadValue() * GameSettings.LookDegreesPerPixel;
                yaw = Mathf.Repeat(yaw + look.x, 360f);
                pitch = Mathf.Clamp(pitch - look.y, -89f, 89f);
            }

            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            if (Following != 0)
            {
                // Orbit behind the target's head; the mouse turns the orbit.
                Vector3 head = targets[Following].position + Vector3.up * GameConstants.EyeHeight;
                Vector3 wanted = head + rotation * new Vector3(0f, 0.6f, -4f);
                followPosition = followSnapped ? Vector3.Lerp(followPosition, wanted, 1f - Mathf.Exp(-12f * Time.deltaTime)) : wanted;
                followSnapped = true;
                cam.transform.SetPositionAndRotation(followPosition, Quaternion.LookRotation(head + Vector3.up * 0.3f - followPosition));
                return;
            }

            if (input && freeFly)
            {
                Vector3 move = Vector3.zero;
                if (keyboard.wKey.isPressed) move += Vector3.forward;
                if (keyboard.sKey.isPressed) move += Vector3.back;
                if (keyboard.dKey.isPressed) move += Vector3.right;
                if (keyboard.aKey.isPressed) move += Vector3.left;
                Vector3 world = rotation * move;
                if (keyboard.spaceKey.isPressed || keyboard.eKey.isPressed) world += Vector3.up;
                if (keyboard.leftCtrlKey.isPressed || keyboard.qKey.isPressed) world += Vector3.down;
                float speed = FlySpeed * (keyboard.leftShiftKey.isPressed ? FastMultiplier : 1f);
                position += Vector3.ClampMagnitude(world, 1f) * speed * Time.deltaTime;
            }
            cam.transform.SetPositionAndRotation(position, rotation);
        }

        private void Cycle(Camera cam, SortedDictionary<uint, Transform> targets)
        {
            foreach (uint id in targets.Keys)
            {
                if (id <= Following) continue;
                Follow(id);
                return;
            }
            StopFollowing(cam);
        }

        private void StopFollowing(Camera cam)
        {
            if (Following == 0) return;
            Following = 0;
            // Free-fly continues from where the follow camera was.
            position = cam.transform.position;
        }
    }
}
