using System.Collections.Generic;
using RhythmGame.Analysis;
using UnityEngine;

namespace RhythmGame.Game
{
    public enum Difficulty { Easy, Normal, Hard, Expert }

    /// <summary>
    /// 난이도 = 같은 분석 결과에서 노트를 얼마나 촘촘히 뽑을지.
    /// 곡을 다시 분석하지 않고 저장된 온셋에서 노트만 다시 만든다.
    /// </summary>
    public static class Difficulties
    {
        public static readonly Difficulty[] All = { Difficulty.Easy, Difficulty.Normal, Difficulty.Hard, Difficulty.Expert };

        public static string Label(Difficulty d) => d switch
        {
            Difficulty.Easy => "EASY",
            Difficulty.Normal => "NORMAL",
            Difficulty.Hard => "HARD",
            _ => "EXPERT",
        };

        public static Color Color(Difficulty d) => d switch
        {
            Difficulty.Easy => Palette.Good,
            Difficulty.Normal => Palette.AccentNote,
            Difficulty.Hard => Palette.BeatNote,
            _ => Palette.Miss,
        };

        /// <summary>
        /// 노트 생성 설정. 박 격자(subdivision)가 거칠수록, 최소 간격·최소 세기가 클수록 쉬워진다.
        /// EASY는 박마다, NORMAL은 8분, HARD·EXPERT는 16분음표까지 쓴다.
        /// </summary>
        public static RhythmAnalysisSettings Settings(Difficulty d, float bpm, RhythmAnalysisSettings basis = null)
        {
            var s = basis != null ? JsonUtility.FromJson<RhythmAnalysisSettings>(JsonUtility.ToJson(basis)) : new RhythmAnalysisSettings();
            s.quantize = true;
            float beat = bpm > 0f ? 60f / bpm : 0.5f;
            // 최소 간격은 박 길이에 맞춘다 — 격자 한 칸보다 살짝 짧게 잡아야 그 격자의 노트가 이어서 나올 수 있다.
            // 빠른 곡에서도 사람이 칠 수 있게 초 단위 하한을 둔다.
            switch (d)
            {
                case Difficulty.Easy:   s.subdivision = 1; s.minNoteInterval = Mathf.Max(beat * 0.95f, 0.36f);  s.minNoteStrength = 0.45f; break;
                case Difficulty.Normal: s.subdivision = 2; s.minNoteInterval = Mathf.Max(beat * 0.475f, 0.2f);  s.minNoteStrength = 0.38f; break;
                case Difficulty.Hard:   s.subdivision = 4; s.minNoteInterval = Mathf.Max(beat * 0.24f, 0.12f);  s.minNoteStrength = 0.18f; break;
                default:                s.subdivision = 4; s.minNoteInterval = Mathf.Max(beat * 0.2f, 0.08f);   s.minNoteStrength = 0.04f; break;
            }
            return s;
        }

        /// <summary>난이도에 맞춘 노트. 온셋이 저장돼 있지 않은 옛 채보는 원래 노트를 그대로 쓴다.</summary>
        public static List<ChartNote> Notes(RhythmAnalysisResult analysis, Difficulty d, RhythmAnalysisSettings basis = null)
        {
            if (analysis == null) return new List<ChartNote>();
            if (analysis.onsets == null || analysis.onsets.Count == 0 || analysis.bpm <= 0f) return analysis.notes;
            return RhythmAnalyzer.BuildNotes(analysis, Settings(d, analysis.bpm, basis));
        }

        /// <summary>초당 노트 수로 매기는 레벨 (1~15).</summary>
        public static int Level(int noteCount, float length) => Mathf.Clamp(Mathf.CeilToInt(noteCount / Mathf.Max(1f, length) * 2.5f), 1, 15);
    }
}
