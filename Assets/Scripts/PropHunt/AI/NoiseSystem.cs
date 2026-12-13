using System;
using UnityEngine;

namespace PropHunt.Hunt
{
    public readonly struct NoiseEvent
    {
        public readonly Vector3 Position;
        public readonly float Radius;
        public readonly bool FromHunter;
        public readonly GameObject Source;
        public readonly bool Alerting;

        public NoiseEvent(Vector3 position, float radius, bool fromHunter, GameObject source, bool alerting)
        {
            Position = position;
            Radius = radius;
            FromHunter = fromHunter;
            Source = source;
            Alerting = alerting;
        }
    }

    public static class NoiseSystem
    {
        public static event Action<NoiseEvent> Emitted;

        public static void Emit(Vector3 position, float radius, bool fromHunter, GameObject source = null, bool alerting = false)
        {
            if (radius <= 0f) return;
            Emitted?.Invoke(new NoiseEvent(position, radius, fromHunter, source, alerting));
        }

        public static float Loudness(in NoiseEvent e, Transform listener)
        {
            Vector3 from = e.Position + Vector3.up * 0.8f;
            Vector3 to = listener.position + Vector3.up * 0.8f;
            Vector3 delta = to - from;
            float dist = delta.magnitude;
            if (dist >= e.Radius) return 0f;
            if (dist < 0.05f) return 1f;

            float radius = e.Radius;
            var hits = Physics.RaycastAll(from, delta / dist, dist, ~0, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                Transform t = h.transform;
                if (t.IsChildOf(listener)) continue;
                if (e.Source != null && t.IsChildOf(e.Source.transform)) continue;
                radius *= 0.5f;
                break;
            }
            return dist >= radius ? 0f : 1f - dist / radius;
        }
    }
}
