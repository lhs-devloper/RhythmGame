using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace RhythmGame.Analysis.Tests
{
    public class RhythmAnalyzerTests
    {
        const int SampleRate = 44100;

        // ------------------------------------------------------------ 합성 신호

        static void AddKick(float[] buf, float time)
        {
            int start = (int)(time * SampleRate);
            int len = (int)(0.25f * SampleRate);
            for (int i = 0; i < len && start + i < buf.Length; i++)
            {
                float t = i / (float)SampleRate;
                float freq = 50f + 70f * MathF.Exp(-t / 0.02f);
                buf[start + i] += 0.8f * MathF.Exp(-t / 0.06f) * MathF.Sin(2f * MathF.PI * freq * t);
            }
        }

        static void AddHat(float[] buf, float time, Random rng)
        {
            int start = (int)(time * SampleRate);
            int len = (int)(0.06f * SampleRate);
            float prev = 0f;
            for (int i = 0; i < len && start + i < buf.Length; i++)
            {
                float t = i / (float)SampleRate;
                float noise = (float)(rng.NextDouble() * 2 - 1);
                buf[start + i] += 0.3f * MathF.Exp(-t / 0.015f) * (noise - prev); // 1차 차분 = 고역 통과
                prev = noise;
            }
        }

        static float[] KickTrack(float bpm, float firstBeat, float seconds, out List<float> kicks)
        {
            var buf = new float[(int)(seconds * SampleRate)];
            kicks = new List<float>();
            float period = 60f / bpm;
            for (float t = firstBeat; t < seconds - 0.3f; t += period)
            {
                AddKick(buf, t);
                kicks.Add(t);
            }
            return buf;
        }

        static float CircularError(float a, float b, float period)
        {
            float d = Math.Abs(a - b) % period;
            return Math.Min(d, period - d);
        }

        // ------------------------------------------------------------ 테스트

        [Test]
        public void Fft_SinePeaksAtExpectedBin()
        {
            const int n = 1024, bin = 37;
            var re = new float[n];
            var im = new float[n];
            for (int i = 0; i < n; i++) re[i] = MathF.Sin(2f * MathF.PI * bin * i / n);
            Fft.Forward(re, im);

            int peak = 0;
            float peakMag = 0f;
            for (int k = 0; k <= n / 2; k++)
            {
                float m = re[k] * re[k] + im[k] * im[k];
                if (m > peakMag) { peakMag = m; peak = k; }
            }
            Assert.AreEqual(bin, peak);
            Assert.AreEqual(n / 2f, MathF.Sqrt(peakMag), 1f);
        }

        [TestCase(120f, 0.30f)]
        [TestCase(97f, 0.85f)]
        [TestCase(150f, 0.10f)]
        public void KickTrack_DetectsBpmAndFirstBeat(float bpm, float firstBeat)
        {
            var audio = KickTrack(bpm, firstBeat, 30f, out _);
            var r = RhythmAnalyzer.Analyze(audio, SampleRate);

            Assert.AreEqual(bpm, r.bpm, 0.5f, "BPM");
            Assert.Less(CircularError(r.firstBeatTime, firstBeat, 60f / bpm), 0.025f, $"첫 박 {r.firstBeatTime:F3}s");
        }

        [Test]
        public void KickTrack_OnsetsMatchKicks()
        {
            var audio = KickTrack(120f, 0.3f, 20f, out var kicks);
            var r = RhythmAnalyzer.Analyze(audio, SampleRate);

            Assert.AreEqual(kicks.Count, r.onsets.Count, 1, "온셋 개수");
            foreach (var onset in r.onsets)
            {
                float err = kicks.Min(k => Math.Abs(k - onset.time));
                Assert.Less(err, 0.03f, $"온셋 {onset.time:F3}s가 킥과 어긋남");
                Assert.AreEqual(FrequencyBand.Low, onset.band);
            }
        }

        [Test]
        public void KickAndHat_SeparatesBandsAndLanes()
        {
            const float bpm = 110f, first = 0.5f;
            var rng = new Random(1234);
            var audio = KickTrack(bpm, first, 20f, out var kicks);
            float period = 60f / bpm;
            var hats = kicks.Select(k => k + period / 2f).Where(t => t < 19.5f).ToList();
            foreach (var h in hats) AddHat(audio, h, rng);

            var r = RhythmAnalyzer.Analyze(audio, SampleRate);

            Assert.AreEqual(bpm, r.bpm, 0.5f, "BPM (하이햇 때문에 2배로 잡히면 안 됨)");

            int kickHits = r.onsets.Count(o => o.band == FrequencyBand.Low && kicks.Any(k => Math.Abs(k - o.time) < 0.03f));
            int hatHits = r.onsets.Count(o => o.band == FrequencyBand.High && hats.Any(h => Math.Abs(h - o.time) < 0.03f));
            Assert.GreaterOrEqual(kickHits, kicks.Count - 1, "킥 → Low 대역");
            Assert.GreaterOrEqual(hatHits, hats.Count - 1, "하이햇 → High 대역");

            var settings = new RhythmAnalysisSettings();
            foreach (var note in r.notes.Where(n => n.band == FrequencyBand.Low)) Assert.AreEqual(0, note.lane);
            foreach (var note in r.notes.Where(n => n.band == FrequencyBand.High)) Assert.That(note.lane, Is.InRange(2, settings.laneCount - 1));
        }

        [Test]
        public void Notes_AreQuantizedToGrid()
        {
            var audio = KickTrack(128f, 0.2f, 15f, out _);
            var settings = new RhythmAnalysisSettings { subdivision = 4 };
            var r = RhythmAnalyzer.Analyze(audio, SampleRate, settings);

            Assert.IsNotEmpty(r.notes);
            for (int i = 0; i < r.notes.Count; i++)
            {
                var note = r.notes[i];
                float slots = note.beat * settings.subdivision;
                Assert.AreEqual(Math.Round(slots), slots, 1e-3, $"노트 {i}가 그리드 밖");
                if (i > 0) Assert.GreaterOrEqual(note.time, r.notes[i - 1].time);
            }
        }

        [Test]
        public void Silence_ReturnsEmptyResult()
        {
            var r = RhythmAnalyzer.Analyze(new float[SampleRate * 5], SampleRate);
            Assert.AreEqual(0f, r.bpm);
            Assert.IsEmpty(r.onsets);
            Assert.IsEmpty(r.notes);
            Assert.IsEmpty(r.beats);
        }

        [Test]
        public void TooShortInput_DoesNotThrow()
        {
            var r = RhythmAnalyzer.Analyze(new float[100], SampleRate);
            Assert.AreEqual(0f, r.bpm);
            Assert.IsEmpty(r.notes);
        }
    }
}
