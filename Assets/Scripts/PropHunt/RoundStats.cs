using System.Collections.Generic;
using PropHunt.Net;
using Unity.Netcode;
using UnityEngine;

namespace PropHunt.Hunt
{
    /// <summary>
    /// Skill 45 - end of round statistics + persistent records.
    ///  - Best hunter: who found (eliminated) the most props this round.
    ///  - Bravest prop: the prop that came the closest to a hunter.
    ///  - Personal records saved in PlayerPrefs (total props found, best round, closest escape, rounds played).
    /// Computed by the authority (offline: this machine, online: the host) and sent to every player at the end.
    /// Added at runtime next to the PropHuntGameManager.
    /// </summary>
    public class RoundStats : MonoBehaviour
    {
        public class Entry
        {
            public string name;
            public byte slot;
            public bool hunter;
            public int finds;
            public float closest = float.PositiveInfinity;
            public bool survived = true;
        }

        const string KeyTotalFinds = "PropHunt.Stats.TotalFinds";
        const string KeyBestFinds = "PropHunt.Stats.BestFindsInRound";
        const string KeyClosest = "PropHunt.Stats.ClosestEscape";
        const string KeyRounds = "PropHunt.Stats.RoundsPlayed";

        public static RoundStats Instance { get; private set; }

        public bool Ready { get; private set; }
        public string BestHunterLine { get; private set; }
        public string BravestPropLine { get; private set; }
        public string RecordLine { get; private set; }
        public bool NewRecord { get; private set; }

        readonly Dictionary<string, Entry> _entries = new();
        RoundPhase _phase;
        bool _init;

        static PropHuntGameManager Game => PropHuntGameManager.Instance;
        static bool Online => Game != null && Game.OnlineSession;
        static bool Authority => !Online || (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer);

        void Awake()
        {
            Instance = this;
            Hider.AnyEliminated += OnEliminated;
        }

        void OnDestroy()
        {
            Hider.AnyEliminated -= OnEliminated;
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            var game = Game;
            if (game == null) return;
            if (!_init || game.Phase != _phase)
            {
                var previous = _phase;
                _phase = game.Phase;
                _init = true;
                OnPhaseChanged(previous, _phase);
            }
            if (_phase == RoundPhase.Hunting && Authority) Track();
        }

        void OnPhaseChanged(RoundPhase previous, RoundPhase now)
        {
            if (now == RoundPhase.Hiding || now == RoundPhase.ChoosingRole)
            {
                _entries.Clear();
                Ready = false;
                BestHunterLine = BravestPropLine = RecordLine = null;
                NewRecord = false;
            }
            else if (now == RoundPhase.Over && previous == RoundPhase.Hunting && Authority) Finish();
        }

        // ------------------------------------------------------------------ tracking (authority)

        readonly List<(Entry entry, Vector3 pos)> _hunters = new();
        readonly List<(Entry entry, Vector3 pos)> _hiders = new();

        void Track()
        {
            _hunters.Clear();
            _hiders.Clear();
            var game = Game;

            if (Online)
            {
                foreach (var p in NetworkPlayer.All)
                {
                    if (p == null || !p.IsSpawned) continue;
                    if (p.Role == NetworkPlayer.RoleHunter)
                    {
                        var e = GetEntry(p.DisplayName, p.Slot, true);
                        if (p.IsAliveFlag) _hunters.Add((e, p.transform.position));
                    }
                    else if (p.Role == NetworkPlayer.RoleHider)
                    {
                        var e = GetEntry(p.DisplayName, p.Slot, false);
                        e.survived = p.IsAliveFlag;
                        if (p.IsAliveFlag) _hiders.Add((e, p.transform.position));
                    }
                }
            }
            else
            {
                foreach (var h in HuntRegistry.Hunters)
                {
                    if (h is not MonoBehaviour mb || mb == null || !mb.isActiveAndEnabled || !h.IsAlive) continue;
                    var e = GetEntry(HunterName(h), 0, true);
                    _hunters.Add((e, mb.transform.position));
                }
                foreach (var h in game.ActiveHiders)
                {
                    if (h == null) continue;
                    var e = GetEntry(HiderName(h), 0, false);
                    if (h.IsAlive && h.gameObject.activeInHierarchy) _hiders.Add((e, h.transform.position));
                }
            }

            foreach (var hider in _hiders)
            foreach (var hunter in _hunters)
            {
                float d = Vector3.Distance(hider.pos, hunter.pos);
                if (d < hider.entry.closest) hider.entry.closest = d;
            }
        }

        Entry GetEntry(string name, byte slot, bool hunter)
        {
            if (!_entries.TryGetValue(name, out var e))
            {
                e = new Entry { name = name, slot = slot, hunter = hunter };
                _entries[name] = e;
            }
            return e;
        }

        static string HunterName(IHunter h)
        {
            var game = Game;
            if (game != null && game.playerHunter != null && ReferenceEquals(h, game.playerHunter)) return "You";
            return h is Component c ? c.name : "Hunter";
        }

        static string HiderName(Hider h)
        {
            var game = Game;
            if (game != null && h == game.playerHider) return "You";
            var net = h.GetComponent<NetworkPlayer>();
            return net != null ? net.DisplayName : h.name;
        }

        void OnEliminated(Hider hider)
        {
            if (!Authority || _phase != RoundPhase.Hunting) return;
            string victim = HiderName(hider);
            if (_entries.TryGetValue(victim, out var v)) v.survived = false;
            if (string.IsNullOrEmpty(hider.LastAttacker)) return;
            var hunter = GetEntry(hider.LastAttacker, 0, true);
            hunter.finds++;
        }

        // ------------------------------------------------------------------ end of round

        void Finish()
        {
            if (Online)
            {
                // Host: send the raw numbers, every player builds its own lines (and its own records)
                var net = PropHuntNetGame.Instance;
                if (net == null) return;
                int n = _entries.Count, i = 0;
                var slots = new byte[n];
                var finds = new int[n];
                var closest = new float[n];
                var flags = new byte[n];
                foreach (var e in _entries.Values)
                {
                    var p = FindByName(e.name);
                    slots[i] = p != null ? p.Slot : e.slot;
                    finds[i] = e.finds;
                    closest[i] = e.closest;
                    flags[i] = (byte)((e.hunter ? 1 : 0) | (e.survived ? 2 : 0));
                    i++;
                }
                net.ServerSendStats(slots, finds, closest, flags);
                return;
            }
            Compose("You");
        }

        static NetworkPlayer FindByName(string name)
        {
            foreach (var p in NetworkPlayer.All)
                if (p != null && p.DisplayName == name) return p;
            return null;
        }

        /// <summary>Online: numbers received from the host.</summary>
        public void ApplyNetwork(byte[] slots, int[] finds, float[] closest, byte[] flags)
        {
            _entries.Clear();
            for (int i = 0; i < slots.Length; i++)
            {
                var e = new Entry
                {
                    name = "Player " + (slots[i] + 1),
                    slot = slots[i],
                    finds = finds[i],
                    closest = closest[i],
                    hunter = (flags[i] & 1) != 0,
                    survived = (flags[i] & 2) != 0,
                };
                _entries[e.name] = e;
            }
            Compose(NetworkPlayer.Local != null ? NetworkPlayer.Local.DisplayName : null);
        }

        void Compose(string localName)
        {
            Entry best = null, bravest = null;
            foreach (var e in _entries.Values)
            {
                if (e.hunter)
                {
                    if (e.finds > 0 && (best == null || e.finds > best.finds)) best = e;
                }
                else if (!float.IsInfinity(e.closest) && (bravest == null || e.closest < bravest.closest)) bravest = e;
            }

            BestHunterLine = best != null
                ? $"Best hunter: <b>{Label(best, localName)}</b> - {best.finds} prop{(best.finds > 1 ? "s" : "")} found"
                : "Best hunter: nobody found a prop";
            BravestPropLine = bravest != null
                ? $"Bravest prop: <b>{Label(bravest, localName)}</b> - came {bravest.closest:0.0} m from a hunter" +
                  (bravest.survived ? " and survived!" : "")
                : "Bravest prop: -";

            UpdateRecords(localName != null && _entries.TryGetValue(localName, out var me) ? me : null);
            Ready = true;
        }

        static string Label(Entry e, string localName) => e.name == localName && e.name != "You" ? e.name + " (you)" : e.name;

        void UpdateRecords(Entry me)
        {
            int rounds = PlayerPrefs.GetInt(KeyRounds, 0) + 1;
            int total = PlayerPrefs.GetInt(KeyTotalFinds, 0);
            int bestRound = PlayerPrefs.GetInt(KeyBestFinds, 0);
            float closest = PlayerPrefs.GetFloat(KeyClosest, float.PositiveInfinity);
            NewRecord = false;

            if (me != null)
            {
                if (me.hunter)
                {
                    total += me.finds;
                    if (me.finds > bestRound) { bestRound = me.finds; NewRecord = true; }
                }
                else if (me.survived && me.closest < closest)
                {
                    closest = me.closest;
                    NewRecord = true;
                }
            }

            PlayerPrefs.SetInt(KeyRounds, rounds);
            PlayerPrefs.SetInt(KeyTotalFinds, total);
            PlayerPrefs.SetInt(KeyBestFinds, bestRound);
            if (!float.IsInfinity(closest)) PlayerPrefs.SetFloat(KeyClosest, closest);
            PlayerPrefs.Save();

            string escape = float.IsInfinity(closest) ? "-" : closest.ToString("0.0") + " m";
            RecordLine = $"Your records: {total} props found ({bestRound} in one round)  |  closest escape: {escape}  |  {rounds} rounds played" +
                         (NewRecord ? "   <color=#FFD36B><b>NEW RECORD!</b></color>" : "");
        }
    }
}
