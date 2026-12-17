using System.Collections.Generic;
using PropHunt.Hunt;
using PropHunt.Ui;
using Unity.Netcode;
using UnityEngine;

namespace PropHunt.Net
{
    public class PropHuntNetGame : NetworkBehaviour
    {
        public const byte ResultNone = 0;
        public const byte ResultTimeOut = 1;
        public const byte ResultAllFound = 2;
        public const byte ResultHunterOut = 3;
        public const byte ResultHunterLeft = 4;

        public static PropHuntNetGame Instance { get; private set; }

        public int minPlayers = 2;

        readonly NetworkVariable<byte> _phase = new NetworkVariable<byte>((byte)RoundPhase.ChoosingRole);
        readonly NetworkVariable<double> _phaseEnd = new NetworkVariable<double>(0d);
        readonly NetworkVariable<ulong> _hunterId = new NetworkVariable<ulong>(ulong.MaxValue);
        readonly NetworkVariable<byte> _result = new NetworkVariable<byte>(ResultNone);
        readonly NetworkVariable<int> _alive = new NetworkVariable<int>(0);
        readonly NetworkVariable<int> _total = new NetworkVariable<int>(0);

        readonly Dictionary<ulong, float> _nextShot = new Dictionary<ulong, float>();
        ulong _lastHunter = ulong.MaxValue;

        public bool Active => IsSpawned && MultiplayerManager.Instance != null && MultiplayerManager.Instance.IsOnlineSession;
        public RoundPhase Phase => (RoundPhase)_phase.Value;

        public float TimeLeft
        {
            get
            {
                if (Phase != RoundPhase.Hiding && Phase != RoundPhase.Hunting) return 0f;
                return Mathf.Max(0f, (float)(_phaseEnd.Value - NetworkManager.ServerTime.Time));
            }
        }

        public override void OnNetworkSpawn()
        {
            Instance = this;
            if (!IsServer) return;
            _phase.Value = (byte)RoundPhase.ChoosingRole;
            _hunterId.Value = ulong.MaxValue;
            _result.Value = ResultNone;
        }

        public override void OnNetworkDespawn()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            if (!Active) return;
            PushStateToManager();
            if (IsServer) ServerTick();
        }

        public void RequestStartRound()
        {
            if (!IsServer) return;
            if (Phase != RoundPhase.ChoosingRole && Phase != RoundPhase.Over) return;
            ServerBeginRound();
        }

        void PushStateToManager()
        {
            var game = PropHuntGameManager.Instance;
            if (game == null) return;

            var local = NetworkPlayer.Local;
            bool isHunter = local != null && local.Role == NetworkPlayer.RoleHunter;
            bool spectating = local != null && (local.Role == NetworkPlayer.RoleSpectator ||
                                               (!local.IsAliveFlag && Phase != RoundPhase.ChoosingRole));

            IHunter hunter = null;
            var hunterPlayer = NetworkPlayer.Find(_hunterId.Value);
            if (hunterPlayer != null) hunter = hunterPlayer.GetComponent<HunterController>();

            game.SetOnlineState(Phase, TimeLeft, _alive.Value, _total.Value, hunter,
                isHunter ? PlayerRole.Hunter : PlayerRole.Hider, spectating,
                _result.Value == ResultAllFound, ResultText(_result.Value));
        }

        static string ResultText(byte code)
        {
            switch (code)
            {
                case ResultTimeOut: return "Time's up! The props win.";
                case ResultAllFound: return "All props were found! The hunter wins.";
                case ResultHunterOut: return "The hunter ran out of health shooting at objects! The props win.";
                case ResultHunterLeft: return "The hunter left the game. The props win.";
                default: return null;
            }
        }

        void ServerTick()
        {
            if (Phase != RoundPhase.Hiding && Phase != RoundPhase.Hunting) return;

            var hunter = NetworkPlayer.Find(_hunterId.Value);
            if (hunter == null)
            {
                ServerEnd(ResultHunterLeft);
                return;
            }

            int alive = RecountHiders();
            if (Phase == RoundPhase.Hiding)
            {
                if (NetworkManager.ServerTime.Time < _phaseEnd.Value) return;
                var game = PropHuntGameManager.Instance;
                float hunt = game != null ? game.huntDuration : 180f;
                _phaseEnd.Value = NetworkManager.ServerTime.Time + hunt;
                _phase.Value = (byte)RoundPhase.Hunting;
                return;
            }

            if (hunter.HunterHealth <= 0f) ServerEnd(ResultHunterOut);
            else if (alive == 0) ServerEnd(ResultAllFound);
            else if (NetworkManager.ServerTime.Time >= _phaseEnd.Value) ServerEnd(ResultTimeOut);
        }

        int RecountHiders()
        {
            int total = 0;
            int alive = 0;
            foreach (var p in NetworkPlayer.All)
            {
                if (p == null || p.Role != NetworkPlayer.RoleHider) continue;
                total++;
                if (p.IsAliveFlag) alive++;
            }
            if (_total.Value != total) _total.Value = total;
            if (_alive.Value != alive) _alive.Value = alive;
            return alive;
        }

        void ServerEnd(byte code)
        {
            _result.Value = code;
            _phase.Value = (byte)RoundPhase.Over;
        }

        void ServerBeginRound()
        {
            var players = new List<NetworkPlayer>();
            foreach (var p in NetworkPlayer.All)
                if (p != null && p.IsSpawned) players.Add(p);

            if (players.Count < minPlayers)
            {
                NoticeRpc("At least " + minPlayers + " players are needed to start a round");
                return;
            }

            var candidates = new List<NetworkPlayer>(players);
            candidates.RemoveAll(p => p.OwnerClientId == _lastHunter);
            if (candidates.Count == 0) candidates = players;
            var hunter = candidates[Random.Range(0, candidates.Count)];
            _lastHunter = hunter.OwnerClientId;

            var points = FindObjectsByType<PlayerSpawnPoint>();
            System.Array.Sort(points, (a, b) => string.CompareOrdinal(a.name, b.name));

            for (int i = 0; i < players.Count; i++)
            {
                var player = players[i];
                player.ServerResetGrenades();
                player.ServerBeginRound(player == hunter ? NetworkPlayer.RoleHunter : NetworkPlayer.RoleHider);
                Vector3 position = new Vector3(i * 1.5f, 0.05f, 0f);
                Quaternion rotation = Quaternion.identity;
                if (points.Length > 0)
                {
                    var t = points[i % points.Length].transform;
                    position = t.position;
                    rotation = t.rotation;
                }
                player.TeleportRpc(position, rotation);
            }

            var game = PropHuntGameManager.Instance;
            float hide = game != null ? game.hideDuration : 20f;
            _hunterId.Value = hunter.OwnerClientId;
            _result.Value = ResultNone;
            _total.Value = players.Count - 1;
            _alive.Value = players.Count - 1;
            _phaseEnd.Value = NetworkManager.ServerTime.Time + hide;
            _phase.Value = (byte)RoundPhase.Hiding;
        }

        public void ServerPlayerJoined(NetworkPlayer player)
        {
            if (!IsServer) return;
            if (Phase != RoundPhase.ChoosingRole) player.ServerSetSpectator();
        }

        public void ServerHandleShot(NetworkPlayer shooter, Vector3 origin, Vector3 direction)
        {
            if (Phase != RoundPhase.Hunting) return;
            if (shooter.Role != NetworkPlayer.RoleHunter || !shooter.IsAliveFlag) return;
            var weapon = shooter.GetComponent<HunterController>();
            if (weapon == null) return;

            if (_nextShot.TryGetValue(shooter.OwnerClientId, out float next) && Time.time < next) return;
            _nextShot[shooter.OwnerClientId] = Time.time + weapon.fireCooldown * 0.8f;

            if (direction.sqrMagnitude < 0.5f) return;
            direction.Normalize();
            if (Vector3.Distance(origin, shooter.transform.position + Vector3.up * 1.5f) > 8f) return;

            var kind = weapon.CastShot(origin, direction, out Hider hider, out Vector3 end);
            byte fx = 0;
            if (kind == ShotKind.Hider && hider != null)
            {
                hider.TakeDamage(weapon.damage, shooter.DisplayName);
                var target = hider.GetComponent<NetworkPlayer>();
                if (target != null)
                {
                    target.ServerSetHiderHealth(hider.Health);
                    if (!hider.IsAlive) target.ServerSetAlive(false);
                }
                fx = (byte)(hider.IsAlive ? 1 : 2);
            }
            else if (kind == ShotKind.Penalty)
            {
                shooter.ServerAddHunterHealth(-weapon.wrongPropPenalty);
                fx = 3;
            }
            shooter.ShotFxRpc(end, fx);
        }

        /// <summary>End of round statistics computed by the host (RoundStats), sent to every player.</summary>
        public void ServerSendStats(byte[] slots, int[] finds, float[] closest, byte[] flags)
        {
            if (IsServer) StatsRpc(slots, finds, closest, flags);
        }

        [Rpc(SendTo.Everyone)]
        void StatsRpc(byte[] slots, int[] finds, float[] closest, byte[] flags)
        {
            if (RoundStats.Instance != null) RoundStats.Instance.ApplyNetwork(slots, finds, closest, flags);
        }

        [Rpc(SendTo.Everyone)]
        void NoticeRpc(string message) => PlayerDebugHUD.ShowMessage(message, 2.5f);
    }
}
