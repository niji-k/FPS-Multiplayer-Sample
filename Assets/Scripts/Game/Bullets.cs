using System.Collections.Generic;
using Fps.Net;
using Fps.Protocol;
using UnityEngine;

namespace Fps.Game
{
    /// <summary>
    /// Slow bullets (C8, U3: no hitscan). All client bullet behaviour is here, so it is easy to change
    /// when the user elaborates: a bullet appears on ResBulletPush, flies straight with the pushed
    /// velocity, and disappears on ResHitPush or after the configured lifetime. The server decides hits.
    /// </summary>
    public sealed class Bullets : MonoBehaviour
    {
        private sealed class Bullet
        {
            public GameObject Go;
            public Vector3 Origin;
            public Vector3 Velocity;
            public float StartTime;
        }

        private readonly Dictionary<uint, Bullet> live = new Dictionary<uint, Bullet>();
        private readonly List<uint> expired = new List<uint>();

        public int Count => live.Count;

        public void Spawn(ResBulletPush push, GameConfig config)
        {
            Remove(push.BulletId);
            float radius = config != null && config.BulletRadius > 0f ? config.BulletRadius : 0.1f;
            var bullet = new Bullet
            {
                Go = Shapes.BuildBullet(transform, radius),
                Origin = GameSession.ToVector(push.Origin),
                Velocity = GameSession.ToVector(push.Velocity),
                StartTime = Time.time,
            };
            bullet.Go.transform.position = bullet.Origin;
            live[push.BulletId] = bullet;
        }

        public void Remove(uint bulletId)
        {
            if (!live.TryGetValue(bulletId, out Bullet b)) return;
            Destroy(b.Go);
            live.Remove(bulletId);
        }

        public void Clear()
        {
            foreach (Bullet b in live.Values) Destroy(b.Go);
            live.Clear();
        }

        private void Update()
        {
            var session = GameSession.Instance;
            float lifetime = session != null && session.Config != null && session.Config.BulletLifetimeMs > 0
                ? session.Config.BulletLifetimeMs / 1000f : 3f;
            expired.Clear();
            foreach (var pair in live)
            {
                float age = Time.time - pair.Value.StartTime;
                if (age > lifetime + 0.2f) expired.Add(pair.Key); // Small grace for the hit push.
                else pair.Value.Go.transform.position = pair.Value.Origin + pair.Value.Velocity * age;
            }
            foreach (uint id in expired) Remove(id);
        }
    }
}
