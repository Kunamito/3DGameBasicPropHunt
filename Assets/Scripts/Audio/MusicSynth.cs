using UnityEngine;

namespace PropHunt.Sound
{
    /// <summary>
    /// Builds the game music and jingles in code (no audio file in the project): a small synthesizer
    /// (pads, arpeggios, bass, kick, hi-hat) writing into AudioClips that loop cleanly.
    /// </summary>
    public static class MusicSynth
    {
        const int Rate = 22050;

        enum Wave { Sine, Triangle, Saw, Soft }

        static readonly int[][] CalmChords = { new[] { 57, 60, 64 }, new[] { 53, 57, 60 }, new[] { 48, 55, 64 }, new[] { 55, 59, 62 } }; // Am F C G
        static readonly int[][] HuntChords = { new[] { 57, 60, 64 }, new[] { 57, 60, 64 }, new[] { 53, 57, 60 }, new[] { 52, 56, 59 } }; // Am Am F E

        /// <summary>Slow and mysterious: role choice and hiding phase.</summary>
        public static AudioClip Calm()
        {
            const float bpm = 76f;
            float beat = 60f / bpm, chordLen = beat * 8f;
            var buf = new float[(int)(chordLen * CalmChords.Length * Rate)];

            for (int c = 0; c < CalmChords.Length; c++)
            {
                float t0 = c * chordLen;
                int[] chord = CalmChords[c];
                foreach (int n in chord) Tone(buf, t0, chordLen, Midi(n), 0.11f, Wave.Soft, 1.4f, 1.6f);
                Tone(buf, t0, chordLen, Midi(chord[0] - 24), 0.16f, Wave.Sine, 0.3f, 1f);

                // Sparse arpeggio, one note every eighth, skipping some for air
                int[] pattern = { 0, 2, 1, 2, 0, 1, 2, -1, 0, 2, 1, 2, 1, -1, 2, -1 };
                for (int i = 0; i < pattern.Length; i++)
                {
                    if (pattern[i] < 0) continue;
                    Tone(buf, t0 + i * beat * 0.5f, beat * 0.9f, Midi(chord[pattern[i]] + 12), 0.07f, Wave.Triangle, 0.01f, beat * 0.8f);
                }
            }
            return Finish("Music_Calm", buf);
        }

        /// <summary>Driving and tense: hunting phase.</summary>
        public static AudioClip Hunt()
        {
            const float bpm = 112f;
            float beat = 60f / bpm, chordLen = beat * 8f;
            var buf = new float[(int)(chordLen * HuntChords.Length * Rate)];
            var rng = new System.Random(7);

            for (int c = 0; c < HuntChords.Length; c++)
            {
                float t0 = c * chordLen;
                int[] chord = HuntChords[c];
                foreach (int n in chord) Tone(buf, t0, chordLen, Midi(n), 0.05f, Wave.Soft, 0.5f, 0.6f);

                for (int i = 0; i < 16; i++) // eighths
                {
                    float t = t0 + i * beat * 0.5f;
                    Tone(buf, t, beat * 0.42f, Midi(chord[0] - 24 + (i % 4 == 3 ? 12 : 0)), 0.13f, Wave.Saw, 0.005f, 0.08f);
                    if (i % 2 == 1) Hat(buf, t, 0.05f, rng);
                }
                for (int i = 0; i < 8; i++) Kick(buf, t0 + i * beat, 0.5f);
                for (int i = 0; i < 32; i++) // sixteenths
                {
                    int note = chord[(i * 2 + i / 8) % 3] + 12 + (i % 8 >= 6 ? 12 : 0);
                    Tone(buf, t0 + i * beat * 0.25f, beat * 0.22f, Midi(note), 0.045f, Wave.Triangle, 0.003f, 0.06f);
                }
            }
            return Finish("Music_Hunt", buf);
        }

        /// <summary>Short end-of-round jingle, rising (win) or falling (loss).</summary>
        public static AudioClip Jingle(bool win)
        {
            int[] notes = win ? new[] { 72, 76, 79, 84 } : new[] { 67, 63, 60, 59 };
            float step = win ? 0.13f : 0.24f;
            var buf = new float[(int)((step * notes.Length + 1.3f) * Rate)];
            for (int i = 0; i < notes.Length; i++)
            {
                bool last = i == notes.Length - 1;
                float dur = last ? 1.2f : step * 1.3f;
                Tone(buf, i * step, dur, Midi(notes[i]), 0.25f, Wave.Triangle, 0.01f, last ? 1f : 0.1f);
                Tone(buf, i * step, dur, Midi(notes[i] - 12), 0.12f, Wave.Soft, 0.01f, last ? 1f : 0.1f);
            }
            return Finish(win ? "Jingle_Victory" : "Jingle_Defeat", buf);
        }

        /// <summary>"The hunt begins" horn.</summary>
        public static AudioClip Horn()
        {
            var buf = new float[(int)(1.4f * Rate)];
            Tone(buf, 0f, 1.35f, Midi(45), 0.3f, Wave.Saw, 0.25f, 0.5f);
            Tone(buf, 0f, 1.35f, Midi(52), 0.22f, Wave.Saw, 0.3f, 0.5f);
            Tone(buf, 0f, 1.35f, Midi(57), 0.15f, Wave.Soft, 0.35f, 0.5f);
            return Finish("Horn", buf);
        }

        public static AudioClip Beep(float frequency, float duration)
        {
            var buf = new float[(int)(duration * Rate)];
            Tone(buf, 0f, duration, frequency, 0.5f, Wave.Sine, 0.003f, duration * 0.7f);
            return Finish("Beep", buf);
        }

        // ------------------------------------------------------------------ synth

        static float Midi(int note) => 440f * Mathf.Pow(2f, (note - 69) / 12f);

        static void Tone(float[] buf, float start, float duration, float freq, float volume, Wave wave, float attack, float release)
        {
            int from = (int)(start * Rate), count = (int)(duration * Rate);
            float phase = 0f, inc = freq / Rate;
            for (int i = 0; i < count && from + i < buf.Length; i++)
            {
                float t = i / (float)Rate;
                float env = Mathf.Min(1f, t / Mathf.Max(0.001f, attack));
                float remain = duration - t;
                if (remain < release) env *= Mathf.Max(0f, remain / release);

                float s = wave switch
                {
                    Wave.Sine => Mathf.Sin(phase * 2f * Mathf.PI),
                    Wave.Triangle => 1f - 4f * Mathf.Abs(phase - 0.5f),
                    Wave.Saw => Mathf.Sin(phase * 2f * Mathf.PI) + 0.5f * Mathf.Sin(phase * 4f * Mathf.PI)
                                + 0.33f * Mathf.Sin(phase * 6f * Mathf.PI) + 0.25f * Mathf.Sin(phase * 8f * Mathf.PI),
                    _ => Mathf.Sin(phase * 2f * Mathf.PI) + 0.3f * Mathf.Sin(phase * 4f * Mathf.PI)
                };
                buf[from + i] += s * env * volume;
                phase += inc;
                if (phase >= 1f) phase -= 1f;
            }
        }

        static void Kick(float[] buf, float start, float volume)
        {
            int from = (int)(start * Rate), count = (int)(0.22f * Rate);
            float phase = 0f;
            for (int i = 0; i < count && from + i < buf.Length; i++)
            {
                float t = i / (float)Rate;
                float freq = Mathf.Lerp(130f, 42f, Mathf.Min(1f, t / 0.12f));
                phase += freq / Rate;
                buf[from + i] += Mathf.Sin(phase * 2f * Mathf.PI) * Mathf.Exp(-t * 18f) * volume;
            }
        }

        static void Hat(float[] buf, float start, float volume, System.Random rng)
        {
            int from = (int)(start * Rate), count = (int)(0.05f * Rate);
            float prev = 0f;
            for (int i = 0; i < count && from + i < buf.Length; i++)
            {
                float n = (float)(rng.NextDouble() * 2.0 - 1.0);
                buf[from + i] += (n - prev) * 0.5f * Mathf.Exp(-i / (float)Rate * 70f) * volume; // crude high-pass
                prev = n;
            }
        }

        static AudioClip Finish(string name, float[] buf)
        {
            float peak = 0.001f;
            foreach (float s in buf) peak = Mathf.Max(peak, Mathf.Abs(s));
            float gain = 0.8f / peak;
            for (int i = 0; i < buf.Length; i++) buf[i] *= gain;
            var clip = AudioClip.Create(name, buf.Length, 1, Rate, false);
            clip.SetData(buf, 0);
            return clip;
        }
    }
}
