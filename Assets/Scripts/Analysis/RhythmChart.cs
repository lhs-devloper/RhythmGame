using UnityEngine;

namespace RhythmGame.Analysis
{
    /// <summary>곡 + 분석 결과(BPM, 박, 온셋, 노트)를 담는 채보 에셋.</summary>
    [CreateAssetMenu(fileName = "RhythmChart", menuName = "Rhythm Game/Rhythm Chart")]
    public class RhythmChart : ScriptableObject
    {
        [Header("곡 정보 (비우면 오디오 파일 이름을 쓴다)")]
        public string title;
        public string artist;

        public AudioClip audioClip;
        public RhythmAnalysisSettings settings = new RhythmAnalysisSettings();
        public RhythmAnalysisResult analysis = new RhythmAnalysisResult();

        public string DisplayTitle => !string.IsNullOrEmpty(title) ? title : audioClip != null ? audioClip.name : name;
    }
}
