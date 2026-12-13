using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PropHunt.Net
{
    /// <summary>
    /// Lives in the Boot scene next to the NetworkManager and survives scene changes.
    ///  - Menu: host a game (get a join code), join with a code, or play solo (local host, no internet).
    ///  - Host: creates the session (Relay), loads the game scene for everybody and spawns one player per client.
    ///  - Leave / host lost / disconnect: back to the menu.
    /// The session owns the network start-up: never call NetworkManager.StartHost/StartClient for an online game.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public class MultiplayerManager : MonoBehaviour
    {
        public static MultiplayerManager Instance { get; private set; }

        [SerializeField] string menuScene = "MainMenu";
        [SerializeField] string gameScene = "BetaTest";
        [SerializeField] NetworkObject playerPrefab;
        [SerializeField] int maxPlayers = 8;

        enum Phase { Initializing, Menu, Busy, InGame }

        Phase _phase = Phase.Initializing;
        string _status = "";
        string _joinCode = "";
        ISession _session;
        bool _isHost;
        bool _isSolo;
        bool _servicesReady;
        bool _serverHooked;
        bool _leaving;
        NetworkManager _nm;
        GUIStyle _title, _label, _button, _field, _small;

        public bool IsOnlineSession => _session != null || (!_isSolo && _nm != null && _nm.IsListening);

        public string SessionCode => _session != null ? _session.Code : (_isSolo ? "solo" : "");

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true; // a stalled host would freeze every client
        }

        async void Start()
        {
            if (Instance != this) return;

            _nm = NetworkManager.Singleton;
            if (_nm != null)
            {
                _nm.OnClientStopped += OnNetworkStopped;
                _nm.OnServerStopped += OnNetworkStopped;
            }

            // Boot scene only exists to create the persistent objects: go to the menu right away.
            if (SceneManager.GetActiveScene().name != menuScene && !string.IsNullOrEmpty(menuScene))
                SceneManager.LoadScene(menuScene);

            await InitServicesAsync();
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            if (_nm != null)
            {
                _nm.OnClientStopped -= OnNetworkStopped;
                _nm.OnServerStopped -= OnNetworkStopped;
            }
            Instance = null;
        }

        async Task InitServicesAsync()
        {
            _phase = Phase.Initializing;
            _status = "Connecting to Unity services...";
            try
            {
                if (UnityServices.State == ServicesInitializationState.Uninitialized)
                {
                    // Random profile: several instances on one machine (Multiplayer Play Mode, builds) must be different players.
                    var options = new InitializationOptions().SetProfile(Guid.NewGuid().ToString("N").Substring(0, 20));
                    await UnityServices.InitializeAsync(options);
                }
                if (!AuthenticationService.Instance.IsSignedIn)
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                _servicesReady = true;
                _status = "";
            }
            catch (Exception e)
            {
                _servicesReady = false;
                _status = "Online services unavailable (check your Unity account / Cloud project): " + e.Message;
                Debug.LogWarning("[PropHunt] Services init failed: " + e);
            }
            _phase = Phase.Menu;
        }

        // ------------------------------------------------------------------ host / join / solo / leave

        async Task HostAsync()
        {
            _phase = Phase.Busy;
            _status = "Creating the game...";
            try
            {
                var options = new SessionOptions { MaxPlayers = maxPlayers }.WithRelayNetwork();
                _session = await MultiplayerService.Instance.CreateSessionAsync(options);
                _isHost = true;
                _isSolo = false;
                BeginGameAsServer();
            }
            catch (Exception e)
            {
                Fail("Could not create the game", e);
            }
        }

        async Task JoinAsync(string code)
        {
            _phase = Phase.Busy;
            _status = "Joining the game...";
            try
            {
                _session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code.Trim().ToUpperInvariant());
                _isHost = false;
                _isSolo = false;
                // The host loads the game scene for us (NetworkSceneManager); our player is spawned once we are in it.
                _phase = Phase.InGame;
                _status = "";
            }
            catch (Exception e)
            {
                Fail("Could not join the game", e);
            }
        }

        void StartSolo()
        {
            if (_nm == null) { _status = "No NetworkManager in the Boot scene."; return; }
            _phase = Phase.Busy;
            // Local host with no session: same code path as online (so solo keeps working without internet).
            if (!_nm.StartHost())
            {
                _status = "Could not start the local game.";
                _phase = Phase.Menu;
                return;
            }
            _isHost = true;
            _isSolo = true;
            BeginGameAsServer();
        }

        void BeginGameAsServer()
        {
            HookServer();
            _phase = Phase.InGame;
            _status = "";
            var status = NetworkManager.Singleton.SceneManager.LoadScene(gameScene, LoadSceneMode.Single);
            if (status != SceneEventProgressStatus.Started)
                Debug.LogError("[PropHunt] Could not load scene '" + gameScene + "' (is it in Build Settings?): " + status);
        }

        public void RequestLeave() => _ = LeaveAsync();

        async Task LeaveAsync()
        {
            if (_leaving) return;
            _leaving = true;
            _phase = Phase.Busy;
            _status = "Leaving...";
            UnhookServer();

            try
            {
                if (_session != null)
                {
                    var s = _session;
                    _session = null;
                    // Never call NetworkManager.Shutdown with a session: leaving the session stops the network.
                    if (_isHost && s is IHostSession hostSession) await hostSession.DeleteAsync();
                    else await s.LeaveAsync();
                }
                else if (_nm != null && _nm.IsListening)
                {
                    _nm.Shutdown();
                }

                for (int i = 0; i < 300 && _nm != null && (_nm.IsListening || _nm.ShutdownInProgress); i++)
                    await Task.Yield();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PropHunt] Leave: " + e.Message);
            }

            _isHost = false;
            _isSolo = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            SceneManager.LoadScene(menuScene);
            _status = "";
            _phase = Phase.Menu;
            _leaving = false;
        }

        void OnNetworkStopped(bool wasHost)
        {
            // Host left, connection lost, kicked... (ignored when we are the one leaving)
            if (_phase == Phase.InGame && !_leaving) RequestLeave();
        }

        void Fail(string message, Exception e)
        {
            Debug.LogWarning("[PropHunt] " + message + ": " + e);
            _status = message + ": " + e.Message;
            _session = null;
            _phase = Phase.Menu;
        }

        // ------------------------------------------------------------------ server: one player per client

        void HookServer()
        {
            if (_serverHooked || NetworkManager.Singleton == null || NetworkManager.Singleton.SceneManager == null) return;
            var sm = NetworkManager.Singleton.SceneManager;
            sm.OnLoadEventCompleted += OnLoadEventCompleted;
            sm.OnSynchronizeComplete += SpawnPlayer; // clients joining while the game is running
            _serverHooked = true;
        }

        void UnhookServer()
        {
            if (!_serverHooked) return;
            _serverHooked = false;
            if (NetworkManager.Singleton == null || NetworkManager.Singleton.SceneManager == null) return;
            var sm = NetworkManager.Singleton.SceneManager;
            sm.OnLoadEventCompleted -= OnLoadEventCompleted;
            sm.OnSynchronizeComplete -= SpawnPlayer;
        }

        void OnLoadEventCompleted(string sceneName, LoadSceneMode mode, List<ulong> completed, List<ulong> timedOut)
        {
            if (sceneName != gameScene) return;
            foreach (var id in completed) SpawnPlayer(id);
        }

        void SpawnPlayer(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || playerPrefab == null) return;
            if (SceneManager.GetActiveScene().name != gameScene) return;
            if (!nm.ConnectedClients.TryGetValue(clientId, out var client) || client.PlayerObject != null) return; // idempotent

            GetSpawnPose(NetworkPlayer.FreeSlot(), out Vector3 pos, out Quaternion rot);
            var player = Instantiate(playerPrefab, pos, rot);
            player.SpawnAsPlayerObject(clientId, true);
        }

        static void GetSpawnPose(int slot, out Vector3 pos, out Quaternion rot)
        {
            var points = FindObjectsByType<PlayerSpawnPoint>();
            if (points.Length == 0)
            {
                pos = new Vector3(slot * 1.5f, 0.05f, 0f);
                rot = Quaternion.identity;
                return;
            }
            Array.Sort(points, (a, b) => string.CompareOrdinal(a.name, b.name));
            var p = points[slot % points.Length].transform;
            pos = p.position;
            rot = p.rotation;
        }

        // ------------------------------------------------------------------ UI (IMGUI, like the existing HUD)

        void InitStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _label = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 18 };
            _field = new GUIStyle(GUI.skin.textField) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 13 };
        }

        void OnGUI()
        {
            if (Instance != this) return;
            InitStyles();
            if (_phase == Phase.InGame) DrawInGameOverlay();
            else DrawMenu();
        }

        void DrawMenu()
        {
            const float w = 380f, h = 330f;
            var rect = new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
            GUI.Box(rect, GUIContent.none);
            GUILayout.BeginArea(new Rect(rect.x + 20, rect.y + 15, w - 40, h - 30));

            GUILayout.Label("PropHunt", _title);
            GUILayout.Space(8);

            if (_phase == Phase.Initializing || _phase == Phase.Busy)
            {
                GUILayout.Space(60);
                GUILayout.Label(_status, _label);
                GUILayout.EndArea();
                return;
            }

            GUI.enabled = _servicesReady;
            if (GUILayout.Button("Host a game", _button, GUILayout.Height(42))) _ = HostAsync();

            GUILayout.Space(10);
            GUILayout.Label("Join with a code", _label);
            _joinCode = GUILayout.TextField(_joinCode ?? "", 8, _field, GUILayout.Height(38)).ToUpperInvariant();
            GUI.enabled = _servicesReady && !string.IsNullOrWhiteSpace(_joinCode);
            if (GUILayout.Button("Join", _button, GUILayout.Height(42))) _ = JoinAsync(_joinCode);

            GUI.enabled = true;
            GUILayout.Space(10);
            if (GUILayout.Button("Play solo (offline)", _button, GUILayout.Height(34))) StartSolo();

            if (!string.IsNullOrEmpty(_status))
            {
                GUILayout.Space(6);
                GUILayout.Label(_status, _small);
            }
            GUILayout.EndArea();
        }

        void DrawInGameOverlay()
        {
            // Only once the game scene is up; the player menu (Tab) frees the cursor so this button can be clicked.
            if (SceneManager.GetActiveScene().name != gameScene) return;

            const float w = 230f, h = 108f;
            var rect = new Rect(Screen.width - w - 10, 10, w, h);
            GUI.Box(rect, GUIContent.none);
            GUILayout.BeginArea(new Rect(rect.x + 10, rect.y + 8, w - 20, h - 16));
            string code = SessionCode;
            GUILayout.Label(_isSolo ? "Solo game" : (string.IsNullOrEmpty(code) ? "Online game" : "Game code:  " + code), _small);
            GUILayout.Label("Players: " + NetworkPlayer.All.Count + (_isHost ? "   (host)" : ""), _small);
            if (GUILayout.Button("Leave game  (Tab for cursor)", GUILayout.Height(30))) RequestLeave();
            GUILayout.EndArea();
        }
    }
}
