using System.Collections.Generic;
using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Player;
using PropHunt.Ui;
using Unity.AI.Navigation;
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
        public IHunter ActiveHunter => PlayerIsHunter
            ? (playerHunter != null ? playerHunter : null)
            : (hunterBot != null ? hunterBot : null);
        public RoundPhase Phase { get; private set; }
        public float TimeLeft { get; private set; }
        public int HidersAlive { get; private set; }
        public int HidersTotal => _activeHiders.Count;
        public bool HunterWon { get; private set; }
        public bool PlayerWon => PlayerIsHunter ? HunterWon : !HunterWon;
        public string ResultMessage { get; private set; }

        readonly List<Hider> _activeHiders = new();
        readonly List<HunterBot> _hunterBots = new();
        readonly Dictionary<Component, Pose> _spawns = new();

        void Awake()
        {
            Instance = this;

            if (playerMovement == null) playerMovement = FindAnyObjectByType<PlayerController>();
            if (playerMovement != null)
            {
                var p = playerMovement.gameObject;
                if (playerInput == null) playerInput = p.GetComponent<PlayerInputReader>();
                if (playerInteractor == null) playerInteractor = p.GetComponent<PlayerInteractor>();
                if (playerHunter == null) playerHunter = p.GetComponent<HunterController>();
                if (playerHider == null) playerHider = p.GetComponent<Hider>();
                _spawns[playerMovement] = new Pose(p.transform.position, p.transform.rotation);
                if (p.GetComponent<NoiseEmitter>() == null) p.AddComponent<NoiseEmitter>();
                if (p.GetComponent<TauntAbility>() == null) p.AddComponent<TauntAbility>();
            }
            if (cameraRig == null) cameraRig = FindAnyObjectByType<ThirdPersonCamera>();
            if (hunterBot == null) hunterBot = FindAnyObjectByType<HunterBot>(FindObjectsInactive.Include);

            if (hiders.Count == 0)
                hiders.AddRange(FindObjectsByType<Hider>(FindObjectsInactive.Include));
            hiders.RemoveAll(h => h == null || h == playerHider);

            foreach (var h in hiders)
            {
                _spawns[h] = new Pose(h.transform.position, h.transform.rotation);
                h.Eliminated += OnHiderEliminated;
            }
            if (playerHider != null)
            {
                playerHider.Eliminated += OnHiderEliminated;
                playerHider.Damaged += OnPlayerHiderDamaged;
            }
            if (playerHunter != null) playerHunter.Died += OnHunterDied;
            if (playerInput != null) playerInput.ChangePropPressed += OnChangePropPressed;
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
                foreach (var bot in _hunterBots)
                {
                    _spawns[bot] = new Pose(bot.transform.position, bot.transform.rotation);
                    bot.Died += OnBotHunterDied;
                }
            }

            if (bakeNavMeshOnStart && navSurface != null) BakeNavMesh();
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
            if (playerHider != null)
            {
                playerHider.Eliminated -= OnHiderEliminated;
                playerHider.Damaged -= OnPlayerHiderDamaged;
            }
            if (playerHunter != null) playerHunter.Died -= OnHunterDied;
            if (playerInput != null) playerInput.ChangePropPressed -= OnChangePropPressed;
            foreach (var bot in _hunterBots) if (bot != null) bot.Died -= OnBotHunterDied;
        }

        void Start()
        {
            if (showRoleMenu) OpenRoleMenu();
            else ChooseRole(defaultRole);
        }

        void Update()
        {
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
            else EndRound(false, "Temps écoulé ! Les props ont gagné.");
        }

        // ------------------------------------------------------------------ role menu

        public void OpenRoleMenu()
        {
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
            Role = role;
            ApplyRole();
            StartRound();
        }

        /// <summary>Plays another round with the same role.</summary>
        public void Replay() => StartRound();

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

            // Player back to spawn
            if (playerMovement != null) TeleportPlayer(_spawns[playerMovement]);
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
                    Pose p = _spawns[bot];
                    bot.BeginRound(p.position, p.rotation, transform.position, _activeHiders);
                }
            }

            // AI hiders run to a hiding spot
            HidersAlive = 0;
            foreach (var h in _activeHiders)
            {
                HidersAlive++;
                if (h == playerHider) continue;
                Pose spawn = _spawns[h];
                h.gameObject.SetActive(true);
                h.ResetHider();
                if (h.Disguise != null) { h.Disguise.ResetState(); h.Disguise.allowDisguise = true; }

                if (h.TryGetComponent(out HiderBot bot))
                    bot.BeginRound(spawn.position, spawn.rotation, hunter?.transform, transform.position);
                else
                    h.transform.SetPositionAndRotation(spawn.position, spawn.rotation);
            }

            PlayerDebugHUD.ShowMessage(PlayerIsHunter ? "Les props se cachent..." : "Cache-toi ! Reste immobile pour te transformer.", 2.5f);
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
            PlayerDebugHUD.ShowMessage(PlayerIsHunter ? "À toi de jouer : trouve les props !" : "Le chasseur arrive... ne bouge plus !", 2.5f);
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
            if (hider == playerHider)
            {
                // Keep the player in the scene (the camera follows it), the round is lost
                if (playerHider.Disguise != null) playerHider.Disguise.Reveal();
                EndRound(true, "Le chasseur t'a trouvé ! Tu as perdu.");
                return;
            }

            hider.gameObject.SetActive(false);
            HidersAlive = Mathf.Max(0, HidersAlive - 1);
            if (Phase != RoundPhase.Hunting) return;

            if (HidersAlive == 0)
                EndRound(true, "Tous les props ont été trouvés ! Le chasseur gagne.");
            else if (!PlayerIsHunter)
                PlayerDebugHUD.ShowMessage($"Un autre prop a été éliminé ({HidersAlive} restants)", 2f);
        }

        /// <summary>Player as a hider, already disguised: switch to another prop of the list.</summary>
        void OnChangePropPressed()
        {
            if (PlayerIsHunter || playerHider == null || !playerHider.IsAlive) return;
            if (Phase != RoundPhase.Hiding && Phase != RoundPhase.Hunting) return;
            var disguise = playerHider.Disguise;
            if (disguise == null || !disguise.enabled) return;

            if (!disguise.IsDisguised)
                PlayerDebugHUD.ShowMessage("Transforme-toi d'abord (reste immobile)", 1.5f);
            else if (disguise.ChangeProp())
                PlayerDebugHUD.ShowMessage($"Tu es maintenant : {disguise.CurrentProp.displayName}", 1.2f);
        }

        void OnPlayerHiderDamaged(Hider hider, float amount)
        {
            if (hider.IsAlive) PlayerDebugHUD.ShowMessage($"Le chasseur t'a touché ! ({hider.Health:0} PV)", 1.5f);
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
            EndRound(false, "Les chasseurs se sont épuisés à tirer sur des objets ! Les props gagnent.");
        }

        void OnHunterDied()
        {
            if (Phase != RoundPhase.Hunting) return;
            EndRound(false, PlayerIsHunter
                ? "Tu as perdu toute ta vie. Les props ont gagné."
                : "Le chasseur s'est épuisé à tirer sur des objets ! Les props gagnent.");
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
