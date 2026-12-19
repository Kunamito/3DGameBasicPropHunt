using System.Collections.Generic;
using PropHunt.Grenades;
using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Net;
using PropHunt.Player;
using PropHunt.Ui;
using Unity.AI.Navigation;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PropHunt.Hunt
{
    public enum PlayerRole { Hunter, Hider }
    public enum RoundPhase { ChoosingRole, Hiding, Hunting, Over }

    /// <summary>
    /// Runs a Prop Hunt round:
    ///  0. ChoosingRole - menu: the player picks Hunter or Hider.
    ///  1. Hiding  - the hunter is frozen (and blinded if it is the player) while the hiders find a spot.
    ///  2. Hunting - the hunter has a limited time to find and shoot every hider.
    ///  3. Over    - hunter wins if every hider is eliminated (or the player hider is found),
    ///               hiders win on time out or if the hunter dies.
    /// Player as Hunter : the player shoots (HunterController), AI hiders hide (HiderBot).
    /// Player as Hider  : the player turns into a prop when idle (PropDisguise), an AI hunter (HunterBot) searches.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class PropHuntGameManager : MonoBehaviour
    {
        public static PropHuntGameManager Instance { get; private set; }

        [Header("Player")]
        public PlayerInputReader playerInput;
        public PlayerController playerMovement;
        public PlayerInteractor playerInteractor;
        [Tooltip("Used when the player is the hunter")]
        public HunterController playerHunter;
        [Tooltip("Used when the player is a hider (needs a PropDisguise on the player)")]
        public Hider playerHider;
        public ThirdPersonCamera cameraRig;

        [Header("AI")]
        [Tooltip("AI hunter, used when the player is a hider")]
        public HunterBot hunterBot;
        [Tooltip("Number of AI hunters (the scene hunter is cloned at startup)")]
        public int hunterBotCount = 2;
        [Tooltip("AI hiders. Filled automatically with every Hider of the scene (except the player) when empty")]
        public List<Hider> hiders = new();

        [Header("Round")]
        public bool showRoleMenu = true;
        public PlayerRole defaultRole = PlayerRole.Hunter;
        public float hideDuration = 20f;
        public float huntDuration = 180f;

        [Header("Navigation")]
        [Tooltip("Surface baked at startup so the AI can move on the current level")]
        public NavMeshSurface navSurface;
        public bool bakeNavMeshOnStart = true;

        public PlayerRole Role { get; private set; }
        public bool PlayerIsHunter => Role == PlayerRole.Hunter;
        // Unity "fake null" objects must not leak through the interface: compare with Unity's == first
        public IHunter ActiveHunter => OnlineSession
            ? _onlineHunter
            : PlayerIsHunter
                ? (playerHunter != null ? playerHunter : null)
                : (hunterBot != null ? hunterBot : null);
        public RoundPhase Phase { get; private set; }
        public float TimeLeft { get; private set; }
        public int HidersAlive { get; private set; }
        public int HidersTotal => OnlineSession ? _onlineTotal : _activeHiders.Count;
        public bool OnlineSession => MultiplayerManager.Instance != null && MultiplayerManager.Instance.IsOnlineSession;
        public bool IsOnlineHost => OnlineSession && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;
        public bool IsSpectating { get; private set; }
        public bool HunterWon { get; private set; }
        public bool PlayerWon => PlayerIsHunter ? HunterWon : !HunterWon;
        public string ResultMessage { get; private set; }

        /// <summary>Hiders of the current offline round (bots + the player when hiding).</summary>
        public IReadOnlyList<Hider> ActiveHiders => _activeHiders;

        readonly List<Hider> _activeHiders = new();
        IHunter _onlineHunter;
        int _onlineTotal;
        (RoundPhase, byte, bool) _onlineSignature = (RoundPhase.Over, 255, false);
        NetworkPlayer _spectateTarget;
        readonly List<HunterBot> _hunterBots = new();
        readonly Dictionary<Component, Pose> _spawns = new();

        void Awake()
        {
            Instance = this;
            if (GetComponent<RoundStats>() == null) gameObject.AddComponent<RoundStats>();
            if (cameraRig == null) cameraRig = FindAnyObjectByType<ThirdPersonCamera>();

            if (OnlineSession)
            {
                DisableBots();
                return;
            }

            if (playerMovement == null) playerMovement = FindAnyObjectByType<PlayerController>();
            if (playerMovement != null) BindPlayerObject(playerMovement.gameObject);
            if (hunterBot == null) hunterBot = FindAnyObjectByType<HunterBot>(FindObjectsInactive.Include);

            if (hiders.Count == 0)
                hiders.AddRange(FindObjectsByType<Hider>(FindObjectsInactive.Include));
            hiders.RemoveAll(h => h == null || h == playerHider);

            foreach (var h in hiders)
            {
                _spawns[h] = new Pose(h.transform.position, h.transform.rotation);
                h.Eliminated += OnHiderEliminated;
            }
            if (hunterBot != null)
            {
                _hunterBots.Add(hunterBot);
                for (int i = 1; i < hunterBotCount; i++)
                {
                    var t = hunterBot.transform;
                    var clone = Instantiate(hunterBot, t.position + t.right * (2f * i), t.rotation, t.parent);
                    clone.name = hunterBot.name + " " + (i + 1);
                    _hunterBots.Add(clone);
                }
                for (int i = 0; i < _hunterBots.Count; i++)
                {
                    var bot = _hunterBots[i];
                    bot.role = i % 2 == 0 ? HunterRole.Tracker : HunterRole.Sweeper;
                    _spawns[bot] = new Pose(bot.transform.position, bot.transform.rotation);
                    bot.Died += OnBotHunterDied;
                }
            }

            if (bakeNavMeshOnStart && navSurface != null) BakeNavMesh();
        }

        Pose SpawnPose(Component c)
        {
            if (_spawns.TryGetValue(c, out Pose pose)) return pose;
            pose = new Pose(c.transform.position, c.transform.rotation);
            _spawns[c] = pose;
            return pose;
        }

        void BindPlayerObject(GameObject p)
        {
            playerMovement = p.GetComponent<PlayerController>();
            playerInput = p.GetComponent<PlayerInputReader>();
            playerInteractor = p.GetComponent<PlayerInteractor>();
            playerHunter = p.GetComponent<HunterController>();
            playerHider = p.GetComponent<Hider>();
            if (playerMovement != null) _spawns[playerMovement] = new Pose(p.transform.position, p.transform.rotation);
            if (p.GetComponent<NoiseEmitter>() == null) p.AddComponent<NoiseEmitter>();
            if (p.GetComponent<TauntAbility>() == null) p.AddComponent<TauntAbility>();
            if (p.GetComponent<PropMorph>() == null) p.AddComponent<PropMorph>();
            if (p.GetComponent<GrenadeInventory>() == null) p.AddComponent<GrenadeInventory>();
            if (p.GetComponent<PauseMenu>() == null) p.AddComponent<PauseMenu>();
            var playerDisguise = p.GetComponent<PropDisguise>();
            if (playerDisguise != null) playerDisguise.manualMode = true;

            if (playerHider != null)
            {
                playerHider.Eliminated += OnHiderEliminated;
                playerHider.Damaged += OnPlayerHiderDamaged;
            }
            if (playerHunter != null) playerHunter.Died += OnHunterDied;
        }

        /// <summary>
        /// Spawn pose of a pawn/bot, registering its current pose if it was never recorded
        /// (e.g. player pawn bound after Awake, or session was online when Awake ran and
        /// returned early). Avoids KeyNotFoundException in StartRound.
        /// </summary>
        Pose GetSpawn(Component c)
        {
            if (!_spawns.TryGetValue(c, out Pose pose))
            {
                pose = new Pose(c.transform.position, c.transform.rotation);
                _spawns[c] = pose;
            }
            return pose;
        }

        void UnbindPlayerObject()
        {
            if (playerHider != null)
            {
                playerHider.Eliminated -= OnHiderEliminated;
                playerHider.Damaged -= OnPlayerHiderDamaged;
            }
            if (playerHunter != null) playerHunter.Died -= OnHunterDied;
        }

        public void BindLocalPlayer(GameObject p)
        {
            if (p == null) return;
            if (playerMovement != null && playerMovement.gameObject == p) return;
            UnbindPlayerObject();
            BindPlayerObject(p);
            if (cameraRig == null) cameraRig = FindAnyObjectByType<ThirdPersonCamera>();
            hiders.RemoveAll(h => h == null || h == playerHider);
            if (!OnlineSession && Phase == RoundPhase.ChoosingRole) SetPlayerFrozen(true);
        }

        void DisableBots()
        {
            foreach (var bot in FindObjectsByType<HiderBot>(FindObjectsInactive.Include)) bot.gameObject.SetActive(false);
            foreach (var bot in FindObjectsByType<HunterBot>(FindObjectsInactive.Include)) bot.gameObject.SetActive(false);
        }

        void BakeNavMesh()
        {
            var disabled = new List<Collider>();
            foreach (var door in FindObjectsByType<Door>(FindObjectsInactive.Include))
                foreach (var c in door.GetComponentsInChildren<Collider>())
                    if (c.enabled)
                    {
                        c.enabled = false;
                        disabled.Add(c);
                    }
            navSurface.BuildNavMesh();
            foreach (var c in disabled) c.enabled = true;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            foreach (var h in hiders) if (h != null) h.Eliminated -= OnHiderEliminated;
            UnbindPlayerObject();
            foreach (var bot in _hunterBots) if (bot != null) bot.Died -= OnBotHunterDied;
        }

        void Start()
        {
            if (OnlineSession) return;
            if (showRoleMenu) OpenRoleMenu();
            else ChooseRole(defaultRole);
        }

        void Update()
        {
            if (OnlineSession)
            {
                UpdateOnline();
                return;
            }

            switch (Phase)
            {
                case RoundPhase.ChoosingRole:
                    KeepCursorFree();
                    if (Pressed(Key.Digit1, Key.Numpad1) || PadPressed(g => g.buttonWest)) ChooseRole(PlayerRole.Hunter);
                    else if (Pressed(Key.Digit2, Key.Numpad2) || PadPressed(g => g.buttonNorth)) ChooseRole(PlayerRole.Hider);
                    return;

                case RoundPhase.Over:
                    KeepCursorFree();
                    if (playerInput != null && playerInput.InteractAction.WasPressedThisFrame()) Replay();
                    else if (Pressed(Key.R, Key.R) || PadPressed(g => g.buttonNorth)) OpenRoleMenu();
                    return;
            }

            TimeLeft -= Time.deltaTime;
            if (TimeLeft > 0f) return;

            if (Phase == RoundPhase.Hiding) BeginHunt();
            else EndRound(false, "Time's up! The props win.");
        }

        // ------------------------------------------------------------------ role menu

        public void OpenRoleMenu()
        {
            if (OnlineSession) return;
            Phase = RoundPhase.ChoosingRole;
            ResultMessage = null;
            SetPlayerFrozen(true);
            if (playerHunter != null) playerHunter.CanShoot = false;
            StopHunterBots();
            foreach (var h in hiders)
            {
                if (h == null) continue;
                if (h.Disguise != null) h.Disguise.allowDisguise = false;
                if (h.TryGetComponent(out HiderBot bot) && bot.isActiveAndEnabled) bot.StopMoving();
            }
            if (playerHider != null && playerHider.Disguise != null) playerHider.Disguise.allowDisguise = false;
            SetCursorLocked(false);
        }

        public void ChooseRole(PlayerRole role)
        {
            if (OnlineSession) return;
            Role = role;
            ApplyRole();
            StartRound();
        }

        /// <summary>Plays another round with the same role.</summary>
        public void Replay()
        {
            if (OnlineSession)
            {
                if (PropHuntNetGame.Instance != null) PropHuntNetGame.Instance.RequestStartRound();
                return;
            }
            StartRound();
        }

        void ApplyRole()
        {
            bool hunterMode = PlayerIsHunter;
            if (playerHunter != null) playerHunter.enabled = hunterMode;
            if (playerHider != null)
            {
                playerHider.enabled = !hunterMode;
                if (playerHider.Disguise != null) playerHider.Disguise.enabled = !hunterMode;
            }
            foreach (var bot in _hunterBots) if (bot != null) bot.gameObject.SetActive(!hunterMode);

            _activeHiders.Clear();
            foreach (var h in hiders) if (h != null) _activeHiders.Add(h);
            if (!hunterMode && playerHider != null) _activeHiders.Add(playerHider);
        }

        // ------------------------------------------------------------------ round flow

        public void StartRound()
        {
            Phase = RoundPhase.Hiding;
            TimeLeft = hideDuration;
            ResultMessage = null;
            SetCursorLocked(true);

            // Player back to spawn, with a full stock of grenades
            if (playerMovement != null) TeleportPlayer(GetSpawn(playerMovement));
            if (playerMovement != null && playerMovement.TryGetComponent(out GrenadeInventory grenades)) grenades.ResetCounts();
            if (playerHider != null)
            {
                playerHider.ResetHider();
                if (playerHider.Disguise != null) { playerHider.Disguise.ResetState(); playerHider.Disguise.allowDisguise = true; }
            }

            // Hunter: frozen during the hiding phase
            IHunter hunter = ActiveHunter;
            if (hunter != null) { hunter.ResetHunter(); hunter.CanShoot = false; }
            if (PlayerIsHunter) SetPlayerFrozen(true);
            else
            {
                SetPlayerFrozen(false);
                HunterIntel.Clear();
                foreach (var bot in _hunterBots)
                {
                    if (bot == null) continue;
                    Pose p = GetSpawn(bot);
                    bot.BeginRound(p.position, p.rotation, transform.position, _activeHiders);
                }
            }

            // AI hiders run to a hiding spot
            HidersAlive = 0;
            foreach (var h in _activeHiders)
            {
                HidersAlive++;
                if (h == playerHider) continue;
                Pose spawn = GetSpawn(h);
                h.gameObject.SetActive(true);
                h.ResetHider();
                if (h.Disguise != null) { h.Disguise.ResetState(); h.Disguise.allowDisguise = true; }

                if (h.TryGetComponent(out HiderBot bot))
                    bot.BeginRound(spawn.position, spawn.rotation, hunter?.transform, transform.position);
                else
                    h.transform.SetPositionAndRotation(spawn.position, spawn.rotation);
            }

            PlayerDebugHUD.ShowMessage(PlayerIsHunter ? "The props are hiding..." : "Hide! Aim at an object and transform.", 2.5f);
        }

        void BeginHunt()
        {
            Phase = RoundPhase.Hunting;
            TimeLeft = huntDuration;
            SetPlayerFrozen(false);
            if (ActiveHunter != null) ActiveHunter.CanShoot = true;
            if (!PlayerIsHunter)
                foreach (var bot in _hunterBots)
                    if (bot != null && bot.isActiveAndEnabled) bot.Activate();
            PlayerDebugHUD.ShowMessage(PlayerIsHunter ? "Your turn: find the props!" : "The hunter is coming... stay still!", 2.5f);
        }

        void EndRound(bool hunterWon, string message)
        {
            if (Phase == RoundPhase.Over) return;
            Phase = RoundPhase.Over;
            TimeLeft = 0f;
            HunterWon = hunterWon;
            ResultMessage = message;
            if (ActiveHunter != null) ActiveHunter.CanShoot = false;
            StopHunterBots();
            foreach (var h in hiders)
                if (h != null && h.TryGetComponent(out HiderBot bot) && bot.isActiveAndEnabled) bot.StopMoving();
            SetCursorLocked(false);
        }

        void OnHiderEliminated(Hider hider)
        {
            if (OnlineSession) return;
            if (hider == playerHider)
            {
                // Keep the player in the scene (the camera follows it), the round is lost
                if (playerHider.Disguise != null) playerHider.Disguise.Reveal();
                EndRound(true, "The hunter found you! You lost.");
                return;
            }

            hider.gameObject.SetActive(false);
            HidersAlive = Mathf.Max(0, HidersAlive - 1);
            if (Phase != RoundPhase.Hunting) return;

            if (HidersAlive == 0)
                EndRound(true, "All props were found! The hunter wins.");
            else if (!PlayerIsHunter)
                PlayerDebugHUD.ShowMessage($"Another prop was eliminated ({HidersAlive} left)", 2f);
        }

        /// <summary>Player as a hider, already disguised: switch to another prop of the list.</summary>
        void OnPlayerHiderDamaged(Hider hider, float amount)
        {
            if (hider.IsAlive) PlayerDebugHUD.ShowMessage($"The hunter hit you! ({hider.Health:0} HP)", 1.5f);
        }

        void StopHunterBots()
        {
            foreach (var bot in _hunterBots)
                if (bot != null && bot.isActiveAndEnabled) bot.Stop();
        }

        void OnBotHunterDied()
        {
            if (Phase != RoundPhase.Hunting) return;
            foreach (var bot in _hunterBots)
                if (bot != null && bot.gameObject.activeSelf && bot.IsAlive) return;
            EndRound(false, "The hunters ran out of health shooting at objects! The props win.");
        }

        void OnHunterDied()
        {
            if (OnlineSession) return;
            if (Phase != RoundPhase.Hunting) return;
            EndRound(false, PlayerIsHunter
                ? "You lost all your health. The props win."
                : "The hunter ran out of health shooting at objects! The props win.");
        }

        // ------------------------------------------------------------------ online

        public void SetOnlineState(RoundPhase phase, float timeLeft, int alive, int total, IHunter hunter,
            PlayerRole role, bool spectating, bool hunterWon, string message)
        {
            Phase = phase;
            TimeLeft = timeLeft;
            HidersAlive = alive;
            _onlineTotal = total;
            _onlineHunter = hunter;
            Role = role;
            IsSpectating = spectating;
            HunterWon = hunterWon;
            ResultMessage = message;
        }

        void UpdateOnline()
        {
            var local = NetworkPlayer.Local;
            if (local == null || playerMovement == null) return;

            var signature = (Phase, local.Role, local.IsAliveFlag);
            if (signature != _onlineSignature)
            {
                _onlineSignature = signature;
                ApplyOnlineLocalState(local);
            }

            if (IsSpectating) UpdateSpectate();

            if (Phase != RoundPhase.Over && Pressed(Key.Tab, Key.Tab)) ToggleOnlineCursor(local);

            if (Phase == RoundPhase.ChoosingRole)
            {
                if (IsOnlineHost && (Pressed(Key.Enter, Key.NumpadEnter) || PadPressed(g => g.startButton))) Replay();
            }
            else if (Phase == RoundPhase.Over)
            {
                KeepCursorFree();
                if (IsOnlineHost && playerInput != null && playerInput.InteractAction.WasPressedThisFrame()) Replay();
            }
        }

        void ApplyOnlineLocalState(NetworkPlayer local)
        {
            bool hunter = local.Role == NetworkPlayer.RoleHunter;
            bool hider = local.Role == NetworkPlayer.RoleHider;
            bool alive = local.IsAliveFlag;
            RoundPhase phase = Phase;

            bool canAct = alive && !IsSpectating &&
                          (phase == RoundPhase.ChoosingRole || phase == RoundPhase.Hunting || (phase == RoundPhase.Hiding && !hunter));
            SetPlayerFrozen(!canAct);

            if (playerHunter != null)
            {
                playerHunter.enabled = hunter && alive;
                playerHunter.CanShoot = hunter && alive && phase == RoundPhase.Hunting;
            }
            if (playerHider != null)
            {
                playerHider.enabled = !hunter;
                var disguise = playerHider.Disguise;
                if (disguise != null)
                {
                    bool active = hider && alive && (phase == RoundPhase.Hiding || phase == RoundPhase.Hunting);
                    disguise.enabled = active;
                    disguise.allowDisguise = active;
                    if (phase == RoundPhase.Hiding) disguise.ResetState();
                }
            }

            if (IsSpectating) _spectateTarget = null;
            else local.RebindCamera();
            SetCursorLocked(phase != RoundPhase.Over && phase != RoundPhase.ChoosingRole);

            if (phase == RoundPhase.Hiding)
                PlayerDebugHUD.ShowMessage(hunter ? "The props are hiding..." : "Hide! Aim at an object and transform.", 2.5f);
            else if (phase == RoundPhase.Hunting)
                PlayerDebugHUD.ShowMessage(hunter ? "Your turn: find the props!" : "The hunter is coming... stay still!", 2.5f);
        }

        void UpdateSpectate()
        {
            if (cameraRig == null || playerInput == null) return;

            bool next = playerInput.InteractAction.WasPressedThisFrame() || playerInput.ThrowAction.WasPressedThisFrame();
            if (_spectateTarget != null && _spectateTarget.IsAliveFlag && !next) return;

            var target = NextSpectateTarget(_spectateTarget);
            if (target == null || target == _spectateTarget) return;
            _spectateTarget = target;
            cameraRig.SetTarget(target.transform, playerInput);
        }

        static NetworkPlayer NextSpectateTarget(NetworkPlayer current)
        {
            var candidates = new List<NetworkPlayer>();
            foreach (var p in NetworkPlayer.All)
                if (p != null && !p.IsOwner && p.IsAliveFlag) candidates.Add(p);
            if (candidates.Count == 0) return null;
            int index = current != null ? candidates.IndexOf(current) : -1;
            return candidates[(index + 1) % candidates.Count];
        }

        // ------------------------------------------------------------------ helpers

        void SetPlayerFrozen(bool frozen)
        {
            if (playerMovement != null) playerMovement.enabled = !frozen;
            if (playerInteractor != null) playerInteractor.enabled = !frozen;
        }

        void SetCursorLocked(bool locked)
        {
            if (cameraRig != null) cameraRig.SetCursorLock(locked);
            else
            {
                Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !locked;
            }
        }

        // The camera locks the cursor in its Start(): free it again while a menu is shown
        void KeepCursorFree()
        {
            if (Cursor.lockState != CursorLockMode.None) SetCursorLocked(false);
        }

        void ToggleOnlineCursor(NetworkPlayer local)
        {
            var debugHud = local.GetComponent<PlayerDebugHUD>();
            if (debugHud != null && debugHud.isActiveAndEnabled) return;
            SetCursorLocked(Cursor.lockState != CursorLockMode.Locked);
        }

        void TeleportPlayer(Pose pose)
        {
            var t = playerMovement.transform;
            var cc = t.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            t.SetPositionAndRotation(pose.position, pose.rotation);
            if (cc != null) cc.enabled = true;
        }

        static bool Pressed(Key a, Key b)
        {
            var k = Keyboard.current;
            return k != null && (k[a].wasPressedThisFrame || k[b].wasPressedThisFrame);
        }

        static bool PadPressed(System.Func<Gamepad, UnityEngine.InputSystem.Controls.ButtonControl> button)
        {
            var g = Gamepad.current;
            return g != null && button(g).wasPressedThisFrame;
        }
    }
}
