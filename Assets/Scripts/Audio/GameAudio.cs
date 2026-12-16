using PropHunt.Hunt;
using PropHunt.Ui;
using UnityEngine;
using UnityEngine.Audio;

namespace PropHunt.Sound
{
    public enum AudioChannel { Music, Sfx, Ui }

    /// <summary>
    /// Game audio (skill 44): routes every sound through the AudioMixer "Resources/PropHunt/GameMixer"
    /// (groups Master > Music / SFX / UI, exposed volumes), plays the adaptive music (calm while choosing
    /// and hiding, tense while hunting, crossfaded), the round jingles and the countdown beeps, and ducks
    /// the game sounds while the pause menu is open. Volumes are saved in PlayerPrefs.
    /// Everything works without the mixer asset too (plain AudioSource volumes).
    /// </summary>
    public class GameAudio : MonoBehaviour
    {
        public const string MasterParam = "MasterVolume", MusicParam = "MusicVolume", SfxParam = "SfxVolume", UiParam = "UiVolume";
        const string PrefPrefix = "PropHunt.Vol.";
        const float CrossfadeTime = 2f;

        static GameAudio _instance;
        static AudioMixer _mixer;
        static AudioMixerGroup _musicGroup, _sfxGroup, _uiGroup;
        static bool _loaded;

        AudioSource _musicA, _musicB, _ui;
        AudioSource _currentMusic;
        AudioClip _calm, _hunt, _victory, _defeat, _tick, _horn;
        RoundPhase? _lastPhase;
        int _lastTickSecond = -1;
        bool _ducked, _volumesDirty = true;

        public static AudioMixer Mixer { get { Load(); return _mixer; } }
        public static float Master { get => Get("Master", 1f); set => Set("Master", value); }
        public static float Music { get => Get("Music", 0.55f); set => Set("Music", value); }
        public static float Effects { get => Get("Sfx", 1f); set => Set("Sfx", value); }

        // ------------------------------------------------------------------ routing

        /// <summary>Sends an AudioSource to a mixer group (no effect if the mixer asset is missing).</summary>
        public static void Route(AudioSource source, AudioChannel channel)
        {
            if (source == null) return;
            Load();
            source.outputAudioMixerGroup = channel switch
            {
                AudioChannel.Music => _musicGroup,
                AudioChannel.Ui => _uiGroup,
                _ => _sfxGroup
            };
        }

        /// <summary>2D interface sound (beeps, jingles).</summary>
        public static void PlayUi(AudioClip clip, float volume = 1f)
        {
            if (_instance != null && clip != null) _instance._ui.PlayOneShot(clip, volume);
        }

        static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            _mixer = Resources.Load<AudioMixer>("PropHunt/GameMixer");
            if (_mixer == null) return;
            _musicGroup = FindGroup("Music");
            _sfxGroup = FindGroup("SFX");
            _uiGroup = FindGroup("UI");
        }

        static AudioMixerGroup FindGroup(string name)
        {
            var groups = _mixer.FindMatchingGroups("Master/" + name);
            return groups.Length > 0 ? groups[0] : null;
        }

        // ------------------------------------------------------------------ volumes

        static float Get(string key, float fallback) => PlayerPrefs.GetFloat(PrefPrefix + key, fallback);

        static void Set(string key, float value)
        {
            if (Mathf.Approximately(Get(key, -1f), value)) return;
            PlayerPrefs.SetFloat(PrefPrefix + key, Mathf.Clamp01(value));
            if (_instance != null) _instance._volumesDirty = true;
        }

        static float ToDb(float linear) => linear <= 0.0001f ? -80f : Mathf.Log10(linear) * 20f;

        void ApplyVolumes()
        {
            float duck = _ducked ? 0.3f : 1f;
            if (_mixer != null)
            {
                AudioListener.volume = 1f;
                _mixer.SetFloat(MasterParam, ToDb(Master));
                _mixer.SetFloat(MusicParam, ToDb(Music * (_ducked ? 0.5f : 1f)));
                _mixer.SetFloat(SfxParam, ToDb(Effects * duck));
                _mixer.SetFloat(UiParam, ToDb(Effects));
            }
            else
            {
                // No mixer asset: master on the listener, music on its own sources
                AudioListener.volume = Master;
            }
            _volumesDirty = false;
        }

        // ------------------------------------------------------------------ lifecycle

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (_instance != null) return;
            var go = new GameObject("[GameAudio]");
            DontDestroyOnLoad(go);
            go.AddComponent<GameAudio>();
        }

        void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(gameObject); return; }
            _instance = this;
            Load();

            _musicA = NewSource(AudioChannel.Music, true);
            _musicB = NewSource(AudioChannel.Music, true);
            _ui = NewSource(AudioChannel.Ui, false);

            _calm = MusicSynth.Calm();
            _hunt = MusicSynth.Hunt();
            _victory = MusicSynth.Jingle(true);
            _defeat = MusicSynth.Jingle(false);
            _tick = MusicSynth.Beep(880f, 0.09f);
            _horn = MusicSynth.Horn();
        }

        AudioSource NewSource(AudioChannel channel, bool loop)
        {
            var src = gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = 0f;
            src.ignoreListenerPause = true;
            Route(src, channel);
            return src;
        }

        // The mixer ignores SetFloat before the first frame, so volumes are applied from Start on
        void Start() => ApplyVolumes();

        void Update()
        {
            bool ducked = PauseMenu.IsOpen;
            if (ducked != _ducked) { _ducked = ducked; _volumesDirty = true; }
            if (_volumesDirty) ApplyVolumes();

            var game = PropHuntGameManager.Instance;
            RoundPhase phase = game != null ? game.Phase : RoundPhase.ChoosingRole;

            if (_lastPhase != phase)
            {
                OnPhaseChanged(_lastPhase, phase, game);
                _lastPhase = phase;
            }

            // Countdown beeps during the last 10 seconds of the hiding and hunting phases
            if (game != null && (phase == RoundPhase.Hiding || phase == RoundPhase.Hunting) && game.TimeLeft <= 10f)
            {
                int second = Mathf.CeilToInt(game.TimeLeft);
                if (second != _lastTickSecond && second > 0)
                {
                    _lastTickSecond = second;
                    _ui.pitch = second <= 3 ? 1.25f : 1f;
                    _ui.PlayOneShot(_tick, second <= 3 ? 0.55f : 0.35f);
                }
            }
            else _lastTickSecond = -1;

            UpdateCrossfade();
        }

        void OnPhaseChanged(RoundPhase? from, RoundPhase to, PropHuntGameManager game)
        {
            _ui.pitch = 1f;
            switch (to)
            {
                case RoundPhase.ChoosingRole:
                case RoundPhase.Hiding:
                    PlayMusic(_calm);
                    break;
                case RoundPhase.Hunting:
                    if (from == RoundPhase.Hiding) _ui.PlayOneShot(_horn, 0.7f);
                    PlayMusic(_hunt);
                    break;
                case RoundPhase.Over:
                    PlayMusic(null);
                    if (game != null && from.HasValue) _ui.PlayOneShot(game.PlayerWon ? _victory : _defeat, 0.8f);
                    break;
            }
        }

        // ------------------------------------------------------------------ music crossfade

        void PlayMusic(AudioClip clip)
        {
            if (_currentMusic != null && _currentMusic.clip == clip && _currentMusic.isPlaying) return;
            var next = _currentMusic == _musicA ? _musicB : _musicA;
            if (clip != null)
            {
                next.clip = clip;
                next.volume = 0f;
                next.Play();
                _currentMusic = next;
            }
            else _currentMusic = null;
        }

        void UpdateCrossfade()
        {
            float step = Time.unscaledDeltaTime / CrossfadeTime;
            float target = _mixer != null ? 1f : Music * (_ducked ? 0.5f : 1f);
            Fade(_musicA, _currentMusic == _musicA ? target : 0f, step);
            Fade(_musicB, _currentMusic == _musicB ? target : 0f, step);
        }

        static void Fade(AudioSource src, float target, float step)
        {
            if (!src.isPlaying && target <= 0f) return;
            src.volume = Mathf.MoveTowards(src.volume, target, step);
            if (src.volume <= 0f && target <= 0f) src.Stop();
        }
    }
}
