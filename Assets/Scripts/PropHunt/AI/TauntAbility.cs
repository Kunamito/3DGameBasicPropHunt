using System;
using PropHunt.Input;
using PropHunt.Net;
using PropHunt.Ui;
using UnityEngine;
using Random = UnityEngine.Random;

namespace PropHunt.Hunt
{
    [RequireComponent(typeof(PlayerInputReader))]
    public class TauntAbility : MonoBehaviour
    {
        public float cooldown = 4f;
        public float noiseRadius = 40f;
        public float volume = 1f;
        public float maxDistance = 45f;

        public float CooldownLeft => Mathf.Max(0f, _readyAt - Time.time);
        public bool Ready => CooldownLeft <= 0f;

        PlayerInputReader _input;
        AudioSource _source;
        AudioClip[] _clips;
        float _readyAt;

        void Awake()
        {
            _input = GetComponent<PlayerInputReader>();
            _clips = new[]
            {
                Build("Honk", 0.5f, t => Mathf.Lerp(230f, 170f, t)),
                Build("Squeak", 0.25f, t => Mathf.Lerp(900f, 1600f, t)),
                Build("Boing", 0.6f, t => Mathf.Lerp(650f, 180f, t) + Mathf.Sin(t * 40f) * 40f),
                Build("Whistle", 0.7f, t => 1200f + Mathf.Sin(t * 30f) * 120f)
            };

            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 1f;
            _source.rolloffMode = AudioRolloffMode.Linear;
            _source.minDistance = 2f;
            _source.maxDistance = maxDistance;
            PropHunt.Sound.GameAudio.Route(_source, PropHunt.Sound.AudioChannel.Sfx);
        }

        void OnEnable() => _input.TauntPressed += Taunt;
        void OnDisable() => _input.TauntPressed -= Taunt;

        void Taunt()
        {
            var game = PropHuntGameManager.Instance;
            if (game == null || game.PlayerIsHunter) return;
            if (game.Phase != RoundPhase.Hiding && game.Phase != RoundPhase.Hunting) return;
            if (game.playerHider == null || !game.playerHider.IsAlive) return;

            if (game.Phase == RoundPhase.Hiding)
            {
                PlayerDebugHUD.ShowMessage("The hunter isn't here yet", 1f);
                return;
            }

            if (!Ready)
            {
                PlayerDebugHUD.ShowMessage($"Taunt ready in {CooldownLeft:0.0} s", 0.8f);
                return;
            }

            _readyAt = Time.time + cooldown;
            byte clip = (byte)Random.Range(0, _clips.Length);
            float pitch = Random.Range(0.85f, 1.25f);
            var net = PropHuntNetGame.Instance;
            if (net != null && net.Active && NetworkPlayer.Local != null) NetworkPlayer.Local.SendTaunt(clip, pitch);
            else
            {
                PlayLocal(clip, pitch);
                NoiseSystem.Emit(transform.position, noiseRadius, false, gameObject, true, NoiseKind.Taunt);
            }
            PlayerDebugHUD.ShowMessage("Taunt!", 0.8f);
        }

        public void PlayLocal(int clip, float pitch)
        {
            if (_source == null || _clips == null || _clips.Length == 0) return;
            _source.pitch = pitch;
            _source.PlayOneShot(_clips[Mathf.Clamp(clip, 0, _clips.Length - 1)], volume);
        }

        internal static AudioClip Build(string clipName, float duration, Func<float, float> frequencyAt)
        {
            const int rate = 44100;
            int count = (int)(duration * rate);
            var data = new float[count];
            float phase = 0f;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)rate;
                float n = t / duration;
                phase += 2f * Mathf.PI * frequencyAt(n) / rate;
                float wave = Mathf.Sin(phase) + 0.4f * Mathf.Sin(phase * 2f) + 0.2f * Mathf.Sin(phase * 3f);
                float envelope = Mathf.Min(1f, t / 0.01f) * Mathf.Clamp01((duration - t) / 0.06f);
                data[i] = wave / 1.6f * envelope * 0.6f;
            }
            var clip = AudioClip.Create(clipName, count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
