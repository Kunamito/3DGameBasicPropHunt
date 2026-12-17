using UnityEngine;

namespace PropHunt.Hunt
{
    [DisallowMultipleComponent]
    public class BotTaunt : MonoBehaviour
    {
        public float cooldown = 9f;
        public float noiseRadius = 36f;
        public float volume = 0.8f;
        public float maxDistance = 40f;

        static AudioClip[] _clips;

        AudioSource _source;
        float _readyAt;

        public bool Ready => Time.time >= _readyAt;

        static bool ClipsValid()
        {
            if (_clips == null || _clips.Length == 0) return false;
            foreach (var clip in _clips)
                if (clip == null) return false;
            return true;
        }

        void Awake()
        {
            if (!ClipsValid())
            {
                _clips = new[]
                {
                    TauntAbility.Build("BotHonk", 0.5f, t => Mathf.Lerp(230f, 170f, t)),
                    TauntAbility.Build("BotSqueak", 0.25f, t => Mathf.Lerp(900f, 1600f, t)),
                    TauntAbility.Build("BotBoing", 0.6f, t => Mathf.Lerp(650f, 180f, t) + Mathf.Sin(t * 40f) * 40f)
                };
            }

            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 1f;
            _source.rolloffMode = AudioRolloffMode.Linear;
            _source.minDistance = 2f;
            _source.maxDistance = maxDistance;
            PropHunt.Sound.GameAudio.Route(_source, PropHunt.Sound.AudioChannel.Sfx);
        }

        public bool TryTaunt()
        {
            if (!Ready) return false;
            _readyAt = Time.time + cooldown * Random.Range(0.9f, 1.3f);
            _source.pitch = Random.Range(0.85f, 1.25f);
            var clip = _clips[Random.Range(0, _clips.Length)];
            if (clip != null) _source.PlayOneShot(clip, volume);
            NoiseSystem.Emit(transform.position, noiseRadius, false, gameObject, true, NoiseKind.Taunt);
            return true;
        }
    }
}
