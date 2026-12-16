using System;
using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Hunt
{
    public static class HuntRegistry
    {
        struct NoiseNote
        {
            public Vector3 Position;
            public float Time;
            public NoiseKind Kind;
        }

        public static readonly List<IHunter> Hunters = new();

        static readonly List<NoiseNote> Notes = new();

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

        public static void NoteNoise(Vector3 position, NoiseKind kind)
        {
            for (int i = Notes.Count - 1; i >= 0 && Time.time - Notes[i].Time < 0.05f; i--)
                if ((Notes[i].Position - position).sqrMagnitude < 0.01f) return;

            Notes.Add(new NoiseNote { Position = position, Time = Time.time, Kind = kind });
            while (Notes.Count > 32) Notes.RemoveAt(0);
        }

        public static float NoiseEvidence(Vector3 position, float radius = 7f, float window = 10f)
        {
            float best = 0f;
            foreach (var note in Notes)
            {
                if (Time.time - note.Time > window) continue;
                float d = Vector3.Distance(note.Position, position);
                if (d > radius) continue;
                best = Mathf.Max(best, 1f - d / radius);
            }
            return best;
        }

        public static void ClearNotes() => Notes.Clear();
    }

    public static class HunterIntel
    {
        public static event Action<HunterBot, Hider, Vector3> Sighting;
        public static readonly Dictionary<Transform, Vector3> Checked = new();
        public static readonly Dictionary<Transform, float> CheckedAt = new();

        static float _lastReport = float.NegativeInfinity;

        public static void Clear()
        {
            Checked.Clear();
            CheckedAt.Clear();
            HuntRegistry.ClearNotes();
            _lastReport = float.NegativeInfinity;
        }

        public static void MarkChecked(Transform t)
        {
            if (t == null) return;
            Checked[t] = t.position;
            CheckedAt[t] = Time.time;
        }

        public static bool IsRecentlyChecked(Transform t, float window)
        {
            if (!Checked.TryGetValue(t, out Vector3 at)) return false;
            if (Vector3.Distance(at, t.position) >= 1.5f) return false;
            return !CheckedAt.TryGetValue(t, out float time) || Time.time - time < window;
        }

        public static void ReportSighting(HunterBot reporter, Hider target, Vector3 position)
        {
            if (Time.time - _lastReport < 1f) return;
            _lastReport = Time.time;
            Sighting?.Invoke(reporter, target, position);
        }
    }
}
