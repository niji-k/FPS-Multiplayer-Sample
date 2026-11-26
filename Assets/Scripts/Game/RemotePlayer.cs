using System.Collections.Generic;
using Fps.Net;
using Fps.Protocol;
using UnityEngine;

namespace Fps.Game
{
    /// <summary>
    /// Another player's character (C8). Drawn ~100 ms behind the newest snapshot and interpolated
    /// between snapshots (A17); extrapolated briefly with the reported velocity when snapshots stop.
    /// </summary>
    public sealed class RemotePlayer : MonoBehaviour
    {
        private struct Sample
        {
            public float Time;
            public Vector3 Position;
            public float Yaw;
            public Vector3 Velocity;
        }

        public uint PlayerId { get; private set; }
        public uint CharacterId { get; private set; }
        public int Hp { get; private set; }
        public int MaxHp => CharacterCatalog.Def(CharacterId)?.MaxHp ?? 100;
        /// <summary>Head position for the name plate.</summary>
        public Vector3 HeadPosition => transform.position + Vector3.up * (GameConstants.PlayerHeight + 0.35f);

        private readonly List<Sample> samples = new List<Sample>();
        private GameObject body;

        public static RemotePlayer Create(Transform parent, PlayerState state)
        {
            var go = new GameObject("Player " + state.PlayerId);
            go.transform.SetParent(parent, false);
            var remote = go.AddComponent<RemotePlayer>();
            remote.PlayerId = state.PlayerId;
            remote.Reset(state);
            return remote;
        }

        /// <summary>Starts over at this state (spawn): no interpolation from the old position.</summary>
        public void Reset(PlayerState state)
        {
            samples.Clear();
            SetCharacter(state.CharacterId);
            Hp = state.Hp;
            AddSample(state);
            transform.position = samples[0].Position;
            transform.rotation = Quaternion.Euler(0f, samples[0].Yaw, 0f);
        }

        public void AddSample(PlayerState state)
        {
            SetCharacter(state.CharacterId);
            Hp = state.Hp;
            samples.Add(new Sample
            {
                Time = Time.time,
                Position = GameSession.ToVector(state.Position),
                Yaw = state.Yaw,
                Velocity = GameSession.ToVector(state.Velocity),
            });
            // Keep about one second.
            while (samples.Count > 2 && samples[0].Time < Time.time - 1f) samples.RemoveAt(0);
        }

        public void ApplyHp(int hp) => Hp = hp;

        private void SetCharacter(uint characterId)
        {
            if (characterId == 0 || (characterId == CharacterId && body != null)) return;
            CharacterId = characterId;
            if (body != null) Destroy(body);
            body = Shapes.BuildCharacter(transform, characterId);
        }

        private void Update()
        {
            if (samples.Count == 0) return;
            float renderTime = Time.time - GameConstants.InterpolationDelay;

            Vector3 position;
            float yaw;
            int last = samples.Count - 1;
            if (renderTime <= samples[0].Time)
            {
                position = samples[0].Position;
                yaw = samples[0].Yaw;
            }
            else if (renderTime >= samples[last].Time)
            {
                // Past the newest sample: extrapolate at most 0.25 s.
                float ahead = Mathf.Min(renderTime - samples[last].Time, 0.25f);
                position = samples[last].Position + samples[last].Velocity * ahead;
                yaw = samples[last].Yaw;
            }
            else
            {
                int i = 0;
                while (i < last - 1 && samples[i + 1].Time < renderTime) i++;
                Sample a = samples[i], b = samples[i + 1];
                float t = Mathf.InverseLerp(a.Time, b.Time, renderTime);
                position = Vector3.Lerp(a.Position, b.Position, t);
                yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, t);
            }
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        }
    }
}
