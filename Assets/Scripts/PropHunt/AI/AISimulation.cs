using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace PropHunt.Hunt
{
    public class AISimulationRunner : MonoBehaviour
    {
        class Anchor
        {
            public Vector3 Position;
            public float Since;
        }

        class RoundReport
        {
            public string Difficulty;
            public float Duration;
            public float Coverage;
            public int Found;
            public int Stuck;
            public int Pokes;
            public int Shots;
            public int Taunts;
            public int Inspections;
            public int HunterDeaths;
            public bool EndedEarly;
            public readonly List<string> StuckDetails = new();
        }

        public float timeScale = 8f;
        public float hideTime = 10f;
        public float huntTime = 60f;
        public float stuckLimit = 10f;
        public float minCoverage = 0.5f;
        public float realtimeLimit = 300f;
        public int hunterCount = 2;
        public int hiderCount = 4;
        public bool quitWhenDone = true;
        public int roundCount = 3;
        public int firstDifficulty;
        public bool keepOverlay;

        public static string ReportPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "AISimReport.txt"));

        readonly List<HunterBot> _hunters = new();
        readonly List<Hider> _hiders = new();
        readonly List<HiderBot> _hiderBots = new();
        readonly List<Vector3> _hunterSpawns = new();
        readonly List<Vector3> _hiderSpawns = new();
        readonly Dictionary<Object, Anchor> _anchors = new();
        readonly Dictionary<Object, bool> _inspecting = new();
        readonly HashSet<string> _actions = new();
        readonly List<string> _errors = new();
        readonly List<Material> _materials = new();

        Material _baseMaterial;

        RoundReport _current;
        Transform _arena;
        int _originalDifficulty;
        int _errorCount;
        bool _finished;
        bool _difficultyCaptured;
        float _startedAt;

        void OnEnable()
        {
            Application.logMessageReceived += OnLog;
            NoiseSystem.Emitted += OnNoise;
        }

        void OnDisable()
        {
            Application.logMessageReceived -= OnLog;
            NoiseSystem.Emitted -= OnNoise;
        }

        public void ConfigureDemo()
        {
            timeScale = 2f;
            huntTime = 90f;
            roundCount = 1;
            firstDifficulty = 1;
            quitWhenDone = false;
            keepOverlay = true;
        }

        void OnDestroy()
        {
            Time.timeScale = 1f;
            if (_difficultyCaptured) AIDifficulty.Index = _originalDifficulty;
            if (keepOverlay) AIDebugOverlay.SetVisible(false);
            foreach (var material in _materials)
                if (material != null) Destroy(material);
        }

        void Start()
        {
            _startedAt = Time.realtimeSinceStartup;
            _originalDifficulty = AIDifficulty.Index;
            _difficultyCaptured = true;
            StartCoroutine(Run());
        }

        void Update()
        {
            if (_finished) return;
            if (Time.realtimeSinceStartup - _startedAt < realtimeLimit) return;
            _errors.Add("Timeout: the simulation did not finish in time");
            _errorCount++;
            StopAllCoroutines();
            Finish(new List<RoundReport>());
        }

        void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (condition.StartsWith("[AISim]")) return;
            _errorCount++;
            if (_errors.Count < 8) _errors.Add(condition);
        }

        void OnNoise(NoiseEvent e)
        {
            if (_current == null) return;
            if (e.Kind == NoiseKind.Shot) _current.Shots++;
            else if (e.Kind == NoiseKind.Taunt) _current.Taunts++;
        }

        IEnumerator Run()
        {
            Time.timeScale = timeScale;
            AIDebugOverlay.SetVisible(true);
            BuildArena();
            yield return null;
            Physics.SyncTransforms();
            yield return null;

            var surface = _arena.gameObject.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.BuildNavMesh();
            yield return null;

            SpawnBots();
            yield return null;

            var reports = new List<RoundReport>();
            int rounds = Mathf.Clamp(roundCount, 1, AIDifficulty.Count);
            for (int i = 0; i < rounds; i++)
            {
                var report = new RoundReport();
                reports.Add(report);
                yield return RunRound(Mathf.Clamp(firstDifficulty + i, 0, AIDifficulty.Count - 1), report);
                yield return new WaitForSeconds(1f);
            }

            Finish(reports);
        }

        IEnumerator RunRound(int difficulty, RoundReport report)
        {
            AIDifficulty.Index = difficulty;
            report.Difficulty = AIDifficulty.Current.label;
            _current = report;
            _anchors.Clear();
            HunterIntel.Clear();
            SearchMemory.Clear();

            foreach (var hider in _hiders)
            {
                hider.gameObject.SetActive(true);
                hider.ResetHider();
                hider.Disguise.ResetState();
                hider.Disguise.allowDisguise = true;
            }

            for (int i = 0; i < _hunters.Count; i++)
            {
                _hunters[i].ResetHunter();
                _hunters[i].BeginRound(_hunterSpawns[i], Quaternion.identity, Vector3.zero, _hiders);
            }
            for (int i = 0; i < _hiderBots.Count; i++)
                _hiderBots[i].BeginRound(_hiderSpawns[i], Quaternion.identity, _hunters[0].transform, Vector3.zero);

            yield return new WaitForSeconds(hideTime);

            foreach (var hunter in _hunters) hunter.Activate();

            float start = Time.time;
            while (Time.time - start < huntTime)
            {
                Sample(report);
                if (AllFound())
                {
                    report.EndedEarly = true;
                    break;
                }
                yield return null;
            }

            report.Duration = Time.time - start;
            report.Coverage = SearchMemory.VisitedFraction();
            foreach (var hider in _hiders)
                if (!hider.IsAlive) report.Found++;
            foreach (var hunter in _hunters)
                if (!hunter.IsAlive) report.HunterDeaths++;

            foreach (var hunter in _hunters) hunter.Stop();
            foreach (var bot in _hiderBots) bot.StopMoving();
            _current = null;
        }

        bool AllFound()
        {
            foreach (var hider in _hiders)
                if (hider.IsAlive) return false;
            return true;
        }

        void Sample(RoundReport report)
        {
            float now = Time.time;
            foreach (var hunter in _hunters)
            {
                if (hunter == null) continue;
                string label = hunter.StateLabel;
                bool shouldMove = hunter.IsAlive && hunter.CanShoot && label != "Idle";
                Check(hunter, hunter.transform.position, shouldMove, hunter.name + " " + label, report, now);

                bool inspecting = label.StartsWith("Inspect");
                _inspecting.TryGetValue(hunter, out bool was);
                if (inspecting && !was) report.Inspections++;
                _inspecting[hunter] = inspecting;
            }

            foreach (var bot in _hiderBots)
            {
                if (bot == null || !bot.gameObject.activeInHierarchy) continue;
                Check(bot, bot.transform.position, bot.IsMoving, bot.name + " " + bot.State, report, now);
                if (_actions.Count < 40) _actions.Add(bot.Personality + ": " + bot.LastAction);
            }
        }

        void Check(Object key, Vector3 position, bool shouldMove, string label, RoundReport report, float now)
        {
            if (!_anchors.TryGetValue(key, out Anchor anchor))
            {
                _anchors[key] = new Anchor { Position = position, Since = now };
                return;
            }

            if (!shouldMove || (position - anchor.Position).sqrMagnitude > 0.16f)
            {
                anchor.Position = position;
                anchor.Since = now;
                return;
            }
            if (now - anchor.Since < stuckLimit) return;

            report.Stuck++;
            report.StuckDetails.Add($"{label} at {position.x:0.0},{position.z:0.0} for {now - anchor.Since:0.0}s");
            anchor.Since = now;
        }

        Material MakeMaterial(Color color)
        {
            if (_baseMaterial == null)
            {
                var prototype = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _baseMaterial = prototype.GetComponent<Renderer>().sharedMaterial;
                DestroyImmediate(prototype);
            }
            var material = new Material(_baseMaterial) { color = color };
            _materials.Add(material);
            return material;
        }

        void BuildArena()
        {
            _arena = new GameObject("AI Sim Arena").transform;

            var camGo = new GameObject("Sim Camera") { tag = "MainCamera" };
            camGo.transform.SetParent(_arena, false);
            camGo.transform.SetPositionAndRotation(new Vector3(0f, 62f, -18f), Quaternion.Euler(72f, 0f, 0f));
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.09f, 0.12f);
            cam.farClipPlane = 200f;
            camGo.AddComponent<AudioListener>();

            var light = new GameObject("Sim Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.SetParent(_arena, false);
            light.transform.rotation = Quaternion.Euler(55f, 30f, 0f);

            Material floorMat = MakeMaterial(new Color(0.3f, 0.32f, 0.36f));
            Material wallMat = MakeMaterial(new Color(0.55f, 0.5f, 0.45f));

            Block("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(60f, 1f, 60f), floorMat);
            Block("Wall N", new Vector3(0f, 1.5f, 30.5f), new Vector3(62f, 3f, 1f), wallMat);
            Block("Wall S", new Vector3(0f, 1.5f, -30.5f), new Vector3(62f, 3f, 1f), wallMat);
            Block("Wall E", new Vector3(30.5f, 1.5f, 0f), new Vector3(1f, 3f, 62f), wallMat);
            Block("Wall W", new Vector3(-30.5f, 1.5f, 0f), new Vector3(1f, 3f, 62f), wallMat);
            Block("Inner 1", new Vector3(-10f, 1.5f, 5f), new Vector3(30f, 3f, 0.6f), wallMat);
            Block("Inner 2", new Vector3(12f, 1.5f, -8f), new Vector3(0.6f, 3f, 28f), wallMat);
            Block("Inner 3", new Vector3(-12f, 1.5f, -12f), new Vector3(20f, 3f, 0.6f), wallMat);
            Physics.SyncTransforms();

            var random = new System.Random(4242);
            PlaceGroup(PrimitiveType.Cube, "Crate", new Vector3(0.7f, 0.7f, 0.7f), new Color(0.75f, 0.55f, 0.25f), 8, random);
            PlaceGroup(PrimitiveType.Cylinder, "Barrel", new Vector3(0.6f, 0.5f, 0.6f), new Color(0.25f, 0.45f, 0.75f), 8, random);
            PlaceGroup(PrimitiveType.Cube, "Table", new Vector3(1.6f, 0.8f, 0.9f), new Color(0.55f, 0.35f, 0.2f), 5, random);
            PlaceGroup(PrimitiveType.Capsule, "Lamp", new Vector3(0.4f, 0.7f, 0.4f), new Color(0.9f, 0.85f, 0.4f), 5, random);
            PlaceGroup(PrimitiveType.Cube, "Chair", new Vector3(0.5f, 0.9f, 0.5f), new Color(0.4f, 0.65f, 0.4f), 6, random);
        }

        GameObject Block(string name, Vector3 center, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(_arena, false);
            go.transform.position = center;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        void PlaceGroup(PrimitiveType type, string label, Vector3 scale, Color color, int count, System.Random random)
        {
            Material material = MakeMaterial(color);
            int placed = 0;
            for (int attempt = 0; attempt < 200 && placed < count; attempt++)
            {
                var position = new Vector3((float)(random.NextDouble() * 52 - 26), scale.y * (type == PrimitiveType.Cube ? 0.5f : 1f), (float)(random.NextDouble() * 52 - 26));
                if (Mathf.Abs(position.x + 24f) < 6f && Mathf.Abs(position.z + 26f) < 5f) continue;
                if (position.x > 16f && position.z > -26f && position.z < -6f) continue;
                if (Physics.CheckBox(position + Vector3.up * 0.1f, new Vector3(Mathf.Max(scale.x, 0.8f), 0.6f, Mathf.Max(scale.z, 0.8f)) * 0.9f)) continue;

                var go = GameObject.CreatePrimitive(type);
                go.name = label + " " + (placed + 1);
                go.transform.SetParent(_arena, false);
                go.transform.position = position;
                go.transform.rotation = Quaternion.Euler(0f, (float)(random.NextDouble() * 360), 0f);
                go.transform.localScale = scale;
                go.GetComponent<Renderer>().sharedMaterial = material;
                go.AddComponent<PropDecoy>();
                Physics.SyncTransforms();
                placed++;
            }
        }

        void SpawnBots()
        {
            for (int i = 0; i < hunterCount; i++)
            {
                Vector3 spawn = new Vector3(-26f + i * 2f, 0f, -26f);
                var hunter = CreateCharacter("Sim Hunter " + (i + 1), spawn, new Color(0.85f, 0.15f, 0.15f)).AddComponent<HunterBot>();
                hunter.role = i % 2 == 0 ? HunterRole.Tracker : HunterRole.Sweeper;
                _hunters.Add(hunter);
                _hunterSpawns.Add(spawn);
            }

            for (int i = 0; i < hiderCount; i++)
            {
                Vector3 spawn = new Vector3(20f + (i % 2) * 3f, 0f, -22f + i * 4f);
                var go = CreateCharacter("Sim Hider " + (i + 1), spawn, new Color(0.2f, 0.7f, 0.9f));
                go.AddComponent<PropDisguise>();
                var hider = go.AddComponent<Hider>();
                var bot = go.AddComponent<HiderBot>();
                hider.Eliminated += OnEliminated;
                hider.Poked += OnPoked;
                _hiders.Add(hider);
                _hiderBots.Add(bot);
                _hiderSpawns.Add(spawn);
            }
        }

        void OnEliminated(Hider hider) => hider.gameObject.SetActive(false);

        void OnPoked(Hider hider)
        {
            if (_current != null) _current.Pokes++;
        }

        GameObject CreateCharacter(string name, Vector3 position, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_arena, false);
            go.transform.position = position;

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(go.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            body.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
            body.GetComponent<Renderer>().sharedMaterial = MakeMaterial(color);

            var col = go.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 0.9f, 0f);
            col.height = 1.8f;
            col.radius = 0.35f;

            var agent = go.AddComponent<NavMeshAgent>();
            agent.radius = 0.35f;
            agent.height = 1.8f;
            agent.speed = 4.5f;
            agent.acceleration = 20f;
            agent.angularSpeed = 540f;
            agent.stoppingDistance = 0.2f;
            return go;
        }

        void Finish(List<RoundReport> reports)
        {
            if (_finished) return;
            _finished = true;

            int stuck = 0;
            int found = 0;
            bool coverageOk = true;
            var sb = new StringBuilder();
            sb.AppendLine("AI SIMULATION REPORT");
            sb.AppendLine($"hunters={hunterCount} hiders={hiderCount} timeScale={timeScale} hide={hideTime}s hunt={huntTime}s");
            sb.AppendLine($"memorized map: {MapMemory.Count} objects");

            foreach (var r in reports)
            {
                stuck += r.Stuck;
                found += r.Found;
                bool roundCoverage = r.EndedEarly || r.Coverage >= minCoverage;
                coverageOk &= roundCoverage;
                sb.AppendLine($"[{r.Difficulty}] duration={r.Duration:0}s found={r.Found}/{hiderCount} coverage={r.Coverage * 100f:0}%{(roundCoverage ? "" : " (TOO LOW)")} " +
                              $"inspections={r.Inspections} pokes={r.Pokes} shots={r.Shots} taunts={r.Taunts} stuck={r.Stuck} hunterDeaths={r.HunterDeaths}{(r.EndedEarly ? " (all found)" : "")}");
                foreach (var detail in r.StuckDetails) sb.AppendLine("   stuck: " + detail);
            }

            sb.AppendLine("hider actions: " + string.Join(" | ", _actions));
            foreach (var error in _errors) sb.AppendLine("ERROR: " + error);

            bool pass = reports.Count > 0 && _errorCount == 0 && stuck == 0 && coverageOk && found >= 1;
            sb.Insert(0, (pass ? "PASS" : "FAIL") + " - errors=" + _errorCount + " stuck=" + stuck + " found=" + found + "\n");

            string text = sb.ToString();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath, text);
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[AISim] report not written: " + exception.Message);
            }

            Debug.Log("[AISim] " + text);
            AIDifficulty.Index = _originalDifficulty;
            Time.timeScale = 1f;
            if (!keepOverlay)
            {
                AIDebugOverlay.SetVisible(false);
                HunterIntel.Clear();
                SearchMemory.Clear();
            }

#if UNITY_EDITOR
            if (quitWhenDone) UnityEditor.EditorApplication.isPlaying = false;
#endif
        }
    }
}
