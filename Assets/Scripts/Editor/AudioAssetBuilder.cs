using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace LastSpark.Editor
{
    /// <summary>
    /// Synthesizes deterministic, seamless-looping dark-fantasy gothic BGM and Boss vocal roar
    /// <c>.wav</c> assets under <c>Assets/Audio/</c> with WebGL-safe <see cref="AudioImporter"/> settings
    /// (<c>ADR-0005</c>: mono/compressed, zero runtime generation GC, zero AudioMixer DSP).
    /// </summary>
    public static class AudioAssetBuilder
    {
        public const string AudioDirectory = "Assets/Audio";
        public const string TitleBgmPath = AudioDirectory + "/BGM_Title_LanternVigil.wav";
        public const string GameplayBgmPath = AudioDirectory + "/BGM_Gameplay_NightSurvival.wav";
        public const string BossNormalVoicePath = AudioDirectory + "/SFX_Boss_Dialogue_Normal.wav";
        public const string BossPhase2VoicePath = AudioDirectory + "/SFX_Boss_Dialogue_Phase2.wav";
        public const string UiClickSfxPath = AudioDirectory + "/SFX_Ui_Click.wav";
        public const string WeaponShootSfxPath = AudioDirectory + "/SFX_Weapon_Shoot.wav";
        public const string SurgeActivateSfxPath = AudioDirectory + "/SFX_Surge_Activate.wav";
        public const string EmberNovaSfxPath = AudioDirectory + "/SFX_Ember_Nova.wav";

        private const int SampleRate = 22050;
        private const double TwoPi = Math.PI * 2.0;

        [MenuItem("LastSpark/Build/Generate Gothic Audio Assets")]
        public static void Build()
        {
            EnsureFolderExists(AudioDirectory);

            WriteAndImportWav(TitleBgmPath, SynthesizeTitleGothicBgm(), isMusic: true);
            WriteAndImportWav(GameplayBgmPath, SynthesizeGameplaySurvivalBgm(), isMusic: true);
            WriteAndImportWav(BossNormalVoicePath, SynthesizeBossDialogueNormal(), isMusic: false);
            WriteAndImportWav(BossPhase2VoicePath, SynthesizeBossDialoguePhase2(), isMusic: false);
            WriteAndImportWav(UiClickSfxPath, SynthesizeUiClick(), isMusic: false);
            WriteAndImportWav(WeaponShootSfxPath, SynthesizeWeaponShoot(), isMusic: false);
            WriteAndImportWav(SurgeActivateSfxPath, SynthesizeSurgeActivate(), isMusic: false);
            WriteAndImportWav(EmberNovaSfxPath, SynthesizeEmberNova(), isMusic: false);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[AudioAssetBuilder] Generated gothic BGM & Boss dialogue SFX assets in Assets/Audio/.");
        }

        /// <summary>
        /// Haunting D-minor dark-fantasy graveyard waltz/music-box &amp; cathedral organ loop (16.0s at 90 BPM).
        /// </summary>
        private static float[] SynthesizeTitleGothicBgm()
        {
            const double bpm = 90.0;
            const double beatSec = 60.0 / bpm;
            const int totalBeats = 24; // 6 bars of 4/4 = 16.0s exact seamless loop
            double totalDuration = totalBeats * beatSec;
            int totalSamples = (int)Math.Round(totalDuration * SampleRate);
            var mix = new float[totalSamples];

            // Chord progression (MIDI): Dm -> Bb -> Gm -> A7 -> Dm -> A7 (4 beats each)
            int[] bassRoots = { 38, 34, 31, 33, 38, 33 }; // D2, Bb1, G1, A1, D2, A1
            int[][] padChords =
            {
                new[] { 50, 53, 57 }, // D3, F3, A3 (Dm)
                new[] { 46, 50, 53 }, // Bb2, D3, F3 (Bb)
                new[] { 43, 46, 50 }, // G2, Bb2, D3 (Gm)
                new[] { 45, 49, 55 }, // A2, C#3, G3 (A7)
                new[] { 50, 53, 57 }, // Dm
                new[] { 45, 49, 52 }  // A2, C#3, E3 (A)
            };

            // Music-box bell motif (8th-note grid = 48 steps)
            int[] bellNotes =
            {
                74, 77, 81, 77, 82, 81, 77, 74, // Dm
                70, 74, 77, 74, 81, 77, 74, 70, // Bb
                67, 70, 74, 77, 74, 70, 67, -1, // Gm
                69, 73, 76, 79, 76, 73, 69, -1, // A7
                74, 77, 81, 86, 81, 77, 74, 72, // Dm high
                73, 76, 81, 76, 73, 69, 64, -1  // A resolve
            };

            // Layer 1: Cathedral organ & warm dark cello drone
            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SampleRate;
                int bar = Math.Min(bassRoots.Length - 1, (int)(t / (beatSec * 4.0)));
                double barPhase = (t % (beatSec * 4.0)) / (beatSec * 4.0);
                double envBar = Math.Sin(Math.PI * Math.Min(1.0, barPhase * 4.5)) * 0.15 + 0.85;
                double slowBreathe = 0.88 + 0.12 * Math.Sin(TwoPi * t * 0.25);

                double bassFreq = MidiToFreq(bassRoots[bar]);
                double bass = (0.65 * Math.Sin(TwoPi * bassFreq * t) +
                               0.25 * Math.Sin(TwoPi * bassFreq * 2.0 * t) +
                               0.10 * Math.Sin(TwoPi * bassFreq * 3.0 * t)) * 0.26 * slowBreathe;

                double organ = 0.0;
                int[] chord = padChords[bar];
                for (int c = 0; c < chord.Length; c++)
                {
                    double f = MidiToFreq(chord[c]);
                    double vibrato = 1.0 + 0.0025 * Math.Sin(TwoPi * 3.8 * t + c);
                    organ += 0.55 * Math.Sin(TwoPi * f * vibrato * t)
                           + 0.25 * Math.Sin(TwoPi * f * 2.0 * t)
                           + 0.12 * Math.Sin(TwoPi * f * 3.0 * t);
                }

                organ *= (0.125 * envBar * slowBreathe);

                // Subtle graveyard midnight shimmer
                double wind = Math.Sin(TwoPi * 146.83 * t + 1.8 * Math.Sin(TwoPi * 0.3125 * t)) * 0.025;
                mix[i] = (float)(bass + organ + wind);
            }

            // Layer 2: Eerie Music-Box Bell Arpeggio with circular loop wrap
            double stepSec = beatSec * 0.5;
            for (int step = 0; step < bellNotes.Length; step++)
            {
                int midi = bellNotes[step];
                if (midi < 0)
                {
                    continue;
                }

                double freq = MidiToFreq(midi);
                int startSample = (int)Math.Round(step * stepSec * SampleRate);
                int noteLen = (int)Math.Round(1.35 * SampleRate);
                for (int n = 0; n < noteLen; n++)
                {
                    double nt = (double)n / SampleRate;
                    double attack = Math.Min(1.0, nt / 0.008);
                    double decay = Math.Exp(-nt * 3.2);
                    double tone = Math.Sin(TwoPi * freq * nt) * 0.65
                                + Math.Sin(TwoPi * freq * 2.002 * nt) * 0.22 * Math.Exp(-nt * 5.0)
                                + Math.Sin(TwoPi * freq * 3.98 * nt) * 0.13 * Math.Exp(-nt * 8.5);
                    int idx = (startSample + n) % totalSamples;
                    mix[idx] += (float)(tone * attack * decay * 0.24);
                }
            }

            ApplyCircularFeedbackDelay(mix, (int)(beatSec * 0.75 * SampleRate), 0.34f);
            LowPassSmooth(mix, 0.42f);
            NormalizeAndSoftClip(mix, 0.80f);
            return mix;
        }

        /// <summary>
        /// Driving 132 BPM dark-fantasy baroque-synthwave gameplay survival loop (8 bars = ~14.545s seamless).
        /// </summary>
        private static float[] SynthesizeGameplaySurvivalBgm()
        {
            const double bpm = 132.0;
            const double beatSec = 60.0 / bpm;
            const int totalBeats = 32; // 8 bars of 4/4
            double totalDuration = totalBeats * beatSec;
            int totalSamples = (int)Math.Round(totalDuration * SampleRate);
            var mix = new float[totalSamples];

            // 8-bar D harmonic minor progression: Dm, Dm, Bb, C, Gm, A7, Dm, A7
            int[] barBass = { 38, 38, 34, 36, 31, 33, 38, 33 };
            int[][] barChords =
            {
                new[] { 50, 53, 57 }, // Dm
                new[] { 50, 53, 57 }, // Dm
                new[] { 46, 50, 53 }, // Bb
                new[] { 48, 52, 55 }, // C
                new[] { 43, 46, 50 }, // Gm
                new[] { 45, 49, 55 }, // A7
                new[] { 50, 53, 57 }, // Dm
                new[] { 45, 49, 52 }  // A
            };

            // Layer 1: Dark string pad underneath
            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SampleRate;
                int bar = Math.Min(7, (int)(t / (beatSec * 4.0)));
                int[] ch = barChords[bar];
                double pad = 0.0;
                for (int c = 0; c < ch.Length; c++)
                {
                    double f = MidiToFreq(ch[c]);
                    pad += Math.Sin(TwoPi * f * t) * 0.55 + SoftSaw(f * t) * 0.25;
                }

                double pump = 0.72 + 0.28 * Math.Sin(Math.PI * ((t % beatSec) / beatSec));
                mix[i] += (float)(pad * 0.075 * pump);
            }

            // Layer 2: Driving 8th-note gothic synth bassline (64 steps)
            double eighthSec = beatSec * 0.5;
            for (int step = 0; step < 64; step++)
            {
                int bar = step / 8;
                int root = barBass[bar];
                int note = (step % 2 == 1) ? root + 12 : root;
                if (step % 8 == 6) note = root + 7;
                double freq = MidiToFreq(note);

                int start = (int)Math.Round(step * eighthSec * SampleRate);
                int len = (int)Math.Round(eighthSec * 0.92 * SampleRate);
                for (int n = 0; n < len; n++)
                {
                    double nt = (double)n / SampleRate;
                    double attack = Math.Min(1.0, nt / 0.005);
                    double decay = Math.Exp(-nt * 7.2);
                    double osc = 0.62 * Math.Sin(TwoPi * freq * nt) + 0.38 * SoftSaw(freq * nt);
                    int idx = (start + n) % totalSamples;
                    mix[idx] += (float)(osc * attack * decay * 0.29);
                }
            }

            // Layer 3: Baroque dark harpsichord/lead melody (16th/8th motifs over 64 eighth-note steps)
            int[] leadEighths =
            {
                62, 65, 69, 65, 70, 69, 65, 64, // Bar 1 Dm
                62, 65, 69, 74, 73, 74, 69, -1, // Bar 2 Dm peak
                70, 69, 65, 62, 65, 69, 70, 74, // Bar 3 Bb
                72, 69, 67, 64, 67, 72, 76, 72, // Bar 4 C
                70, 67, 65, 62, 67, 70, 74, 70, // Bar 5 Gm
                69, 67, 64, 61, 64, 69, 73, 76, // Bar 6 A7 tension
                74, 70, 69, 65, 69, 74, 77, 74, // Bar 7 Dm climax
                73, 69, 64, 61, 64, 69, 73, -1  // Bar 8 A7 turn
            };

            for (int step = 0; step < leadEighths.Length; step++)
            {
                int midi = leadEighths[step];
                if (midi < 0)
                {
                    continue;
                }

                double freq = MidiToFreq(midi);
                int start = (int)Math.Round(step * eighthSec * SampleRate);
                int len = (int)Math.Round(eighthSec * 1.45 * SampleRate);
                for (int n = 0; n < len; n++)
                {
                    double nt = (double)n / SampleRate;
                    double attack = Math.Min(1.0, nt / 0.006);
                    double decay = Math.Exp(-nt * 6.5);
                    double lead = 0.50 * SoftSaw(freq * nt)
                                + 0.35 * Triangle(freq * nt)
                                + 0.15 * Math.Sin(TwoPi * freq * 2.0 * nt);
                    int idx = (start + n) % totalSamples;
                    mix[idx] += (float)(lead * attack * decay * 0.20);
                }
            }

            // Layer 4: Punchy percussion (Kick, Snare, Crisp Hi-Hat)
            uint noiseSeed = 0x5A17C0DEu;
            for (int beat = 0; beat < totalBeats; beat++)
            {
                int beatStart = (int)Math.Round(beat * beatSec * SampleRate);
                int bInBar = beat % 4;

                // Kick on 0 & 2 (+ syncopated kick on bar 4/8 beat 3.5)
                if (bInBar == 0 || bInBar == 2)
                {
                    AddKick(mix, beatStart, totalSamples, 0.42f);
                }

                // Snare on 1 & 3
                if (bInBar == 1 || bInBar == 3)
                {
                    AddSnare(mix, beatStart, totalSamples, 0.24f, ref noiseSeed);
                }

                // Offbeat hi-hat
                int halfBeat = (int)Math.Round((beat + 0.5) * beatSec * SampleRate);
                AddHiHat(mix, beatStart, totalSamples, 0.06f, ref noiseSeed);
                AddHiHat(mix, halfBeat, totalSamples, 0.10f, ref noiseSeed);
            }

            ApplyCircularFeedbackDelay(mix, (int)(eighthSec * 1.5 * SampleRate), 0.22f);
            LowPassSmooth(mix, 0.58f);
            NormalizeAndSoftClip(mix, 0.86f);
            return mix;
        }

        /// <summary>
        /// Menacing dark overlord resonant growl/dark speech burst for normal Boss dialogue appearances (~1.35s).
        /// </summary>
        private static float[] SynthesizeBossDialogueNormal()
        {
            const double duration = 1.35;
            int totalSamples = (int)Math.Round(duration * SampleRate);
            var samples = new float[totalSamples];
            uint rng = 0xB0551111u;

            double phaseVoice = 0.0;
            double phaseSub = 0.0;
            double phaseF1 = 0.0;
            double phaseF2 = 0.0;

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SampleRate;
                double norm = t / duration;

                // 3-syllable dark speech envelope ("Khh-raa-ghh...")
                double env = Math.Min(1.0, t / 0.06) * Math.Exp(-Math.Max(0.0, t - 0.18) * 2.2);
                double syllable = 0.55 + 0.45 * Math.Pow(Math.Max(0.0, Math.Sin(TwoPi * 2.6 * t + 0.4)), 1.5);
                double totalEnv = env * syllable * (1.0 - Math.Pow(norm, 5.0));

                // Deep pitch drop with guttural rasp
                double f0 = 76.0 - 24.0 * norm + 5.5 * Math.Sin(TwoPi * 26.0 * t);
                double f1 = 340.0 + 130.0 * Math.Sin(TwoPi * 3.2 * t);
                double f2 = 920.0 - 240.0 * norm + 140.0 * Math.Cos(TwoPi * 4.5 * t);

                phaseVoice += TwoPi * f0 / SampleRate;
                phaseSub += TwoPi * (f0 * 0.5) / SampleRate;
                phaseF1 += TwoPi * f1 / SampleRate;
                phaseF2 += TwoPi * f2 / SampleRate;

                double glottal = SoftSaw(phaseVoice / TwoPi);
                double formantVoice = glottal * (0.55 + 0.45 * Math.Sin(phaseF1))
                                    + 0.35 * Math.Sin(phaseF2) * Math.Abs(glottal);
                double subGrowl = Math.Sin(phaseSub) * 0.55;
                double breath = NextNoise(ref rng) * 0.18 * (0.4 + 0.6 * syllable);

                samples[i] = (float)((formantVoice * 0.65 + subGrowl + breath) * totalEnv);
            }

            ApplyLinearEcho(samples, (int)(0.11 * SampleRate), 0.38f);
            ApplyLinearEcho(samples, (int)(0.21 * SampleRate), 0.24f);
            LowPassSmooth(samples, 0.48f);
            NormalizeAndSoftClip(samples, 0.88f);
            return samples;
        }

        /// <summary>
        /// Ferocious enraged demonic Boss Phase 2 transformation roar (~1.85s).
        /// </summary>
        private static float[] SynthesizeBossDialoguePhase2()
        {
            const double duration = 1.85;
            int totalSamples = (int)Math.Round(duration * SampleRate);
            var samples = new float[totalSamples];
            uint rng = 0xB0552222u;

            double phaseMain = 0.0;
            double phaseSub = 0.0;
            double phaseScreech = 0.0;
            double phaseFormant = 0.0;

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SampleRate;
                double norm = t / duration;

                // Shockwave sub-impact + rising rage roar -> decaying abyssal bellow
                double impact = Math.Exp(-t * 11.0) * Math.Sin(TwoPi * (120.0 * Math.Exp(-t * 4.5) + 34.0) * t) * 0.9;
                double roarEnv = Math.Min(1.0, t / 0.12) * Math.Exp(-Math.Max(0.0, t - 0.55) * 1.9) * (1.0 - Math.Pow(norm, 6.0));
                double tremor = 0.78 + 0.22 * Math.Sin(TwoPi * 31.0 * t);

                // Pitch rises fiercely then drops into deep abyssal bellow
                double pitchArc = norm < 0.35
                    ? 82.0 + (norm / 0.35) * 76.0
                    : 158.0 - ((norm - 0.35) / 0.65) * 108.0;
                double f0 = pitchArc + 8.0 * Math.Sin(TwoPi * 38.0 * t);
                double fFormant = 480.0 + 360.0 * Math.Sin(Math.PI * Math.Min(1.0, norm * 1.4));
                double fScreech = f0 * 3.52; // Dissonant tritone/minor overtone

                phaseMain += TwoPi * f0 / SampleRate;
                phaseSub += TwoPi * (f0 * 0.5) / SampleRate;
                phaseScreech += TwoPi * fScreech / SampleRate;
                phaseFormant += TwoPi * fFormant / SampleRate;

                double rawGrowl = Math.Tanh(SoftSaw(phaseMain / TwoPi) * 2.4);
                double ringMod = rawGrowl * (0.60 + 0.40 * Math.Sin(phaseFormant));
                double screech = Math.Tanh(Math.Sin(phaseScreech) * 1.8) * 0.28 * Math.Exp(-Math.Max(0.0, t - 0.25) * 2.2);
                double gritNoise = NextNoise(ref rng) * 0.32 * tremor;
                double sub = Math.Sin(phaseSub) * 0.55;

                samples[i] = (float)(impact + (ringMod * 0.68 + screech + gritNoise + sub) * roarEnv * tremor);
            }

            ApplyLinearEcho(samples, (int)(0.13 * SampleRate), 0.42f);
            ApplyLinearEcho(samples, (int)(0.26 * SampleRate), 0.26f);
            LowPassSmooth(samples, 0.56f);
            NormalizeAndSoftClip(samples, 0.92f);
            return samples;
        }

        /// <summary>Crisp warm gothic UI button click (~0.09s).</summary>
        private static float[] SynthesizeUiClick()
        {
            const double duration = 0.09;
            int totalSamples = (int)Math.Round(duration * SampleRate);
            var samples = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SampleRate;
                double env = Math.Min(1.0, t / 0.003) * Math.Exp(-t * 48.0);
                double f = 760.0 - 260.0 * (t / duration);
                double tone = 0.7 * Math.Sin(TwoPi * f * t) + 0.3 * Math.Sin(TwoPi * f * 1.5 * t);
                samples[i] = (float)(tone * env * 0.55);
            }

            return samples;
        }

        /// <summary>Crisp magical lantern-ember bolt discharge (~0.14s, pleasant during sustained auto-fire).</summary>
        private static float[] SynthesizeWeaponShoot()
        {
            const double duration = 0.14;
            int totalSamples = (int)Math.Round(duration * SampleRate);
            var samples = new float[totalSamples];
            uint rng = 0x1A735B01u;
            double phase = 0.0;
            double sparkPhase = 0.0;

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SampleRate;
                double norm = t / duration;
                double env = Math.Min(1.0, t / 0.004) * Math.Exp(-t * 25.0);

                // Warm lantern spark zip dropping from 1080Hz -> 310Hz
                double freq = 310.0 + 770.0 * Math.Exp(-t * 32.0);
                phase += TwoPi * freq / SampleRate;
                sparkPhase += TwoPi * (freq * 1.5) / SampleRate;

                double body = 0.62 * Math.Sin(phase) + 0.24 * Triangle(sparkPhase / TwoPi);
                double emberFlick = NextNoise(ref rng) * Math.Exp(-t * 42.0) * 0.28;
                double fadeEnd = 1.0 - Math.Pow(norm, 6.0);
                samples[i] = (float)((body + emberFlick) * env * fadeEnd);
            }

            LowPassSmooth(samples, 0.52f);
            NormalizeAndSoftClip(samples, 0.78f);
            return samples;
        }

        /// <summary>Heroic fiery Last-Breath Surge ignition (~0.95s: sub-boom + rising inferno flare + power fifth chord).</summary>
        private static float[] SynthesizeSurgeActivate()
        {
            const double duration = 0.95;
            int totalSamples = (int)Math.Round(duration * SampleRate);
            var samples = new float[totalSamples];
            uint rng = 0x5046E999u;
            double subPhase = 0.0;
            double flamePrev = 0.0;

            // D4, A4, D5, F5 power flare
            double[] chordFreqs = { 293.66, 440.0, 587.33, 698.46 };

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SampleRate;
                double norm = t / duration;

                // Punchy sub-bass ignition drop
                double subFreq = 48.0 + 130.0 * Math.Exp(-t * 14.0);
                subPhase += TwoPi * subFreq / SampleRate;
                double subBoom = Math.Sin(subPhase) * Math.Min(1.0, t / 0.008) * Math.Exp(-t * 6.5) * 0.72;

                // Expanding flame roar (band-shaped noise)
                double rawNoise = NextNoise(ref rng);
                flamePrev += 0.22 * (rawNoise - flamePrev);
                double flameEnv = Math.Min(1.0, t / 0.06) * Math.Exp(-Math.Max(0.0, t - 0.14) * 3.4);
                double flame = flamePrev * flameEnv * 0.68;

                // Rising fiery harmonic shimmer
                double chord = 0.0;
                double riseMult = 0.92 + 0.10 * Math.Min(1.0, t / 0.22);
                for (int c = 0; c < chordFreqs.Length; c++)
                {
                    double f = chordFreqs[c] * riseMult;
                    chord += (0.65 * Math.Sin(TwoPi * f * t) + 0.35 * SoftSaw(f * t)) * (0.28 / (1.0 + c * 0.15));
                }

                double chordEnv = Math.Min(1.0, t / 0.05) * Math.Exp(-Math.Max(0.0, t - 0.18) * 3.1);
                double fadeOut = 1.0 - Math.Pow(norm, 6.0);
                samples[i] = (float)((subBoom + flame + chord * chordEnv) * fadeOut);
            }

            ApplyLinearEcho(samples, (int)(0.09 * SampleRate), 0.32f);
            LowPassSmooth(samples, 0.58f);
            NormalizeAndSoftClip(samples, 0.92f);
            return samples;
        }

        /// <summary>Expanding radial firewall pulse for Ember Nova (~0.52s: resonant flame whoosh + warm crackle bloom).</summary>
        private static float[] SynthesizeEmberNova()
        {
            const double duration = 0.52;
            int totalSamples = (int)Math.Round(duration * SampleRate);
            var samples = new float[totalSamples];
            uint rng = 0xE3B3400Au;
            double sweepPhase = 0.0;
            double lp1 = 0.0;
            double lp2 = 0.0;

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SampleRate;
                double norm = t / duration;

                // Warm low-mid thermal burst thump
                double thumpFreq = 62.0 + 175.0 * Math.Exp(-t * 16.0);
                sweepPhase += TwoPi * thumpFreq / SampleRate;
                double thump = Math.Sin(sweepPhase) * Math.Min(1.0, t / 0.008) * Math.Exp(-t * 9.5) * 0.58;

                // Whooshing fire ring expansion (sweeping low-pass noise)
                double raw = NextNoise(ref rng);
                double cutoff = 0.10 + 0.38 * Math.Sin(Math.PI * Math.Min(1.0, norm * 1.15));
                lp1 += cutoff * (raw - lp1);
                lp2 += (cutoff * 0.75) * (lp1 - lp2);
                double whooshEnv = Math.Min(1.0, t / 0.045) * Math.Exp(-Math.Max(0.0, t - 0.10) * 5.2);

                // Subtle ember crackle pops
                double crackle = (Math.Abs(raw) > 0.94 ? raw : 0.0) * 0.45 * Math.Exp(-t * 4.5);
                double fadeOut = 1.0 - Math.Pow(norm, 5.0);

                samples[i] = (float)((thump + (lp2 * 1.65) * whooshEnv + crackle) * fadeOut);
            }

            ApplyLinearEcho(samples, (int)(0.065 * SampleRate), 0.25f);
            LowPassSmooth(samples, 0.54f);
            NormalizeAndSoftClip(samples, 0.88f);
            return samples;
        }

        private static void AddKick(float[] mix, int start, int totalSamples, float gain)
        {
            int len = (int)(0.19 * SampleRate);
            double phase = 0.0;
            for (int n = 0; n < len; n++)
            {
                double t = (double)n / SampleRate;
                double freq = 46.0 + 118.0 * Math.Exp(-t * 28.0);
                phase += TwoPi * freq / SampleRate;
                double env = Math.Min(1.0, t / 0.002) * Math.Exp(-t * 16.0);
                int idx = (start + n) % totalSamples;
                mix[idx] += (float)(Math.Sin(phase) * env * gain);
            }
        }

        private static void AddSnare(float[] mix, int start, int totalSamples, float gain, ref uint seed)
        {
            int len = (int)(0.14 * SampleRate);
            for (int n = 0; n < len; n++)
            {
                double t = (double)n / SampleRate;
                double body = Math.Sin(TwoPi * (195.0 - 65.0 * t / 0.14) * t) * Math.Exp(-t * 26.0) * 0.45;
                double snap = NextNoise(ref seed) * Math.Exp(-t * 24.0) * 0.55;
                int idx = (start + n) % totalSamples;
                mix[idx] += (float)((body + snap) * gain);
            }
        }

        private static void AddHiHat(float[] mix, int start, int totalSamples, float gain, ref uint seed)
        {
            int len = (int)(0.045 * SampleRate);
            double prev = 0.0;
            for (int n = 0; n < len; n++)
            {
                double t = (double)n / SampleRate;
                double raw = NextNoise(ref seed);
                double hp = raw - prev * 0.85;
                prev = raw;
                double env = Math.Exp(-t * 78.0);
                int idx = (start + n) % totalSamples;
                mix[idx] += (float)(hp * env * gain);
            }
        }

        private static void ApplyCircularFeedbackDelay(float[] samples, int delaySamples, float feedback)
        {
            if (delaySamples <= 0 || delaySamples >= samples.Length)
            {
                return;
            }

            var copy = new float[samples.Length];
            Array.Copy(samples, copy, samples.Length);
            for (int i = 0; i < samples.Length; i++)
            {
                int src1 = (i - delaySamples + samples.Length) % samples.Length;
                int src2 = (i - delaySamples * 2 + samples.Length * 2) % samples.Length;
                samples[i] = copy[i] + copy[src1] * feedback + copy[src2] * (feedback * feedback * 0.6f);
            }
        }

        private static void ApplyLinearEcho(float[] samples, int delaySamples, float gain)
        {
            for (int i = delaySamples; i < samples.Length; i++)
            {
                samples[i] += samples[i - delaySamples] * gain;
            }
        }

        private static void LowPassSmooth(float[] samples, float alpha)
        {
            float clamped = Mathf.Clamp(alpha, 0.05f, 1.0f);
            float y = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                y += clamped * (samples[i] - y);
                samples[i] = y;
            }
        }

        private static void NormalizeAndSoftClip(float[] samples, float targetPeak)
        {
            float peak = 0.0001f;
            for (int i = 0; i < samples.Length; i++)
            {
                float s = (float)Math.Tanh(samples[i] * 1.15);
                samples[i] = s;
                float a = Math.Abs(s);
                if (a > peak) peak = a;
            }

            float scale = targetPeak / peak;
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = Mathf.Clamp(samples[i] * scale, -0.98f, 0.98f);
            }
        }

        private static double MidiToFreq(int midiNote) => 440.0 * Math.Pow(2.0, (midiNote - 69) / 12.0);

        private static double SoftSaw(double cycles)
        {
            double frac = cycles - Math.Floor(cycles);
            return (2.0 * frac - 1.0) * 0.75 + 0.25 * Math.Sin(TwoPi * frac);
        }

        private static double Triangle(double cycles)
        {
            double frac = cycles - Math.Floor(cycles);
            return 1.0 - 4.0 * Math.Abs(frac - 0.5);
        }

        private static double NextNoise(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return ((state & 0xFFFFu) / 32768.0) - 1.0;
        }

        private static void WriteAndImportWav(string assetPath, float[] samples, bool isMusic)
        {
            string fullPath = Path.GetFullPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));

            int dataBytes = samples.Length * 2;
            using (var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // Mono
                bw.Write(SampleRate);
                bw.Write(SampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);

                for (int i = 0; i < samples.Length; i++)
                {
                    short pcm = (short)Mathf.Clamp(Mathf.RoundToInt(samples[i] * 32767f), short.MinValue, short.MaxValue);
                    bw.Write(pcm);
                }
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(assetPath) is AudioImporter importer)
            {
                importer.forceToMono = true;
                importer.loadInBackground = false;
                var settings = importer.defaultSampleSettings;
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = isMusic ? 0.65f : 0.85f;
                settings.preloadAudioData = true;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
            }
        }

        private static void EnsureFolderExists(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            string normalized = folderPath.Replace('\\', '/');
            int slashIndex = normalized.LastIndexOf('/');
            string parent = slashIndex > 0 ? normalized.Substring(0, slashIndex) : "Assets";
            string name = slashIndex > 0 ? normalized.Substring(slashIndex + 1) : normalized;
            if (!AssetDatabase.IsValidFolder(parent))
            {
                EnsureFolderExists(parent);
            }

            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
