using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace RhythmGame.Analysis.Editor
{
    /// <summary>곡을 넣고 리듬(BPM, 박, 온셋, 노트)을 분석해 RhythmChart 에셋으로 저장하는 창.</summary>
    public class RhythmAnalyzerWindow : EditorWindow
    {
        [SerializeField] AudioClip clip;
        [SerializeField] RhythmAnalysisSettings settings = new RhythmAnalysisSettings();

        RhythmAnalysisResult result;
        string error;
        SerializedObject serializedWindow;
        Vector2 scroll;
        float viewStart;
        float viewLength = 8f;

        static readonly Color BeatColor = new Color(1f, 1f, 1f, 0.25f);
        static readonly Color EnvelopeColor = new Color(0.4f, 0.8f, 1f, 0.9f);
        static readonly Color[] BandColors =
        {
            new Color(1f, 0.45f, 0.35f), // Low
            new Color(0.5f, 1f, 0.5f),   // Mid
            new Color(1f, 0.9f, 0.35f),  // High
        };

        [MenuItem("Tools/Rhythm Game/Rhythm Analyzer")]
        public static void Open() => GetWindow<RhythmAnalyzerWindow>("Rhythm Analyzer");

        void OnEnable() => serializedWindow = new SerializedObject(this);

        void OnGUI()
        {
            serializedWindow.Update();
            scroll = EditorGUILayout.BeginScrollView(scroll);

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(serializedWindow.FindProperty(nameof(clip)), new GUIContent("곡 (AudioClip)"));
            if (EditorGUI.EndChangeCheck()) { result = null; error = null; }

            EditorGUILayout.PropertyField(serializedWindow.FindProperty(nameof(settings)), new GUIContent("분석 설정"), true);
            serializedWindow.ApplyModifiedProperties();

            DrawLoadTypeWarning();

            using (new EditorGUI.DisabledScope(clip == null))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("분석", GUILayout.Height(28))) RunAnalysis();
                using (new EditorGUI.DisabledScope(result == null))
                {
                    if (GUILayout.Button("채보 에셋으로 저장", GUILayout.Height(28))) SaveChart();
                }
            }

            if (!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error, MessageType.Error);
            if (result != null) DrawResult();

            EditorGUILayout.EndScrollView();
        }

        void DrawLoadTypeWarning()
        {
            if (clip == null) return;
            var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(clip)) as AudioImporter;
            if (importer == null || importer.defaultSampleSettings.loadType == AudioClipLoadType.DecompressOnLoad) return;

            EditorGUILayout.HelpBox("샘플을 읽으려면 Load Type이 'Decompress On Load'여야 합니다.", MessageType.Warning);
            if (GUILayout.Button("Load Type을 Decompress On Load로 변경"))
            {
                var s = importer.defaultSampleSettings;
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                importer.defaultSampleSettings = s;
                importer.SaveAndReimport();
            }
        }

        void RunAnalysis()
        {
            error = null;
            result = null;
            try
            {
                EditorUtility.DisplayProgressBar("Rhythm Analyzer", "샘플 읽는 중...", 0f);
                if (!RhythmAnalyzer.TryGetMonoSamples(clip, out var mono, out var err)) { error = err; return; }
                result = RhythmAnalyzer.Analyze(mono, clip.frequency, settings,
                    p => EditorUtility.DisplayProgressBar("Rhythm Analyzer", "리듬 분석 중...", p));
                viewStart = Mathf.Max(0f, result.firstBeatTime - 0.5f);
            }
            catch (Exception e)
            {
                error = e.Message;
                Debug.LogException(e);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        void SaveChart()
        {
            string clipPath = AssetDatabase.GetAssetPath(clip);
            string dir = string.IsNullOrEmpty(clipPath) ? "Assets" : Path.GetDirectoryName(clipPath).Replace('\\', '/');
            string path = $"{dir}/{clip.name}_Chart.asset";

            var chart = AssetDatabase.LoadAssetAtPath<RhythmChart>(path);
            bool isNew = chart == null;
            if (isNew) chart = CreateInstance<RhythmChart>();
            else Undo.RecordObject(chart, "Update Rhythm Chart");

            chart.audioClip = clip;
            chart.settings = JsonUtility.FromJson<RhythmAnalysisSettings>(JsonUtility.ToJson(settings));
            chart.analysis = JsonUtility.FromJson<RhythmAnalysisResult>(JsonUtility.ToJson(result));

            if (isNew) AssetDatabase.CreateAsset(chart, path);
            else EditorUtility.SetDirty(chart);
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(chart);
            Debug.Log($"[Rhythm Analyzer] 채보 저장: {path} (BPM {result.bpm:F2}, 노트 {result.notes.Count}개)");
        }

        void DrawResult()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("분석 결과", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("BPM", result.bpm > 0f ? result.bpm.ToString("F2") : "검출 실패");
            EditorGUILayout.LabelField("첫 박", $"{result.firstBeatTime:F3} s");
            EditorGUILayout.LabelField("길이", $"{result.duration:F1} s");
            EditorGUILayout.LabelField("박 / 온셋 / 노트", $"{result.beats.Count} / {result.onsets.Count} / {result.notes.Count}");

            int low = 0, mid = 0, high = 0;
            foreach (var n in result.notes)
            {
                if (n.band == FrequencyBand.Low) low++;
                else if (n.band == FrequencyBand.Mid) mid++;
                else high++;
            }
            EditorGUILayout.LabelField("노트 대역 (저/중/고)", $"{low} / {mid} / {high}");

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("타임라인", EditorStyles.boldLabel);
            viewLength = EditorGUILayout.Slider("보기 길이 (초)", viewLength, 1f, Mathf.Max(1f, result.duration));
            viewStart = EditorGUILayout.Slider("시작 (초)", viewStart, 0f, Mathf.Max(0f, result.duration - viewLength));

            var rect = GUILayoutUtility.GetRect(10f, 160f, GUILayout.ExpandWidth(true));
            DrawTimeline(rect);
            EditorGUILayout.LabelField("빨강=저역(킥)  초록=중역(스네어/보컬)  노랑=고역(하이햇)  흰 선=박", EditorStyles.miniLabel);
        }

        void DrawTimeline(Rect rect)
        {
            if (Event.current.type != EventType.Repaint) return;
            EditorGUI.DrawRect(rect, new Color(0.12f, 0.12f, 0.12f));

            float t0 = viewStart, t1 = viewStart + viewLength;
            float Px(float t) => rect.x + (t - t0) / (t1 - t0) * rect.width;

            float envHeight = rect.height * 0.6f;
            float laneTop = rect.y + envHeight;
            float laneHeight = (rect.height - envHeight) / Mathf.Max(1, settings.laneCount);

            foreach (var b in result.beats)
            {
                if (b < t0 || b > t1) continue;
                EditorGUI.DrawRect(new Rect(Px(b), rect.y, 1f, rect.height), BeatColor);
            }

            var env = result.onsetEnvelope;
            if (env != null && env.Length > 0)
            {
                for (int x = 0; x < (int)rect.width; x++)
                {
                    float ta = t0 + x / rect.width * viewLength;
                    float tb = t0 + (x + 1) / rect.width * viewLength;
                    int ia = Mathf.Max(0, Mathf.FloorToInt((ta - result.envelopeStartTime) / result.hopTime));
                    int ib = Mathf.Min(env.Length - 1, Mathf.CeilToInt((tb - result.envelopeStartTime) / result.hopTime));
                    float v = 0f;
                    for (int i = ia; i <= ib; i++) v = Mathf.Max(v, env[i]);
                    float h = v * (envHeight - 4f);
                    EditorGUI.DrawRect(new Rect(rect.x + x, rect.y + envHeight - h, 1f, h), EnvelopeColor);
                }
            }

            foreach (var n in result.notes)
            {
                if (n.time < t0 || n.time > t1) continue;
                var r = new Rect(Px(n.time) - 3f, laneTop + n.lane * laneHeight + 2f, 6f, Mathf.Max(2f, laneHeight - 4f));
                EditorGUI.DrawRect(r, BandColors[(int)n.band]);
            }
        }
    }
}
