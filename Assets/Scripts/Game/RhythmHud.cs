using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RhythmGame.Game
{
    /// <summary>타이틀·플레이 HUD·결과 화면. 컨트롤러 이벤트만 구독한다.</summary>
    public class RhythmHud : MonoBehaviour
    {
        public RhythmGameController game;
        public RhythmStageBase stage;

        [Header("타이틀 문구")]
        public string title = "PULSE LINE";
        public string subtitle = "흘러오는 노트가 링에 겹칠 때 맞는 키를 누르세요";
        [Tooltip("타이틀 화면의 부제·시작 안내 높이 (화면 비율). 무대와 겹치면 조정")]
        public float subtitleY = 0.755f;
        public float promptY = 0.44f;

        Font font;
        RectTransform root;
        GameObject titleGroup, playGroup, resultGroup, guideGroup;
        Text promptText, scoreText, comboText, comboLabel, judgeText, errorText;
        Text bannerText, statsText, resultPrompt, progressText;
        RectTransform gaugeFill, judgeRect, comboRect, bannerRect, progressFill, progressHead;
        Image gaugeFillImage, flash;
        readonly System.Collections.Generic.List<Image> keyCaps = new System.Collections.Generic.List<Image>();

        float judgeAge = 99f, comboAge = 99f, endAge = 99f, flashAge = 99f;
        float shownGauge, shownScore;
        Color flashColor;

        void Start()
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 32);
            BuildCanvas();
            game.StateChanged += OnStateChanged;
            game.Judged += OnJudged;
            game.MashHit += OnMashHit;
            game.RunReset += OnReset;
            OnReset();
            OnStateChanged(game.State);
        }

        void OnDestroy()
        {
            if (game == null) return;
            game.StateChanged -= OnStateChanged;
            game.Judged -= OnJudged;
            game.MashHit -= OnMashHit;
            game.RunReset -= OnReset;
        }

        // ------------------------------------------------------------ 이벤트

        void OnReset()
        {
            shownGauge = game.Gauge;
            shownScore = 0f;
            judgeAge = comboAge = 99f;
            judgeText.text = errorText.text = "";
        }

        void OnStateChanged(RunState s)
        {
            titleGroup.SetActive(s == RunState.Ready);
            playGroup.SetActive(s != RunState.Ready);
            resultGroup.SetActive(s == RunState.Cleared || s == RunState.Failed);
            guideGroup.SetActive(!resultGroup.activeSelf);

            if (s == RunState.Cleared || s == RunState.Failed)
            {
                bool clear = s == RunState.Cleared;
                endAge = 0f;
                flashAge = 0f;
                flashColor = clear ? Palette.Perfect : Palette.Miss;
                bannerText.text = clear ? "CLEAR!" : "FAILED";
                bannerText.color = clear ? Palette.Perfect : Palette.Miss;
                statsText.text =
                    $"점수  {game.Score:N0}" + (game.NewRecord ? $"   <color=#{ColorUtility.ToHtmlStringRGB(Palette.Perfect)}>NEW RECORD!</color>" : "") + "\n" +
                    $"<color=#{ColorUtility.ToHtmlStringRGB(Palette.TextDim)}>{Difficulties.Label(game.difficulty)} 최고 점수  {game.BestScore:N0}</color>\n" +
                    $"정확도  {game.Accuracy * 100f:F1}%\n" +
                    $"최대 콤보  {game.MaxCombo}\n" +
                    (clear ? "" : $"진행  {Progress * 100f:F0}%  ({FormatTime(Mathf.Max(0f, game.SongTime))} / {FormatTime(game.SongLength)})\n") +
                    $"<color=#{ColorUtility.ToHtmlStringRGB(Palette.Perfect)}>PERFECT {game.Perfects}</color>   " +
                    $"<color=#{ColorUtility.ToHtmlStringRGB(Palette.Good)}>GOOD {game.Goods}</color>   " +
                    $"<color=#{ColorUtility.ToHtmlStringRGB(Palette.Miss)}>MISS {game.Misses}</color>";
            }
        }

        void OnJudged(RhythmGameController.NoteState note, Judgement j, float error)
        {
            judgeAge = 0f;
            judgeText.text = j == Judgement.Perfect ? "PERFECT" : j == Judgement.Good ? "GOOD" : "MISS";
            judgeText.color = j == Judgement.Perfect ? Palette.Perfect : j == Judgement.Good ? Palette.Good : Palette.Miss;
            errorText.text = j == Judgement.Miss || Mathf.Abs(error) > game.missWindow ? "" : (error < 0f ? "FAST" : "SLOW");
            if (j == Judgement.Perfect) errorText.text = "";
            // 롱노트 끝·연타 결과는 무엇에 대한 판정인지 밝힌다
            if (note.kind == NoteKind.Hold && note.tailDone && note.judged && note.result != Judgement.Miss)
                errorText.text = j == Judgement.Miss ? "일찍 뗐어요" : "롱노트 완료";
            if (note.kind == NoteKind.Mash) errorText.text = $"연타 {note.hits} / {note.required}";
            if (j != Judgement.Miss) comboAge = 0f;
        }

        void OnMashHit(RhythmGameController.NoteState note)
        {
            judgeAge = 0.1f; // 팝 없이 바로 보이게
            judgeText.text = $"연타! {note.hits}";
            judgeText.color = note.hits >= note.required ? Palette.Perfect : Palette.Text;
            errorText.text = $"목표 {note.required}";
            comboAge = 0f;
        }

        // ------------------------------------------------------------ 매 프레임

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            judgeAge += dt; comboAge += dt; endAge += dt; flashAge += dt;

            // 타이틀 안내 문구 깜빡임
            promptText.color = Palette.WithAlpha(Palette.Text, 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / 1.6f));

            // 판정 팝업: 0.6 → 1 (OutBack), 0.5초 뒤 사라짐
            float js = Mathf.Lerp(0.6f, 1f, Ease.OutBack(judgeAge / 0.15f));
            judgeRect.localScale = Vector3.one * js;
            judgeRect.anchoredPosition = new Vector2(judgeRect.anchoredPosition.x, 0f) + Vector2.up * (12f * Ease.OutCubic(judgeAge / 0.5f));
            float ja = 1f - Mathf.Clamp01((judgeAge - 0.35f) / 0.2f);
            judgeText.color = Palette.WithAlpha(judgeText.color, ja);
            errorText.color = Palette.WithAlpha(Palette.TextDim, ja);

            // 콤보
            bool showCombo = game.Combo >= 2;
            comboText.enabled = comboLabel.enabled = showCombo;
            comboText.text = game.Combo.ToString();
            comboRect.localScale = Vector3.one * (1f + 0.25f * (1f - Ease.OutCubic(comboAge / 0.15f)));

            // 점수 카운트업, 게이지 트윈
            shownScore = Mathf.MoveTowards(shownScore, game.Score, Mathf.Max(1500f, (game.Score - shownScore) * 8f) * dt);
            scoreText.text = Mathf.RoundToInt(shownScore).ToString("N0");
            shownGauge = Mathf.Lerp(shownGauge, game.Gauge, 1f - Mathf.Exp(-12f * dt));
            gaugeFill.anchorMax = new Vector2(shownGauge, 1f);
            gaugeFillImage.color = shownGauge < 0.25f ? Palette.Miss : shownGauge > 0.8f ? Palette.Perfect : Palette.Good;

            // 곡 진행도
            float elapsed = Mathf.Clamp(game.SongTime, 0f, game.SongLength);
            float progress = Progress;
            progressFill.anchorMax = new Vector2(progress, 1f);
            progressHead.anchorMin = progressHead.anchorMax = new Vector2(progress, 0.5f);
            progressText.text = $"{FormatTime(elapsed)} / {FormatTime(game.SongLength)}   <color=#{ColorUtility.ToHtmlStringRGB(Palette.TextDim)}>남은 {FormatTime(game.SongLength - elapsed)}</color>";

            // 키 가이드: 누르면 밝아짐
            var kb = Keyboard.current;
            var guideCaps = game.KeyGuide;
            for (int i = 0; i < keyCaps.Count && i < guideCaps.Count; i++)
            {
                bool down = false;
                if (kb != null) foreach (var key in guideCaps[i].keys) down |= kb[key].isPressed;
                var c = game.LaneColor(guideCaps[i].lane);
                keyCaps[i].color = down ? c : Palette.WithAlpha(c, 0.3f);
            }

            // 결과 배너 + 플래시
            bannerRect.localScale = Vector3.one * Ease.OutBack(endAge / 0.35f);
            resultPrompt.color = Palette.WithAlpha(Palette.Text, endAge < 0.8f ? 0f : 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / 1.6f));
            flash.color = Palette.WithAlpha(flashColor, 0.5f * (1f - Ease.OutCubic(flashAge / 0.3f)));
        }

        // ------------------------------------------------------------ UI 구성

        void BuildCanvas()
        {
            var canvasGo = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            root = (RectTransform)canvasGo.transform;

            // 판정/콤보 위치는 무대가 정한다 (월드 → 화면 정규화 좌표)
            Vector2 judgeVp = new Vector2(0.16f, 0.77f), comboVp = new Vector2(0.16f, 0.45f);
            var cam = Camera.main;
            if (cam != null)
            {
                judgeVp = cam.WorldToViewportPoint(stage.JudgeAnchor);
                comboVp = cam.WorldToViewportPoint(stage.ComboAnchor);
            }

            // --- 타이틀
            titleGroup = Group("Title");
            var titleText = Label(titleGroup.transform, title, 120, Palette.Perfect, new Vector2(0.5f, 0.86f), FontStyle.Bold);
            Shadow(titleText);
            Label(titleGroup.transform, subtitle, 30, Palette.TextDim, new Vector2(0.5f, subtitleY));
            promptText = Label(titleGroup.transform, "SPACE  키를 눌러 시작", 40, Palette.Text, new Vector2(0.5f, promptY), FontStyle.Bold);
            // 이번 곡 + 메뉴로 돌아가는 법
            string menuHint = GameSession.MenuAvailable ? "      ESC  메뉴로" : "";
            Label(titleGroup.transform, $"♪  {game.SongTitle}      {Mathf.RoundToInt(game.Bpm)} BPM      <color=#{ColorUtility.ToHtmlStringRGB(Difficulties.Color(game.difficulty))}><b>{Difficulties.Label(game.difficulty)}</b></color>      {(game.BestScore > 0 ? $"최고 {game.BestScore:N0}" : "기록 없음")}{menuHint}", 26, Palette.TextDim, new Vector2(0.5f, 0.955f));

            // --- 플레이 HUD
            playGroup = Group("Play");
            Label(playGroup.transform, "SCORE", 24, Palette.TextDim, new Vector2(0.03f, 0.95f), FontStyle.Normal, TextAnchor.UpperLeft);
            scoreText = Label(playGroup.transform, "0", 56, Palette.Text, new Vector2(0.03f, 0.92f), FontStyle.Bold, TextAnchor.UpperLeft);

            var gaugeBg = Panel(playGroup.transform, "Gauge", Palette.Track, new Vector2(0.62f, 0.9f), new Vector2(0.97f, 0.94f));
            var fill = Panel(gaugeBg.transform, "Fill", Palette.Good, Vector2.zero, Vector2.one);
            gaugeFill = (RectTransform)fill.transform;
            gaugeFillImage = fill;
            Label(playGroup.transform, "GAUGE", 24, Palette.TextDim, new Vector2(0.97f, 0.97f), FontStyle.Normal, TextAnchor.UpperRight);

            // 곡 진행도: 점수와 게이지 사이
            var progressBg = Panel(playGroup.transform, "Progress", Palette.Track, new Vector2(0.24f, 0.913f), new Vector2(0.56f, 0.927f));
            var pFill = Panel(progressBg.transform, "Fill", Palette.TextDim, Vector2.zero, Vector2.one);
            progressFill = (RectTransform)pFill.transform;
            var head = Panel(progressBg.transform, "Head", Palette.Target, Vector2.zero, Vector2.zero);
            progressHead = (RectTransform)head.transform;
            progressHead.sizeDelta = new Vector2(6f, 30f);
            Label(playGroup.transform, "PROGRESS", 24, Palette.TextDim, new Vector2(0.24f, 0.97f), FontStyle.Normal, TextAnchor.UpperLeft);
            progressText = Label(playGroup.transform, "", 24, Palette.Text, new Vector2(0.56f, 0.97f), FontStyle.Normal, TextAnchor.UpperRight);

            judgeText = Label(playGroup.transform, "", 64, Palette.Perfect, judgeVp, FontStyle.Bold);
            Shadow(judgeText);
            judgeRect = judgeText.rectTransform;
            errorText = Label(judgeText.transform, "", 26, Palette.TextDim, new Vector2(0.5f, 0.5f));
            errorText.rectTransform.anchoredPosition = new Vector2(0f, -48f);

            comboText = Label(playGroup.transform, "", 72, Palette.Text, comboVp, FontStyle.Bold);
            Shadow(comboText);
            comboRect = comboText.rectTransform;
            comboLabel = Label(playGroup.transform, "COMBO", 24, Palette.TextDim, new Vector2(comboVp.x, comboVp.y - 0.06f));

            // --- 키 가이드 (항상 표시). 키캡 폭은 글자 수에 맞추고, 짝수 개면 가운데를 살짝 띄운다
            var guide = Group("KeyGuide");
            guideGroup = guide;
            var caps = game.KeyGuide;
            float capW = 0.03f + 0.015f * caps[0].label.Length, gap = 0.012f;
            float total = caps.Count * capW + (caps.Count - 1) * gap;
            for (int i = 0; i < caps.Count && stage.ShowKeyCaps; i++)
            {
                float x = 0.5f - total / 2f + i * (capW + gap) + capW / 2f;
                if (caps.Count % 2 == 0) x += (i < caps.Count / 2 ? -1f : 1f) * 0.02f;
                var cap = Panel(guide.transform, "Key" + caps[i].label, game.LaneColor(caps[i].lane), new Vector2(x - capW / 2f, 0.06f), new Vector2(x + capW / 2f, 0.14f));
                keyCaps.Add(cap);
                Label(cap.transform, caps[i].label, 40, Palette.Background, new Vector2(0.5f, 0.5f), FontStyle.Bold);
            }
            Label(guide.transform, game.KeyGuideText, 24, Palette.TextDim, new Vector2(0.5f, stage.ShowKeyCaps ? 0.2f : 0.035f));

            // --- 결과
            resultGroup = Group("Result");
            var scrim = Panel(resultGroup.transform, "Scrim", Palette.WithAlpha(Palette.Shadow, 0.9f), Vector2.zero, Vector2.one);
            scrim.raycastTarget = false;
            bannerText = Label(resultGroup.transform, "CLEAR!", 140, Palette.Perfect, new Vector2(0.5f, 0.72f), FontStyle.Bold);
            Shadow(bannerText);
            bannerRect = bannerText.rectTransform;
            statsText = Label(resultGroup.transform, "", 40, Palette.Text, new Vector2(0.5f, 0.47f));
            statsText.lineSpacing = 1.15f;
            statsText.rectTransform.sizeDelta = new Vector2(1400f, 400f);
            resultPrompt = Label(resultGroup.transform, GameSession.MenuAvailable ? "SPACE  다시 하기      ESC  메뉴로" : "SPACE  다시 하기", 36, Palette.Text, new Vector2(0.5f, 0.24f), FontStyle.Bold);

            flash = Panel(root, "Flash", Palette.WithAlpha(Palette.Perfect, 0f), Vector2.zero, Vector2.one);
            flash.raycastTarget = false;
        }

        float Progress => game.SongLength > 0f ? Mathf.Clamp01(game.SongTime / game.SongLength) : 0f;

        static string FormatTime(float seconds)
        {
            int s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return $"{s / 60}:{s % 60:00}";
        }

        GameObject Group(string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(root, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return go;
        }

        Text Label(Transform parent, string text, int size, Color color, Vector2 anchor, FontStyle style = FontStyle.Normal, TextAnchor align = TextAnchor.MiddleCenter)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = align == TextAnchor.UpperLeft ? new Vector2(0f, 1f) : align == TextAnchor.UpperRight ? new Vector2(1f, 1f) : new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(1200f, size * 1.6f);
            var t = go.GetComponent<Text>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            t.raycastTarget = false;
            return t;
        }

        static void Shadow(Text t)
        {
            var s = t.gameObject.AddComponent<Shadow>();
            s.effectColor = Palette.WithAlpha(Palette.Shadow, 0.9f);
            s.effectDistance = new Vector2(3f, -3f);
        }

        static Image Panel(Transform parent, string name, Color color, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }
    }
}
