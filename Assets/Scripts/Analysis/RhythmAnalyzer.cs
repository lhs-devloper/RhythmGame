using System;
using System.Collections.Generic;
using UnityEngine;

namespace RhythmGame.Analysis
{
    /// <summary>
    /// 오디오에서 리듬을 추출한다.
    /// 1) STFT → 대역별(저/중/고) 스펙트럴 플럭스로 온셋 강도 곡선 계산
    /// 2) 적응형 임계값 피크 검출로 온셋(타격 지점) 추출
    /// 3) 자기상관으로 BPM 추정 후, 콤 필터로 BPM·첫 박 위치 정밀화
    /// 4) 온셋을 박자 그리드에 스냅하고 대역에 따라 레인을 배치해 노트 생성
    /// 고정 템포 곡을 가정한다 (곡 중간 템포 변화는 지원하지 않음).
    /// </summary>
    public static class RhythmAnalyzer
    {
        // 플럭스 프레임 f의 시간 = (f * hop + frameSize * TimeBiasFraction) / sampleRate
        const float TimeBiasFraction = 0.67f; // 합성 킥/하이햇으로 측정한 지연 보정 (평균 오차 ~0ms)
        const int BandCount = 3;

        /// <summary>AudioClip을 분석한다. 에디터에서는 Load Type이 Decompress On Load여야 샘플을 읽을 수 있다.</summary>
        public static RhythmAnalysisResult Analyze(AudioClip clip, RhythmAnalysisSettings settings = null, Action<float> progress = null)
        {
            if (!TryGetMonoSamples(clip, out var mono, out var error))
                throw new InvalidOperationException(error);
            return Analyze(mono, clip.frequency, settings, progress);
        }

        public static bool TryGetMonoSamples(AudioClip clip, out float[] mono, out string error)
        {
            mono = null;
            error = null;
            if (clip == null) { error = "AudioClip이 없습니다."; return false; }
            if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();

            int channels = Mathf.Max(1, clip.channels);
            var data = new float[clip.samples * channels];
            if (!clip.GetData(data, 0))
            {
                error = $"'{clip.name}'의 샘플을 읽을 수 없습니다. Import 설정의 Load Type을 'Decompress On Load'로 바꿔 주세요.";
                return false;
            }

            if (channels == 1) { mono = data; return true; }
            mono = new float[clip.samples];
            float inv = 1f / channels;
            for (int i = 0, s = 0; i < mono.Length; i++)
            {
                float sum = 0f;
                for (int c = 0; c < channels; c++) sum += data[s++];
                mono[i] = sum * inv;
            }
            return true;
        }

        public static RhythmAnalysisResult Analyze(float[] mono, int sampleRate, RhythmAnalysisSettings settings = null, Action<float> progress = null)
        {
            if (mono == null) throw new ArgumentNullException(nameof(mono));
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            settings ??= new RhythmAnalysisSettings();
            settings.Validate();

            int n = settings.frameSize, hop = settings.hopSize;
            var result = new RhythmAnalysisResult
            {
                sampleRate = sampleRate,
                duration = mono.Length / (float)sampleRate,
                hopTime = hop / (float)sampleRate,
                envelopeStartTime = n * TimeBiasFraction / sampleRate,
            };

            int frames = mono.Length >= n ? (mono.Length - n) / hop + 1 : 0;
            if (frames < 4)
            {
                result.onsetEnvelope = Array.Empty<float>();
                return result;
            }

            var bandFlux = ComputeBandFlux(mono, sampleRate, frames, settings, p => progress?.Invoke(p * 0.8f));
            var env = CombineBands(bandFlux, frames);
            result.onsetEnvelope = env;

            result.onsets = PickOnsets(env, bandFlux, result, settings);
            progress?.Invoke(0.85f);

            EstimateTempo(env, result, settings);
            progress?.Invoke(0.95f);

            BuildBeats(result);
            result.notes = BuildNotes(result, settings);
            progress?.Invoke(1f);
            return result;
        }

        // ---------------------------------------------------------------- 스펙트럴 플럭스

        static float[][] ComputeBandFlux(float[] mono, int sampleRate, int frames, RhythmAnalysisSettings s, Action<float> progress)
        {
            int n = s.frameSize, hop = s.hopSize, bins = n / 2;
            var window = new float[n];
            for (int i = 0; i < n; i++) window[i] = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * i / (n - 1));

            int lowMax = Mathf.Clamp(Mathf.RoundToInt(s.lowBandMaxHz * n / sampleRate), 1, bins - 2);
            int midMax = Mathf.Clamp(Mathf.RoundToInt(s.midBandMaxHz * n / sampleRate), lowMax + 1, bins - 1);
            float[] binsPerBand = { lowMax, midMax - lowMax, bins - midMax };

            var flux = new float[BandCount][];
            for (int b = 0; b < BandCount; b++) flux[b] = new float[frames];

            var re = new float[n];
            var im = new float[n];
            var prev = new float[bins + 1];
            var cur = new float[bins + 1];
            float magScale = 2f / n;
            const float compression = 1000f;

            for (int f = 0; f < frames; f++)
            {
                int off = f * hop;
                for (int i = 0; i < n; i++)
                {
                    re[i] = mono[off + i] * window[i];
                    im[i] = 0f;
                }
                Fft.Forward(re, im);

                float low = 0f, mid = 0f, high = 0f;
                for (int k = 1; k <= bins; k++)
                {
                    float mag = Mathf.Sqrt(re[k] * re[k] + im[k] * im[k]) * magScale;
                    float v = Mathf.Log(1f + compression * mag);
                    cur[k] = v;
                    float d = v - prev[k];
                    if (d <= 0f || f == 0) continue;
                    if (k <= lowMax) low += d;
                    else if (k <= midMax) mid += d;
                    else high += d;
                }
                flux[0][f] = low / binsPerBand[0];
                flux[1][f] = mid / binsPerBand[1];
                flux[2][f] = high / binsPerBand[2];
                (prev, cur) = (cur, prev);

                if ((f & 255) == 0) progress?.Invoke(f / (float)frames);
            }
            return flux;
        }

        /// <summary>각 대역을 평균으로 정규화(대역별 상대 활동량)한 뒤 합쳐 0..1 엔벨로프를 만든다. bandFlux도 정규화된 값으로 바뀐다.</summary>
        static float[] CombineBands(float[][] bandFlux, int frames)
        {
            var env = new float[frames];
            var means = new float[BandCount];
            float maxMean = 0f;
            for (int b = 0; b < BandCount; b++)
            {
                double sum = 0;
                for (int i = 0; i < frames; i++) sum += bandFlux[b][i];
                means[b] = (float)(sum / frames);
                maxMean = Mathf.Max(maxMean, means[b]);
            }

            for (int b = 0; b < BandCount; b++)
            {
                var band = bandFlux[b];
                // 거의 비어 있는 대역(누설 잡음뿐)이 과도하게 증폭되지 않도록 하한을 둔다
                float mean = Mathf.Max(means[b], maxMean * 0.25f);
                if (mean <= 1e-9f) { Array.Clear(band, 0, frames); continue; }
                float inv = 1f / mean;
                for (int i = 0; i < frames; i++)
                {
                    band[i] *= inv;
                    env[i] += band[i];
                }
            }
            NormalizeToMax(env);
            return env;
        }

        static void NormalizeToMax(float[] a)
        {
            float max = 0f;
            for (int i = 0; i < a.Length; i++) if (a[i] > max) max = a[i];
            if (max <= 0f) return;
            float inv = 1f / max;
            for (int i = 0; i < a.Length; i++) a[i] *= inv;
        }

        // ---------------------------------------------------------------- 온셋 검출

        static List<Onset> PickOnsets(float[] env, float[][] bandFlux, RhythmAnalysisResult r, RhythmAnalysisSettings s)
        {
            var onsets = new List<Onset>();
            int frames = env.Length;
            int maxW = Mathf.Max(1, Mathf.RoundToInt(0.03f / r.hopTime));
            int preAvg = Mathf.Max(1, Mathf.RoundToInt(0.10f / r.hopTime));
            int postAvg = Mathf.Max(1, Mathf.RoundToInt(0.07f / r.hopTime));
            int minGap = Mathf.RoundToInt(s.minOnsetInterval / r.hopTime);
            int last = int.MinValue / 2;

            for (int i = 0; i < frames; i++)
            {
                float v = env[i];
                if (v < s.thresholdOffset) continue;

                bool isPeak = true;
                for (int j = Mathf.Max(0, i - maxW); j <= Mathf.Min(frames - 1, i + maxW) && isPeak; j++)
                {
                    if (j < i ? env[j] >= v : env[j] > v) isPeak = false;
                }
                if (!isPeak) continue;

                int a = Mathf.Max(0, i - preAvg), b = Mathf.Min(frames - 1, i + postAvg);
                float sum = 0f;
                for (int j = a; j <= b; j++) sum += env[j];
                float mean = sum / (b - a + 1);
                if (v < mean * s.thresholdMultiplier + s.thresholdOffset) continue;
                if (i - last < minGap) continue;

                last = i;
                onsets.Add(new Onset
                {
                    time = FrameTime(r, i),
                    strength = v,
                    band = DominantBand(bandFlux, i),
                });
            }
            return onsets;
        }

        static FrequencyBand DominantBand(float[][] bandFlux, int i)
        {
            int best = 0;
            float bestV = float.MinValue;
            for (int b = 0; b < BandCount; b++)
            {
                if (bandFlux[b][i] > bestV) { bestV = bandFlux[b][i]; best = b; }
            }
            return (FrequencyBand)best;
        }

        static float FrameTime(RhythmAnalysisResult r, float frame) => r.envelopeStartTime + frame * r.hopTime;

        // ---------------------------------------------------------------- 템포 / 박 위치

        static void EstimateTempo(float[] env, RhythmAnalysisResult r, RhythmAnalysisSettings s)
        {
            var smooth = Smooth(env, 1);
            int frames = smooth.Length;
            float mean = 0f;
            for (int i = 0; i < frames; i++) mean += smooth[i];
            mean /= frames;
            var c = new float[frames];
            for (int i = 0; i < frames; i++) c[i] = smooth[i] - mean;

            int minLag = Mathf.Max(1, Mathf.FloorToInt(60f / (s.maxBpm * r.hopTime)));
            int maxLag = Mathf.Min(frames - 2, Mathf.CeilToInt(60f / (s.minBpm * r.hopTime)));
            if (maxLag <= minLag + 1) return;

            var score = new float[maxLag + 2];
            for (int lag = minLag - 1; lag <= maxLag + 1; lag++)
            {
                if (lag < 1) continue;
                double ac = 0;
                for (int i = 0; i + lag < frames; i++) ac += c[i] * c[i + lag];
                ac /= frames - lag;
                float bpm = 60f / (lag * r.hopTime);
                float octaves = Mathf.Log(bpm / s.preferredBpm, 2f);
                score[lag] = (float)ac * Mathf.Exp(-0.5f * octaves * octaves);
            }

            int best = minLag;
            for (int lag = minLag; lag <= maxLag; lag++) if (score[lag] > score[best]) best = lag;
            if (score[best] <= 0f) return;

            // 포물선 보간으로 소수 단위 lag
            float y0 = score[best - 1], y1 = score[best], y2 = score[best + 1];
            float denom = y0 - 2f * y1 + y2;
            float frac = Mathf.Abs(denom) > 1e-12f ? Mathf.Clamp(0.5f * (y0 - y2) / denom, -0.5f, 0.5f) : 0f;
            float coarseBpm = 60f / ((best + frac) * r.hopTime);

            // 콤 필터로 BPM과 위상(첫 박)을 함께 정밀화
            float bestBpm = coarseBpm, bestOffset = 0f, bestScore = float.MinValue;
            float range = Mathf.Max(1f, coarseBpm * 0.02f);
            for (float bpm = coarseBpm - range; bpm <= coarseBpm + range; bpm += 0.01f)
            {
                var (offset, sc) = BestPhase(smooth, r, bpm);
                if (sc > bestScore) { bestScore = sc; bestBpm = bpm; bestOffset = offset; }
            }

            if (s.roundBpmToInteger)
            {
                bestBpm = Mathf.Round(bestBpm);
                bestOffset = BestPhase(smooth, r, bestBpm).offset;
            }

            r.bpm = bestBpm;
            r.firstBeatTime = bestOffset;
        }

        static (float offset, float score) BestPhase(float[] env, RhythmAnalysisResult r, float bpm)
        {
            const int phaseSteps = 96;
            float period = 60f / bpm;
            float bestOffset = 0f, bestScore = float.MinValue;
            for (int p = 0; p < phaseSteps; p++)
            {
                float offset = period * p / phaseSteps;
                float sum = 0f;
                int count = 0;
                for (float t = offset; t < r.duration; t += period)
                {
                    sum += Sample(env, (t - r.envelopeStartTime) / r.hopTime);
                    count++;
                }
                float sc = count > 0 ? sum / count : 0f;
                if (sc > bestScore) { bestScore = sc; bestOffset = offset; }
            }
            return (bestOffset, bestScore);
        }

        static float Sample(float[] a, float x)
        {
            if (x < 0f || x > a.Length - 1) return 0f;
            int i = (int)x;
            if (i >= a.Length - 1) return a[a.Length - 1];
            float t = x - i;
            return a[i] + (a[i + 1] - a[i]) * t;
        }

        static float[] Smooth(float[] a, int radius)
        {
            var o = new float[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                float sum = 0f, w = 0f;
                for (int k = -radius; k <= radius; k++)
                {
                    int j = i + k;
                    if (j < 0 || j >= a.Length) continue;
                    float wk = radius + 1 - Mathf.Abs(k);
                    sum += a[j] * wk;
                    w += wk;
                }
                o[i] = sum / w;
            }
            return o;
        }

        static void BuildBeats(RhythmAnalysisResult r)
        {
            r.beats.Clear();
            if (r.bpm <= 0f) return;
            float period = 60f / r.bpm;
            for (int k = 0; ; k++)
            {
                float t = r.firstBeatTime + k * period;
                if (t >= r.duration) break;
                r.beats.Add(t);
            }
        }

        // ---------------------------------------------------------------- 노트 생성

        /// <summary>
        /// 분석해 둔 온셋·박으로 노트를 (다시) 만든다. 무거운 분석 없이 밀도만 바꿀 수 있어 난이도별 채보에 쓴다.
        /// </summary>
        public static List<ChartNote> BuildNotes(RhythmAnalysisResult r, RhythmAnalysisSettings s)
        {
            s.Validate();
            var notes = new List<ChartNote>();
            float period = r.BeatInterval;
            float grid = period > 0f ? period / s.subdivision : 0f;
            var laneCursor = new int[BandCount];

            foreach (var onset in r.onsets)
            {
                if (onset.strength < s.minNoteStrength) continue;

                float t = onset.time;
                if (s.quantize && grid > 0f)
                    t = r.firstBeatTime + Mathf.Round((t - r.firstBeatTime) / grid) * grid;
                if (t < 0f || t > r.duration) continue;

                if (notes.Count > 0 && t - notes[notes.Count - 1].time < s.minNoteInterval - 1e-4f)
                {
                    // 너무 가까우면 더 강한 쪽만 남긴다
                    if (onset.strength <= notes[notes.Count - 1].strength) continue;
                    notes.RemoveAt(notes.Count - 1);
                }

                notes.Add(new ChartNote
                {
                    time = t,
                    beat = period > 0f ? (t - r.firstBeatTime) / period : 0f,
                    lane = AssignLane(onset.band, s.laneCount, laneCursor),
                    band = onset.band,
                    strength = onset.strength,
                });
            }
            return notes;
        }

        /// <summary>레인을 저/중/고 대역에 나눠 배정하고, 대역 안에서는 번갈아 사용한다.</summary>
        static int AssignLane(FrequencyBand band, int laneCount, int[] cursor)
        {
            int b = (int)band;
            int start = b * laneCount / BandCount;
            int end = (b + 1) * laneCount / BandCount;
            if (end <= start) return Mathf.Min(start, laneCount - 1);
            int lane = start + cursor[b] % (end - start);
            cursor[b]++;
            return lane;
        }
    }
}
