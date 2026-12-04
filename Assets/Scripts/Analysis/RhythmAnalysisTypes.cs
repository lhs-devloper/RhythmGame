using System;
using System.Collections.Generic;
using UnityEngine;

namespace RhythmGame.Analysis
{
    public enum FrequencyBand
    {
        Low = 0,  // 킥, 베이스
        Mid = 1,  // 스네어, 보컬, 멜로디
        High = 2, // 하이햇, 심벌
    }

    [Serializable]
    public struct Onset
    {
        public float time;      // 초
        public float strength;  // 0..1
        public FrequencyBand band;
    }

    [Serializable]
    public struct ChartNote
    {
        public float time;      // 초
        public float beat;      // 첫 박 기준 박자 위치 (0 = 첫 박)
        public int lane;
        public FrequencyBand band;
        public float strength;  // 0..1
    }

    [Serializable]
    public class RhythmAnalysisSettings
    {
        [Header("STFT")]
        [Tooltip("FFT 프레임 크기 (2의 거듭제곱)")]
        public int frameSize = 2048;
        [Tooltip("프레임 간격(샘플). 작을수록 시간 해상도가 높아짐")]
        public int hopSize = 512;

        [Header("주파수 대역 (Hz)")]
        public float lowBandMaxHz = 250f;
        public float midBandMaxHz = 2500f;

        [Header("템포")]
        public float minBpm = 70f;
        public float maxBpm = 180f;
        [Tooltip("BPM 후보가 애매할 때 선호할 템포")]
        public float preferredBpm = 120f;
        [Tooltip("검출된 BPM을 정수로 반올림")]
        public bool roundBpmToInteger = false;

        [Header("온셋 검출")]
        [Tooltip("주변 평균 대비 배수. 클수록 강한 타격만 검출")]
        public float thresholdMultiplier = 1.4f;
        [Tooltip("0..1 정규화 엔벨로프에 더하는 최소 임계값")]
        [Range(0f, 1f)] public float thresholdOffset = 0.05f;
        [Tooltip("온셋 사이 최소 간격(초)")]
        public float minOnsetInterval = 0.08f;

        [Header("노트 생성")]
        [Min(1)] public int laneCount = 4;
        [Tooltip("노트를 박자 그리드에 스냅")]
        public bool quantize = true;
        [Tooltip("한 박을 몇 칸으로 나눌지 (4 = 16분음표)")]
        [Min(1)] public int subdivision = 4;
        [Tooltip("노트 사이 최소 간격(초). 난이도 조절용")]
        public float minNoteInterval = 0.1f;
        [Tooltip("이 세기 미만의 온셋은 노트로 만들지 않음")]
        [Range(0f, 1f)] public float minNoteStrength = 0.1f;

        public void Validate()
        {
            if (!Fft.IsPowerOfTwo(frameSize)) frameSize = Mathf.ClosestPowerOfTwo(Mathf.Max(frameSize, 256));
            hopSize = Mathf.Clamp(hopSize, 32, frameSize);
            minBpm = Mathf.Max(20f, minBpm);
            maxBpm = Mathf.Max(minBpm + 1f, maxBpm);
            preferredBpm = Mathf.Clamp(preferredBpm, minBpm, maxBpm);
            midBandMaxHz = Mathf.Max(lowBandMaxHz + 1f, midBandMaxHz);
            laneCount = Mathf.Max(1, laneCount);
            subdivision = Mathf.Max(1, subdivision);
            minOnsetInterval = Mathf.Max(0f, minOnsetInterval);
            minNoteInterval = Mathf.Max(0f, minNoteInterval);
        }
    }

    [Serializable]
    public class RhythmAnalysisResult
    {
        public int sampleRate;
        public float duration;
        public float bpm;
        [Tooltip("첫 박의 시간(초). 박 = firstBeatTime + k * 60/bpm")]
        public float firstBeatTime;
        public List<float> beats = new List<float>();
        public List<Onset> onsets = new List<Onset>();
        public List<ChartNote> notes = new List<ChartNote>();

        /// <summary>프레임 간격(초). onsetEnvelope 인덱스 → 시간 변환에 사용.</summary>
        public float hopTime;
        /// <summary>엔벨로프 0번 인덱스의 시간(초).</summary>
        public float envelopeStartTime;
        /// <summary>0..1 정규화된 온셋 강도 곡선 (시각화용, 에셋에는 저장하지 않음).</summary>
        [NonSerialized] public float[] onsetEnvelope;

        public float BeatInterval => bpm > 0f ? 60f / bpm : 0f;
    }
}
