using System.Collections.Generic;
using PropHunt.Hunt;
using PropHunt.Interaction;
using PropHunt.Net;
using UnityEngine;

namespace PropHunt.Ui
{
    /// <summary>
    /// IMGUI HUD of Prop Hunt: role menu, phase, timer, found / remaining props, health,
    /// disguise status (as a hider), black screen (as the hunter during the hiding phase),
    /// event feed, hit marker, damage flash, last-seconds countdown, phase banner,
    /// spectator message and end screen.
    ///
    /// Everything new is detected automatically by polling the PropHuntGameManager
    /// (no change needed elsewhere). Optional hooks for other scripts:
    ///   PropHuntHUD.PushFeed("...");  PropHuntHUD.ShowHitMarker();  PropHuntHUD.ShowDamageFlash();
    /// </summary>
    public class PropHuntHUD : MonoBehaviour
    {
        public PropHuntGameManager game;

        [Header("Options")]
        public float lowTimeThreshold = 30f;   // timer turns orange
        public float countdownThreshold = 10f; // timer blinks red + big countdown
        public int maxFeedLines = 5;
        public float feedLifetime = 4f;

        GUIStyle _panel, _big, _title, _small, _button, _feedStyle, _huge;

        // ---- static API (optional hooks)
        class FeedLine { public string text; public float until; }
        static readonly List<FeedLine> _feed = new List<FeedLine>();
        static float _hitMarkerUntil;
        static float _damageFlashUntil;

        public static void PushFeed(string msg, float lifetime = 4f)
        {
            _feed.Add(new FeedLine { text = msg, until = Time.time + lifetime });
        }
        public static void ShowHitMarker(float duration = 0.25f) => _hitMarkerUntil = Time.time + duration;
        public static void ShowDamageFlash(float duration = 0.4f) => _damageFlashUntil = Time.time + duration;

        // ---- tracking state
        bool _phaseInit;
        RoundPhase _lastPhase;
        TauntAbility _taunt;
        PropMorph _morph;
        Hider _pokeWatched;
        public static int CrosshairFrame = -10;
        int _lastAlive = -1;
        float _lastHealth = -1f;
        float _maxHealth;
        string _bannerText;
        float _bannerUntil;
        string _damageText;
        readonly List<Door> _doors = new List<Door>();
        float _nextDoorScan;
        float _damageTextUntil;

        static int _epoch;
        int _builtEpoch = -1;
        int _loggedEpoch = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _epoch++;
            _feed.Clear();
            _hitMarkerUntil = 0f;
            _damageFlashUntil = 0f;
        }

        bool StylesValid()
        {
            try
            {
                return _panel != null && _big != null && _title != null && _small != null && _button != null && _feedStyle != null && _huge != null
                    && _small.fontSize == 16 && _small.alignment == TextAnchor.MiddleCenter
                    && _button.fontSize == 18 && _button.wordWrap && _title.fontSize == 52;
            }
            catch
            {
                return false;
            }
        }

        void InitStyles()
        {
            if (_builtEpoch == _epoch && StylesValid()) return;
            bool rebuilt = _panel != null;
            _panel = new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.MiddleCenter, richText = true };
            _big = new GUIStyle(GUI.skin.label) { fontSize = 30, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, richText = true, wordWrap = true };
            _title = new GUIStyle(_big) { fontSize = 52 };
            _huge = new GUIStyle(_big) { fontSize = 96 };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter, richText = true, wordWrap = true };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 18, richText = true, wordWrap = true, alignment = TextAnchor.MiddleCenter };
            _feedStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleRight, richText = true };
            _builtEpoch = _epoch;
            if (rebuilt) Debug.LogWarning("[HUD] styles were stale and have been rebuilt");
        }

        void LogDrawState()
        {
            _loggedEpoch = _epoch;
            var skin = GUI.skin;
            Debug.Log("[HUD] draw state: enabled=" + GUI.enabled + " color=" + GUI.color + " content=" + GUI.contentColor + " background=" + GUI.backgroundColor +
                      " identity=" + GUI.matrix.isIdentity + " skin=" + (skin != null ? skin.name : "null") +
                      " small=" + _small.fontSize + "/" + _small.alignment + "/" + _small.wordWrap +
                      " button=" + _button.fontSize + "/" + _button.alignment + "/" + _button.wordWrap + "/bg=" + (_button.normal.background != null) +
                      " skinButtonBg=" + (skin != null && skin.button.normal.background != null) +
                      " skinLabel=" + (skin != null ? skin.label.fontSize + "/" + skin.label.normal.textColor : "null") +
                      " font=" + (skin != null && skin.font != null ? skin.font.name : "default") +
                      " dpi=" + Screen.dpi + " screen=" + Screen.width + "x" + Screen.height);
        }

        // ------------------------------------------------------------------ tracking (once per frame)

        void Update()
        {
            if (game == null) game = PropHuntGameManager.Instance;
            if (game == null) return;

            TrackPhase();
            TrackHiders();
            TrackHealth();
            TrackPoke();

            _feed.RemoveAll(f => Time.time > f.until);
            while (_feed.Count > maxFeedLines) _feed.RemoveAt(0);
        }

        void TrackPhase()
        {
            if (_phaseInit && game.Phase == _lastPhase) return;
            _phaseInit = true;
            _lastPhase = game.Phase;

            if (game.Phase == RoundPhase.ChoosingRole || game.Phase == RoundPhase.Hiding)
            {
                _lastAlive = -1; _lastHealth = -1f; _maxHealth = 0f;
                _feed.Clear();
            }

            if (game.Phase == RoundPhase.Hiding && !game.PlayerIsHunter) Announce("HIDE!");
            else if (game.Phase == RoundPhase.Hunting) Announce(game.PlayerIsHunter ? "THE HUNT BEGINS!" : "THE HUNTER IS COMING!");
        }

        void TrackHiders()
        {
            if (game.Phase != RoundPhase.Hunting) return;
            int alive = game.HidersAlive;
            if (_lastAlive >= 0 && alive < _lastAlive)
            {
                int found = game.HidersTotal - alive;
                PushFeed($"<color=#FFD36B>Prop found!</color>  ({found}/{game.HidersTotal})", feedLifetime);
                if (game.PlayerIsHunter) ShowHitMarker();
            }
            _lastAlive = alive;
        }

        void TrackHealth()
        {
            if (game.Phase != RoundPhase.Hunting && game.Phase != RoundPhase.Hiding) return;
            float cur = GetMyHealth();
            if (cur < 0f) return;

            _maxHealth = Mathf.Max(_maxHealth, cur);
            if (_lastHealth >= 0f && cur < _lastHealth - 0.01f)
            {
                ShowDamageFlash();
                _damageText = $"-{_lastHealth - cur:0}";
                _damageTextUntil = Time.time + 1f;
                if (game.PlayerIsHunter) PushFeed("<color=#FF7070>Wrong object!</color>", feedLifetime);
                else if (cur <= 0f) PushFeed("<color=#FF7070>You were found!</color>", feedLifetime);
            }
            _lastHealth = cur;
        }

        void TrackPoke()
        {
            Hider me = game.playerHider;
            if (me == _pokeWatched) return;
            if (_pokeWatched != null) _pokeWatched.Poked -= OnPlayerPoked;
            _pokeWatched = me;
            if (me != null) me.Poked += OnPlayerPoked;
        }

        void OnPlayerPoked(Hider hider)
        {
            ShowDamageFlash(0.2f);
            PushFeed("<color=#FFB347>A hunter hit you!</color>", feedLifetime);
            PlayerDebugHUD.ShowMessage("A hunter hit you! Run!", 2f);
        }

        void OnDestroy()
        {
            if (_pokeWatched != null) _pokeWatched.Poked -= OnPlayerPoked;
        }

        void Announce(string text, float duration = 2.5f)
        {
            _bannerText = text;
            _bannerUntil = Time.time + duration;
        }

        float GetMyHealth()
        {
            if (game.PlayerIsHunter) return game.ActiveHunter != null ? game.ActiveHunter.Health : -1f;
            return game.playerHider != null ? game.playerHider.Health : -1f;
        }

        // ------------------------------------------------------------------ OnGUI

        void OnGUI()
        {
            if (game == null) game = PropHuntGameManager.Instance;
            if (game == null) return;
            InitStyles();
            if (_loggedEpoch != _epoch && Event.current.type == EventType.Repaint) LogDrawState();
            GUI.depth = -10; // above the debug HUD

            switch (game.Phase)
            {
                case RoundPhase.ChoosingRole:
                    if (game.OnlineSession) DrawLobby();
                    else DrawRoleMenu();
                    DrawQualityButton();
                    break;
                case RoundPhase.Hiding:
                    DrawHiding();
                    DrawOverlays();
                    break;
                case RoundPhase.Hunting:
                    DrawDamageFlash();
                    DrawTopBar();
                    DrawHunting();
                    DrawHealthBar();
                    DrawOverlays();
                    break;
                case RoundPhase.Over:
                    DrawTopBar();
                    DrawHealthBar();
                    DrawEnd();
                    break;
            }

            if (game.Phase == RoundPhase.Hiding || game.Phase == RoundPhase.Hunting) DrawDoorHint();
        }

        void DrawDoorHint()
        {
            var player = game.playerMovement;
            if (player == null || !player.isActiveAndEnabled || game.IsSpectating || UiBlock.Active) return;

            if (Time.time >= _nextDoorScan)
            {
                _nextDoorScan = Time.time + 2f;
                _doors.Clear();
                _doors.AddRange(FindObjectsByType<Door>());
            }

            Vector3 position = player.transform.position + Vector3.up;
            Door nearest = null;
            float best = 2.5f;
            foreach (var door in _doors)
            {
                if (door == null) continue;
                var collider = door.GetComponentInChildren<Collider>();
                Vector3 point = collider != null ? collider.bounds.ClosestPoint(position) : door.transform.position;
                float distance = Vector3.Distance(point, position);
                if (distance < best) { best = distance; nearest = door; }
            }
            if (nearest == null) return;

            var input = game.playerInput;
            bool pad = input != null && input.CurrentDevice == "Gamepad";
            string key = input != null ? input.GetBindingLabel(input.InteractAction, pad) : "E";
            string text = nearest.locked
                ? "This door is locked (use the button)"
                : $"Press <color=#7CFC7C>[{key}]</color> to {(nearest.IsOpen ? "close" : "open")} the door";

            float w = Screen.width, h = Screen.height;
            Fill(new Rect(w / 2f - 210, h * 0.68f, 420, 36), new Color(0f, 0f, 0f, 0.6f));
            GUI.Label(new Rect(w / 2f - 210, h * 0.68f + 5, 420, 28), text, _small);
        }

        // ------------------------------------------------------------------ screens

        void DrawLobby()
        {
            float w = Screen.width, h = Screen.height;
            float top = h * 0.08f;
            Fill(new Rect(0, top, w, 200), new Color(0f, 0f, 0f, 0.55f));
            GUI.Label(new Rect(0, top + 8, w, 50), "PROP HUNT", _title);
            var mp = MultiplayerManager.Instance;
            string code = mp != null ? mp.SessionCode : "";
            int count = NetworkPlayer.All.Count;
            GUI.Label(new Rect(0, top + 62, w, 28), $"Game code: <b>{code}</b>   |   Players: {count}", _small);
            string hint;
            if (!game.IsOnlineHost) hint = "Waiting for the host...";
            else if (count < 2) hint = "Waiting for at least 2 players...";
            else hint = "<b>[Enter]</b> to start the round (the hunter is picked at random)   -   [Tab] toggles mouse look";
            GUI.Label(new Rect(0, top + 98, w, 30), hint, _small);
            if (game.IsOnlineHost && count >= 2 && GUI.Button(new Rect(w / 2f - 130, top + 138, 260, 44), "Start round", _button))
                game.Replay();
        }

        void DrawSpectatorBar()
        {
            float w = Screen.width, h = Screen.height;
            Fill(new Rect(0, h - 120, w, 70), new Color(0f, 0f, 0f, 0.6f));
            GUI.Label(new Rect(0, h - 115, w, 36), "<color=#FF7070>You are spectating</color>", _big);
            GUI.Label(new Rect(0, h - 80, w, 24), "[E] or [Click]: next player", _small);
        }

        void DrawQualityButton()
        {
            if (GraphicsQuality.Instance == null) return;
            string label = GraphicsQuality.IsHigh ? "Quality: <b>High</b>" : "Quality: <b>Low</b>";
            if (GUI.Button(new Rect(Screen.width - 230, Screen.height - 70, 210, 44), label, _button))
                GraphicsQuality.Toggle();
        }

        void DrawRoleMenu()
        {
            float w = Screen.width, h = Screen.height;
            Fill(new Rect(0, 0, w, h), new Color(0.05f, 0.06f, 0.09f, 0.92f));
            GUI.Label(new Rect(0, h * 0.14f, w, 70), "PROP HUNT", _title);
            GUI.Label(new Rect(0, h * 0.14f + 70, w, 30), "Choose your role", _small);

            float bw = 320, bh = 170, gap = 40, y = h * 0.38f;
            float x = (w - bw * 2 - gap) / 2f;
            if (GUI.Button(new Rect(x, y, bw, bh),
                    "<size=26><b>HUNTER</b></size>\n\nFind and eliminate the hidden props.\nCareful: shooting a real object costs health.\n\n<color=#bbbbbb>[1] or [X]</color>", _button))
                game.ChooseRole(PlayerRole.Hunter);
            if (GUI.Button(new Rect(x + bw + gap, y, bw, bh),
                    "<size=26><b>HIDER</b></size>\n\nTurn into the object you aim at and escape the hunter.\n\n<color=#bbbbbb>[2] or [Y]</color>", _button))
                game.ChooseRole(PlayerRole.Hider);

            DrawDifficultySelector(y + bh + 46f);
        }

        void DrawDifficultySelector(float y)
        {
            float w = Screen.width;
            int count = AIDifficulty.Count;
            float bw = 150f, bh = 42f, gap = 12f;
            float total = bw * count + gap * (count - 1);
            float x = (w - total) / 2f;

            GUI.Label(new Rect(0, y - 34f, w, 28f), "AI difficulty", _small);
            for (int i = 0; i < count; i++)
            {
                bool selected = AIDifficulty.Index == i;
                string label = AIDifficulty.Table.presets[i].label;
                if (selected) label = "<b><color=#FFD36B>" + label + "</color></b>";
                if (GUI.Button(new Rect(x + i * (bw + gap), y, bw, bh), label, _button)) AIDifficulty.Index = i;
            }
        }

        void DrawHiding()
        {
            float w = Screen.width, h = Screen.height;
            int t = Mathf.CeilToInt(game.TimeLeft);
            if (game.PlayerIsHunter)
            {
                // Blindfold: the hunter cannot see where the props go
                Fill(new Rect(0, 0, w, h), Color.black);
                GUI.Label(new Rect(0, h * 0.4f, w, 50), "The props are hiding...", _big);
                GUI.Label(new Rect(0, h * 0.4f + 50, w, 30), $"The hunt starts in {t} s", _small);
                return;
            }

            if (game.IsSpectating)
            {
                DrawSpectatorBar();
                return;
            }

            Fill(new Rect(0, 50, w, 80), new Color(0f, 0f, 0f, 0.5f));
            GUI.Label(new Rect(0, 55, w, 40), $"Hide! The hunter arrives in {t} s", _big);
            GUI.Label(new Rect(0, 95, w, 30), "Aim at an object to transform, then hide", _small);
            DrawDisguiseStatus();
        }

        // Top bar: [Found]  [Timer]  [Remaining]  + pips + health line
        void DrawTopBar()
        {
            float cx = Screen.width / 2f;
            int total = game.HidersTotal;
            int alive = game.HidersAlive;
            int found = Mathf.Clamp(total - alive, 0, total);

            string phase = game.Phase == RoundPhase.Hunting ? "HUNT" : "ROUND OVER";
            GUI.Box(new Rect(cx - 90, 10, 180, 52),
                $"<size=12>{phase}</size>\n<size=26><b><color={TimerColor()}>{FormatTime(game.TimeLeft)}</color></b></size>", _panel);
            GUI.Box(new Rect(cx - 300, 10, 200, 52),
                $"<size=12>FOUND</size>\n<size=24><b><color=#FFD36B>{found}</color></b></size> / {total}", _panel);
            GUI.Box(new Rect(cx + 100, 10, 200, 52),
                $"<size=12>REMAINING</size>\n<size=24><b><color=#7CFC7C>{alive}</color></b></size>", _panel);

            // One pip per prop: red = found, green = still hidden
            if (total > 0 && total <= 24)
            {
                float pw = 14, pg = 6;
                float x = cx - (total * pw + (total - 1) * pg) / 2f;
                for (int i = 0; i < total; i++)
                {
                    Color c = i < found ? new Color(0.9f, 0.3f, 0.3f, 0.95f) : new Color(0.4f, 0.9f, 0.4f, 0.95f);
                    Fill(new Rect(x + i * (pw + pg), 68, pw, 14), c);
                }
            }

            string health;
            if (game.PlayerIsHunter)
                health = $"Health: <b>{HunterHealth()}</b>";
            else
            {
                var me = game.playerHider;
                health = $"Your health: <b>{(me != null ? me.Health : 0):0}</b>   |   Hunter: <b>{HunterHealth()}</b> HP";
            }
            GUI.Label(new Rect(cx - 300, 84, 600, 24), health, _small);
        }

        void DrawHunting()
        {
            float w = Screen.width, h = Screen.height;
            if (game.PlayerIsHunter)
            {
                DrawCrosshair(false);
                GUI.Label(new Rect(0, h - 60, w, 24), "[Left click / RT] Shoot   -   careful: shooting a real object costs health", _small);
                return;
            }

            if (game.IsSpectating)
            {
                DrawSpectatorBar();
                return;
            }

            // Hider already found -> spectator message
            if (game.playerHider != null && game.playerHider.Health <= 0f)
            {
                Fill(new Rect(0, h - 120, w, 70), new Color(0f, 0f, 0f, 0.6f));
                GUI.Label(new Rect(0, h - 115, w, 36), "<color=#FF7070>You were found</color>", _big);
                GUI.Label(new Rect(0, h - 80, w, 24), "Wait for the round to end...", _small);
                return;
            }
            DrawDisguiseStatus();
        }

        void DrawDisguiseStatus()
        {
            var disguise = game.playerHider != null ? game.playerHider.Disguise : null;
            if (disguise == null) return;
            if (_morph == null && game.playerMovement != null) _morph = game.playerMovement.GetComponent<PropMorph>();

            float w = Screen.width, h = Screen.height;
            var input = game.playerInput;
            bool pad = input != null && input.CurrentDevice == "Gamepad";
            string key = input != null ? input.GetBindingLabel(input.ChangePropAction, pad) : "F";
            Transform target = _morph != null ? _morph.Target : null;

            DrawCrosshair(target != null);
            if (target != null)
                GUI.Label(new Rect(0, h / 2f + 34, w, 28), $"<color=#7CFC7C>[{key}]</color> Become: <b>{_morph.TargetName}</b>", _small);

            Rect r = new Rect(w / 2f - 200, h - 110, 400, 50);
            if (disguise.IsDisguised)
            {
                string name = disguise.CurrentProp != null ? disguise.CurrentProp.displayName : "object";
                GUI.Box(r, $"You are: <b>{name}</b>", _panel);
                GUI.Label(new Rect(r.x, r.yMax + 4, r.width, 24), $"[{key}] on another object to change", _small);
                DrawTauntHint(r.yMax + 28, r);
                return;
            }

            GUI.Box(r, $"Aim at an object and press <b>[{key}]</b> to transform", _panel);
            DrawTauntHint(r.yMax + 4, r);
        }

        void DrawCrosshair(bool highlight)
        {
            CrosshairFrame = Time.frameCount;
            float cx = Screen.width / 2f, cy = Screen.height / 2f;
            Color color = highlight ? new Color(0.45f, 1f, 0.45f, 1f) : new Color(1f, 1f, 1f, 0.9f);
            Color shadow = new Color(0f, 0f, 0f, 0.6f);
            float gap = highlight ? 5f : 4f, len = highlight ? 12f : 9f, th = 2f;

            Fill(new Rect(cx - th, cy - th, th * 2f + 1f, th * 2f + 1f), shadow);
            Fill(new Rect(cx - 0.5f, cy - 0.5f, 2f, 2f), color);
            for (int i = 0; i < 4; i++)
            {
                float dx = i == 0 ? -1 : i == 1 ? 1 : 0;
                float dy = i == 2 ? -1 : i == 3 ? 1 : 0;
                Rect line = dx != 0
                    ? new Rect(dx < 0 ? cx - gap - len : cx + gap, cy - th / 2f, len, th)
                    : new Rect(cx - th / 2f, dy < 0 ? cy - gap - len : cy + gap, th, len);
                Fill(new Rect(line.x - 1, line.y - 1, line.width + 2, line.height + 2), shadow);
                Fill(line, color);
            }
        }

        void DrawTauntHint(float y, Rect r)
        {
            if (_taunt == null && game.playerMovement != null) _taunt = game.playerMovement.GetComponent<TauntAbility>();
            var input = game.playerInput;
            if (_taunt == null || input == null) return;
            bool pad = input.CurrentDevice == "Gamepad";
            string key = input.GetBindingLabel(input.TauntAction, pad);
            string text = _taunt.Ready ? $"[{key}] Taunt" : $"Taunt in {_taunt.CooldownLeft:0.0} s";
            GUI.Label(new Rect(r.x, y, r.width, 24), text, _small);
        }

        void DrawHealthBar()
        {
            float cur = GetMyHealth();
            if (cur < 0f) return;
            float max = Mathf.Max(_maxHealth, cur, 1f);
            float frac = Mathf.Clamp01(cur / max);

            Rect r = new Rect(10, Screen.height - 68, 260, 24);
            Fill(r, new Color(0f, 0f, 0f, 0.6f));
            Fill(new Rect(r.x + 2, r.y + 2, (r.width - 4) * frac, r.height - 4),
                Color.Lerp(new Color(0.9f, 0.25f, 0.25f), new Color(0.4f, 0.9f, 0.4f), frac));
            GUI.Label(r, $"HEALTH  {cur:0}", _small);
        }

        void DrawEnd()
        {
            float w = Screen.width, h = Screen.height;
            float y = h * 0.3f;
            var stats = RoundStats.Instance;
            bool hasStats = stats != null && stats.Ready;
            float statsH = hasStats ? 84f : 0f;
            Fill(new Rect(0, y, w, 190 + statsH), new Color(0f, 0f, 0f, 0.65f));
            string color = game.PlayerWon ? "#7CFC7C" : "#FF7070";
            string title = game.PlayerWon ? "VICTORY" : "DEFEAT";
            GUI.Label(new Rect(0, y + 10, w, 50), $"<color={color}>{title}</color>", _big);
            GUI.Label(new Rect(0, y + 60, w, 26), game.ResultMessage, _small);

            int found = Mathf.Clamp(game.HidersTotal - game.HidersAlive, 0, game.HidersTotal);
            GUI.Label(new Rect(0, y + 84, w, 24),
                $"<color=#bbbbbb>Props found: {found}/{game.HidersTotal}   |   Time left: {FormatTime(game.TimeLeft)}</color>", _small);

            // Round statistics (skill 45)
            if (hasStats)
            {
                GUI.Label(new Rect(0, y + 110, w, 24), $"<color=#FFD36B>{stats.BestHunterLine}</color>", _small);
                GUI.Label(new Rect(0, y + 134, w, 24), $"<color=#7CFC7C>{stats.BravestPropLine}</color>", _small);
                GUI.Label(new Rect(0, y + 162, w, 24), $"<size=13><color=#bbbbbb>{stats.RecordLine}</color></size>", _small);
                y += statsH;
            }

            float bw = 230, gap = 30, bx = (w - bw * 2 - gap) / 2f;
            if (game.OnlineSession)
            {
                if (game.IsOnlineHost)
                {
                    if (GUI.Button(new Rect((w - bw) / 2f, y + 120, bw, 50), "New round  <color=#bbbbbb>[E]</color>", _button)) game.Replay();
                }
                else GUI.Label(new Rect(0, y + 132, w, 30), "Waiting for the host...", _small);
                return;
            }
            if (GUI.Button(new Rect(bx, y + 120, bw, 50), "Play again  <color=#bbbbbb>[E]</color>", _button)) game.Replay();
            if (GUI.Button(new Rect(bx + bw + gap, y + 120, bw, 50), "Change role  <color=#bbbbbb>[R]</color>", _button)) game.OpenRoleMenu();
        }

        // ------------------------------------------------------------------ overlays

        void DrawOverlays()
        {
            DrawBanner();
            DrawLastSecondsCountdown();
            DrawFeed();
            DrawDamageText();
            DrawHitMarker();
        }

        void DrawBanner()
        {
            float left = _bannerUntil - Time.time;
            if (left <= 0f || string.IsNullOrEmpty(_bannerText)) return;
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(left)); // fades out during the last second
            GUI.Label(new Rect(0, Screen.height * 0.18f, Screen.width, 70), _bannerText, _title);
            GUI.color = old;
        }

        void DrawLastSecondsCountdown()
        {
            if (game.Phase != RoundPhase.Hunting) return;
            float t = game.TimeLeft;
            if (t <= 0f || t > countdownThreshold) return;
            var old = GUI.color;
            GUI.color = new Color(1f, 0.3f, 0.3f, 0.35f + 0.65f * (t - Mathf.Floor(t)));
            GUI.Label(new Rect(0, Screen.height * 0.25f, Screen.width, 130), Mathf.CeilToInt(t).ToString(), _huge);
            GUI.color = old;
        }

        void DrawFeed()
        {
            float x = Screen.width - 370, y = 64;
            for (int i = 0; i < _feed.Count; i++)
            {
                float a = Mathf.Clamp01(_feed[i].until - Time.time); // fade out in the last second
                var old = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, a);
                GUI.Label(new Rect(x, y + i * 26, 360, 24), _feed[i].text, _feedStyle);
                GUI.color = old;
            }
        }

        void DrawDamageFlash()
        {
            float left = _damageFlashUntil - Time.time;
            if (left <= 0f) return;
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0.9f, 0.05f, 0.05f, 0.35f * Mathf.Clamp01(left / 0.4f)));
        }

        void DrawDamageText()
        {
            float left = _damageTextUntil - Time.time;
            if (left <= 0f || string.IsNullOrEmpty(_damageText)) return;
            float rise = (1f - left) * 40f;
            var old = GUI.color;
            GUI.color = new Color(1f, 0.35f, 0.35f, Mathf.Clamp01(left * 2f));
            GUI.Label(new Rect(0, Screen.height * 0.55f - rise, Screen.width, 50), _damageText, _big);
            GUI.color = old;
        }

        void DrawHitMarker()
        {
            if (Time.time > _hitMarkerUntil) return;
            Vector2 c = new Vector2(Screen.width / 2f, Screen.height / 2f);
            var matrix = GUI.matrix;
            for (int i = 0; i < 4; i++)
            {
                GUI.matrix = matrix;
                GUIUtility.RotateAroundPivot(45f + 90f * i, c);
                Fill(new Rect(c.x - 1.5f, c.y - 20f, 3f, 9f), Color.white);
            }
            GUI.matrix = matrix;
        }

        // ------------------------------------------------------------------ helpers

        string HunterHealth() => game.ActiveHunter != null ? game.ActiveHunter.Health.ToString("0") : "-";

        string TimerColor()
        {
            float t = game.TimeLeft;
            if (game.Phase != RoundPhase.Hunting) return "#FFFFFF";
            if (t <= countdownThreshold) return Mathf.PingPong(Time.time * 2f, 1f) > 0.5f ? "#FF5050" : "#FFFFFF";
            if (t <= lowTimeThreshold) return "#FFB347";
            return "#FFFFFF";
        }

        static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        static string FormatTime(float t)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt(t));
            return $"{s / 60}:{s % 60:00}";
        }
    }
}