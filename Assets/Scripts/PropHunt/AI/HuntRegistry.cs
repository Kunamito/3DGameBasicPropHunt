using System;
using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Hunt
{
    public static class HuntRegistry
    {
        public static readonly List<IHunter> Hunters = new();

        public static void Register(IHunter hunter)
        {
            if (!Hunters.Contains(hunter)) Hunters.Add(hunter);
        }

        public static void Unregister(IHunter hunter) => Hunters.Remove(hunter);

        public static bool Nearest(Vector3 from, out IHunter nearest, out float distance)
        {
            nearest = null;
            distance = float.MaxValue;
            foreach (var h in Hunters)
            {
                if (h == null || !h.IsAlive) continue;
                float d = Vector3.Distance(from, h.transform.position);
                if (d < distance)
                {
                    distance = d;
                    nearest = h;
                }
            }
            return nearest != null;
        }
    }

    public static class HunterIntel
    {
        public static event Action<HunterBot, Hider, Vector3> Sighting;
        public static readonly Dictionary<Transform, Vector3> Checked = new();

        static float _lastReport = float.NegativeInfinity;

        public static void Clear()
        {
            Checked.Clear();
            _lastReport = float.NegativeInfinity;
        }

        public static void ReportSighting(HunterBot reporter, Hider target, Vector3 position)
        {
            if (Time.time - _lastReport < 1f) return;
            _lastReport = Time.time;
            Sighting?.Invoke(reporter, target, position);
        }
    }
}
