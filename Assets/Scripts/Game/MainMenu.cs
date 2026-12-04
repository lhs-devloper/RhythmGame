using System;
using System.Collections.Generic;
using RhythmGame.Analysis;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace RhythmGame.Game
{
    /// <summary>
    /// 메인 메뉴: ① 리듬게임 스타일 선택 → ② 노래 선택 → 그 스타일의 게임 씬을 고른 곡으로 연다.
    /// 키보드(방향키·ENTER·ESC)와 마우스 클릭 모두 된다. 노래를 고르는 동안 곡 일부를 미리 들려준다.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class MainMenu : MonoBehaviour
    {
        [Serializable]
        public class ModeEntry
        {
            public GameMode mode;
            [Tooltip("이 스타일을 플레이하는 씬 이름 (Build Settings에 있어야 함)")]
            public string scene;
            public string title;
            [TextArea] public string description;
            public string keys;
        }

        public List<ModeEntry> modes = new List<ModeEntry>
        {
            new ModeEntry { mode = GameMode.Line,   scene = "RhythmPlay",   title = "PULSE LINE",  keys = "D  F  J  K",  description = "오른쪽에서 흘러오는 노트를\n한 줄 타깃에서 친다" },
            new ModeEntry { mode = GameMode.Drop,   scene = "RhythmTrio",   title = "QUAD DROP",   keys = "D  F  J  K",  description = "위에서 떨어지는 노트를\n네 레인 판정선에서 친다" },
            new ModeEntry { mode = GameMode.Radial, scene = "RhythmRadial", title = "RADIAL",      keys = "방향키",       description = "네 방향에서 모여드는 노트를\n온 방향의 키로 친다" },
            new ModeEntry { mode = GameMode.Runner, scene = "RhythmRunner", title = "BEAT RUNNER", keys = "↑  ↓",       description = "달리면서 박자에 맞춰\n점프와 슬라이드" },
            new ModeEntry { mode = GameMode.Move,   scene = "RhythmMove",   title = "BEAT STEP",   keys = "방향키",       description = "격자 위를 박자에 맞춰\n한 칸씩 이동한다" },
        };

        [Header("노래 목록")]
        public List<RhythmChart> songs = new List<RhythmChart>();
        [Tooltip("목록 끝에 자동 생성 데모곡을 넣는다")]
        public bool includeDemoSong = true;

        [Header("미리 듣기")]
        [Range(0f, 1f)] public float previewVolume = 0.6f;
        [Tooltip("곡의 어디서부터 들려줄지 (0~1)")]
        [Range(0f, 0.9f)] public float previewStart = 0.35f;

        enum Page { Mode, Song }

        class SongInfo
        {
            public RhythmChart chart;     // null = 데모곡
            public SongLibrary.Entry entry; // 플레이어가 등록한 곡이면 채워진다
            public string title, artist;
            public float bpm, length;
            public RhythmAnalysisResult analysis;
            public RhythmAnalysisSettings settings;
            public AudioClip builtinClip;
            readonly Dictionary<Difficulty, List<float>> noteTimes = new Dictionary<Difficulty, List<float>>();

            /// <summary>그 난이도로 만든 노트의 시간들 (처음 물을 때 한 번만 만든다).</summary>
            public List<float> NoteTimes(Difficulty d)
            {
                if (noteTimes.TryGetValue(d, out var list)) return list;
                list = new List<float>();
                if (analysis != null)
                    foreach (var n in Difficulties.Notes(analysis, d, settings)) list.Add(n.time);
                return noteTimes[d] = list;
            }

            public AudioClip Clip => entry == null ? builtinClip : entry.ClipReady ? entry.chart.audioClip : null;
            public bool Analyzed => entry == null || entry.state == SongLibrary.State.Ready;
        }

        class Card
        {
            public RectTransform root;
            public Image frame, body;
            public CanvasGroup group;
        }

        class Row
        {
            public RectTransform root;
            public Image frame, body, strip, progress;
            public Text title, sub, best;
        }

        const int VisibleRows = 5;
        const int GraphBins = 56;

        readonly List<SongInfo> builtinSongs = new List<SongInfo>();
        readonly List<SongInfo> songInfos = new List<SongInfo>();
        readonly List<Card> cards = new List<Card>();
        readonly List<Row> rows = new List<Row>();
        readonly List<Image> graphBars = new List<Image>();

        Page page = Page.Mode;
        int modeIndex, songIndex, firstRow;
        float pageAge, selectAge, startAge, leaving = -1f;
        string leavingScene;

        // 내 노래 (등록 → 자동 분석)
        int libraryVersion = -1;
        Difficulty difficulty;
        readonly List<(Image body, Text label)> difficultyTabs = new List<(Image, Text)>();
        float rescanTimer, toastAge = 99f, deleteArmed = -1f;
        bool playWhenLoaded;

        AudioSource preview;
        float previewTarget;
        RectTransform canvasRoot, rowArea;
        CanvasGroup modePage, songPage;
        Text songHeaderMode, detailTitle, detailArtist, detailStats, detailBest, detailDensity, songCount, toast, graphCaption;
        Image detailAccent, fade;

        SongInfo Current => songInfos.Count > 0 ? songInfos[Mathf.Clamp(songIndex, 0, songInfos.Count - 1)] : null;

        Color ModeColor(int i) => modes[i].mode switch
        {
            GameMode.Line => Palette.BeatNote,
            GameMode.Drop => Palette.AccentNote,
            GameMode.Radial => Palette.RadialUp,
            GameMode.Runner => Palette.TrioMid,
            _ => Palette.Good,
        };

        // ------------------------------------------------------------ 시작

        void Start()
        {
            var cam = Camera.main;
            if (cam != null)
            {
                cam.backgroundColor = Palette.Background;
                cam.clearFlags = CameraClearFlags.SolidColor;
            }
            preview = GetComponent<AudioSource>();
            preview.playOnAwake = false;
            preview.loop = true;
            preview.volume = 0f;

            difficulty = GameSession.Difficulty;
            CollectSongs();
            if (FindAnyObjectByType<EventSystem>() == null)
                new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            BuildCanvas();
            SongLibrary.Refresh(); // 노래 폴더의 새 곡은 여기서 자동 분석이 시작된다
            SyncLibrary(force: true);

            // 게임에서 돌아왔으면 방금 그 스타일의 노래 선택 화면으로
            if (GameSession.HasMenuCursor)
            {
                modeIndex = Mathf.Clamp(GameSession.MenuModeIndex, 0, modes.Count - 1);
                songIndex = Mathf.Clamp(GameSession.MenuSongIndex, 0, Mathf.Max(0, songInfos.Count - 1));
                ShowPage(Page.Song);
            }
            else ShowPage(Page.Mode);
        }

        void CollectSongs()
        {
            foreach (var c in songs)
            {
                if (c == null || c.audioClip == null || c.analysis == null) continue;
                var info = new SongInfo
                {
                    chart = c, title = c.DisplayTitle, artist = string.IsNullOrEmpty(c.artist) ? "아티스트 미상" : c.artist,
                    bpm = c.analysis.bpm, length = c.audioClip.length, analysis = c.analysis, settings = c.settings, builtinClip = c.audioClip,
                };
                builtinSongs.Add(info);
            }
            if (includeDemoSong)
            {
                // 게임 씬이 쓰는 것과 같은 설정으로 데모곡을 만들고 분석한다
                var clip = ProceduralAssets.MakeDemoSong(out var samples, out int rate);
                var settings = new RhythmAnalysisSettings { subdivision = 4, minNoteInterval = 0.2f, minNoteStrength = 0.25f };
                var analysis = RhythmAnalyzer.Analyze(samples, rate, settings);
                var info = new SongInfo
                {
                    chart = null, title = "데모곡", artist = "자동 생성 (드럼 · 베이스)",
                    bpm = analysis.bpm, length = clip.length, analysis = analysis, settings = settings, builtinClip = clip,
                };
                builtinSongs.Add(info);
            }
        }

        static SongInfo FromEntry(SongLibrary.Entry e)
        {
            var info = new SongInfo
            {
                entry = e, chart = e.chart, title = e.title,
                artist = string.IsNullOrEmpty(e.artist) ? "아티스트 미상" : e.artist,
            };
            if (e.state == SongLibrary.State.Ready && e.chart != null)
            {
                var a = e.chart.analysis;
                info.bpm = a.bpm;
                info.length = a.duration;
                info.analysis = a;
                info.settings = e.chart.settings;
            }
            return info;
        }

        /// <summary>내 노래 목록이 바뀌었으면 곡 목록·줄을 다시 만든다. 고르고 있던 곡은 그대로 고른 채로.</summary>
        void SyncLibrary(bool force = false)
        {
            if (!force && libraryVersion == SongLibrary.Version) return;
            libraryVersion = SongLibrary.Version;

            var keepEntry = Current?.entry;
            var keepChart = Current?.chart;
            bool hadSelection = Current != null;

            songInfos.Clear();
            songInfos.AddRange(builtinSongs);
            foreach (var e in SongLibrary.Entries) songInfos.Add(FromEntry(e));

            if (hadSelection && !force)
            {
                int found = songInfos.FindIndex(s => keepEntry != null ? s.entry == keepEntry : s.entry == null && s.chart == keepChart);
                if (found >= 0) songIndex = found;
            }
            songIndex = Mathf.Clamp(songIndex, 0, Mathf.Max(0, songInfos.Count - 1));
            RebuildRows();
            if (page == Page.Song) RefreshSongPage();
        }

        // ------------------------------------------------------------ 노래 등록

        void RegisterSong()
        {
            if (!FilePicker.Supported)
            {
                SongLibrary.OpenFolder();
                ShowToast("열린 폴더에 노래 파일(mp3 · wav · ogg)을 넣으면 자동으로 등록됩니다");
                return;
            }
            var path = FilePicker.PickAudio("등록할 노래 고르기");
            startAge = 1f; // 대화상자가 오래 떠 있어도 페이드가 다시 돌지 않게
            if (path == null) return;

            var entry = SongLibrary.Register(path, out var error);
            if (entry == null) { ShowToast(error, true); return; }
            SyncLibrary();
            int index = songInfos.FindIndex(s => s.entry == entry);
            if (index >= 0) SelectSong(index);
            ShowToast(entry.state == SongLibrary.State.Ready
                ? $"'{entry.title}' — 이미 분석된 곡이라 바로 플레이할 수 있어요"
                : $"'{entry.title}' 등록 완료 — 채보를 자동으로 만드는 중이에요");
        }

        void DeleteSong()
        {
            var info = Current;
            if (info?.entry == null) { ShowToast("기본 곡은 지울 수 없어요"); return; }
            if (info.entry.state == SongLibrary.State.Analyzing) { ShowToast("분석이 끝난 뒤에 지울 수 있어요"); return; }
            if (deleteArmed < 0f)
            {
                deleteArmed = 0f;
                ShowToast($"DEL을 한 번 더 누르면 '{info.title}'을(를) 지웁니다", true);
                return;
            }
            deleteArmed = -1f;
            if (preview.clip == info.Clip) { preview.Stop(); preview.clip = null; }
            string title = info.title;
            if (!SongLibrary.Remove(info.entry, out var error)) { ShowToast(error, true); return; }
            SyncLibrary();
            ShowToast($"'{title}'을(를) 지웠어요");
        }

        void ShowToast(string message, bool warn = false)
        {
            toast.text = message;
            toast.color = warn ? Palette.Miss : Palette.Text;
            toastAge = 0f;
        }

        void OnApplicationFocus(bool focused)
        {
            if (focused && libraryVersion >= 0) SongLibrary.Refresh(); // 탐색기에서 폴더에 넣고 돌아오면 바로 반영
        }

        // ------------------------------------------------------------ 입력

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            pageAge += dt;
            selectAge += dt;
            startAge += dt;
            preview.volume = Mathf.MoveTowards(preview.volume, previewTarget, dt * 1.5f);

            if (leaving >= 0f)
            {
                leaving += dt;
                fade.color = Palette.WithAlpha(Palette.Background, Mathf.Clamp01(leaving / 0.3f));
                previewTarget = 0f;
                if (leaving >= 0.35f)
                {
                    leaving = -1f;
                    var info = Current;
                    GameSession.Launch(leavingScene, info.entry != null ? info.entry.chart : info.chart, modeIndex, songIndex);
                }
                return;
            }
            fade.color = Palette.WithAlpha(Palette.Background, 1f - Mathf.Clamp01(startAge / 0.3f)); // 메뉴에 들어올 때 서서히 밝아짐

            // 내 노래: 노래 폴더를 가끔 다시 보고, 분석이 끝나거나 곡이 늘면 목록을 갱신
            rescanTimer += dt;
            if (rescanTimer > 2f) { rescanTimer = 0f; SongLibrary.Refresh(); }
            SyncLibrary();
            toastAge += dt;
            toast.color = Palette.WithAlpha(toast.color, Mathf.Clamp01((4f - toastAge) / 0.5f));
            if (deleteArmed >= 0f && (deleteArmed += dt) > 2.5f) deleteArmed = -1f;
            if (page == Page.Song) UpdatePreview();
            if (playWhenLoaded && Current != null && Current.Clip != null) { playWhenLoaded = false; Play(); }

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (page == Page.Mode)
                {
                    if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) SelectMode(modeIndex - 1);
                    if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) SelectMode(modeIndex + 1);
                    if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) ShowPage(Page.Song);
                }
                else
                {
                    if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) SelectSong(songIndex - 1);
                    if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) SelectSong(songIndex + 1);
                    if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) SelectDifficulty((int)difficulty - 1);
                    if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) SelectDifficulty((int)difficulty + 1);
                    if (kb.qKey.wasPressedThisFrame) { SelectMode(modeIndex - 1); RefreshSongPage(); }
                    if (kb.eKey.wasPressedThisFrame) { SelectMode(modeIndex + 1); RefreshSongPage(); }
                    if (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame) Play();
                    if (kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) ShowPage(Page.Mode);
                    if (kb.nKey.wasPressedThisFrame) RegisterSong();
                    if (kb.fKey.wasPressedThisFrame) { SongLibrary.OpenFolder(); ShowToast("이 폴더에 노래 파일을 넣으면 자동으로 등록·분석됩니다"); }
                    if (kb.deleteKey.wasPressedThisFrame) DeleteSong();
                }
            }
            Animate();
        }

        void SelectMode(int i)
        {
            int next = (i % modes.Count + modes.Count) % modes.Count;
            if (next != modeIndex) selectAge = 0f;
            modeIndex = next;
        }

        void SelectDifficulty(int i)
        {
            var next = (Difficulty)Mathf.Clamp(i, 0, Difficulties.All.Length - 1);
            if (next == difficulty) return;
            difficulty = next;
            GameSession.Difficulty = next;
            selectAge = 0f;
            RefreshSongPage();
        }

        void SelectSong(int i)
        {
            if (songInfos.Count == 0) return;
            int next = Mathf.Clamp(i, 0, songInfos.Count - 1);
            if (next == songIndex) return;
            songIndex = next;
            selectAge = 0f;
            deleteArmed = -1f;
            playWhenLoaded = false;
            RefreshSongPage();
            UpdatePreview();
        }

        void ShowPage(Page p)
        {
            page = p;
            pageAge = 0f;
            selectAge = 0f;
            modePage.gameObject.SetActive(p == Page.Mode);
            songPage.gameObject.SetActive(p == Page.Song);
            if (p == Page.Song)
            {
                RefreshSongPage();
                UpdatePreview();
            }
            else previewTarget = 0f;
        }

        void Play()
        {
            var info = Current;
            if (info == null || leaving >= 0f) return;
            if (!info.Analyzed)
            {
                ShowToast(info.entry.state == SongLibrary.State.Failed ? "이 곡은 채보를 만들지 못했어요" : "채보를 만드는 중이에요 — 끝나면 플레이할 수 있어요", true);
                return;
            }
            if (info.Clip == null)
            {
                // 내 노래의 오디오를 아직 불러오는 중이면, 다 불러온 뒤 바로 시작
                SongLibrary.RequestClip(info.entry);
                if (info.entry.clipError != null) { ShowToast(info.entry.clipError, true); return; }
                playWhenLoaded = true;
                return;
            }
            var scene = modes[modeIndex].scene;
            if (!Application.CanStreamedLevelBeLoaded(scene))
            {
                Debug.LogWarning($"[MainMenu] 씬 '{scene}'이 Build Settings에 없습니다.");
                return;
            }
            leavingScene = scene;
            leaving = 0f;
        }

        /// <summary>고른 곡을 미리 들려준다. 내 노래는 오디오를 불러오는 대로 시작한다.</summary>
        void UpdatePreview()
        {
            var info = Current;
            if (info?.entry != null && info.Analyzed && info.Clip == null && info.entry.clipError == null) SongLibrary.RequestClip(info.entry);
            var clip = info?.Clip;
            if (clip == null)
            {
                previewTarget = 0f;
                if (preview.clip != null && preview.volume <= 0.001f) { preview.Stop(); preview.clip = null; }
                return;
            }
            if (preview.clip != clip)
            {
                preview.clip = clip;
                preview.volume = 0f;
                preview.Play();
                preview.time = Mathf.Clamp(clip.length * previewStart, 0f, Mathf.Max(0f, clip.length - 1f));
            }
            else if (!preview.isPlaying) preview.Play();
            previewTarget = previewVolume;
        }

        // ------------------------------------------------------------ 연출

        void Animate()
        {
            float pop = 1f - Ease.OutCubic(selectAge / 0.18f);
            if (page == Page.Mode)
            {
                modePage.alpha = Mathf.Clamp01(pageAge / 0.2f);
                for (int i = 0; i < cards.Count; i++)
                {
                    bool sel = i == modeIndex;
                    var c = cards[i];
                    float s = sel ? 1.06f + 0.03f * pop : 1f;
                    c.root.localScale = Vector3.one * s;
                    c.root.anchoredPosition = new Vector2(0f, sel ? 16f + 4f * Mathf.Sin(Time.unscaledTime * 3f) : 0f);
                    c.frame.color = sel ? ModeColor(i) : Palette.WithAlpha(Palette.TrackEdge, 0.6f);
                    c.group.alpha = sel ? 1f : 0.55f;
                }
            }
            else
            {
                songPage.alpha = Mathf.Clamp01(pageAge / 0.2f);
                var color = ModeColor(modeIndex);
                for (int i = 0; i < rows.Count; i++)
                {
                    bool sel = i == songIndex;
                    rows[i].frame.color = sel ? color : Palette.WithAlpha(Palette.TrackEdge, 0.5f);
                    rows[i].body.color = sel ? Color.Lerp(Palette.Track, color, 0.12f) : Palette.Track;
                    rows[i].root.localScale = Vector3.one * (sel ? 1.02f + 0.02f * pop : 1f);
                    if (!songInfos[i].Analyzed) UpdatePendingRow(rows[i], songInfos[i]);
                }
                var cur = Current;
                if (cur != null && !cur.Analyzed) detailStats.text = PendingDetail(cur);
                else if (cur?.entry != null && cur.Clip == null)
                    graphCaption.text = cur.entry.clipError != null ? $"<color={UiKit.Hex(Palette.Miss)}>{cur.entry.clipError}</color>" : "곡 흐름   ·   오디오 불러오는 중…";
                else graphCaption.text = "곡 흐름";
                // 곡 모양 그래프가 미리 듣는 위치를 따라 반짝인다
                if (preview.clip != null && cur != null && cur.Clip == preview.clip)
                {
                    float at = preview.time / Mathf.Max(0.01f, preview.clip.length);
                    int lit = Mathf.FloorToInt(at * GraphBins);
                    for (int b = 0; b < graphBars.Count; b++)
                        graphBars[b].color = b == lit ? Palette.Target : Palette.WithAlpha(color, b < lit ? 0.9f : 0.45f);
                }
                else foreach (var bar in graphBars) bar.color = Palette.WithAlpha(color, 0.45f);
            }
        }

        void RefreshSongPage()
        {
            var color = ModeColor(modeIndex);
            var m = modes[modeIndex];
            songHeaderMode.text = $"Q ‹  <color={UiKit.Hex(color)}>{m.title}</color>  › E";
            for (int i = 0; i < difficultyTabs.Count; i++)
            {
                var d = Difficulties.All[i];
                bool on = d == difficulty;
                difficultyTabs[i].body.color = on ? Difficulties.Color(d) : Palette.Track;
                difficultyTabs[i].label.color = on ? Palette.Background : Palette.WithAlpha(Difficulties.Color(d), 0.8f);
            }
            int mine = SongLibrary.Entries.Count;
            songCount.text = mine > 0 ? $"{songInfos.Count}곡   ·   내 노래 {mine}" : $"{songInfos.Count}곡";

            // 목록: 선택한 줄이 보이도록 스크롤
            if (songIndex < firstRow) firstRow = songIndex;
            if (songIndex >= firstRow + VisibleRows) firstRow = songIndex - VisibleRows + 1;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                int slot = i - firstRow;
                bool visible = slot >= 0 && slot < VisibleRows;
                r.root.gameObject.SetActive(visible);
                if (!visible) continue;
                float top = 0.74f - slot * 0.115f;
                r.root.anchorMin = new Vector2(0.05f, top - 0.095f);
                r.root.anchorMax = new Vector2(0.47f, top);
                r.strip.color = color;
                var info = songInfos[i];
                if (!info.Analyzed) { UpdatePendingRow(r, info); continue; }
                r.progress.gameObject.SetActive(false);
                int best = GameSession.BestScore(m.mode, difficulty, info.entry != null ? info.entry.chart : info.chart);
                r.best.text = best > 0 ? $"BEST  {best:N0}" : info.entry != null ? $"<color={UiKit.Hex(Palette.TextDim)}>내 노래</color>" : "";
            }

            if (songInfos.Count == 0)
            {
                detailTitle.text = "노래가 없습니다";
                detailArtist.text = "N 키로 노래 파일을 등록하면 자동으로 채보를 만들어요";
                detailStats.text = detailBest.text = detailDensity.text = "";
                return;
            }

            var s = Current;
            detailAccent.color = color;
            detailTitle.text = s.title;
            detailArtist.text = s.artist;
            if (!s.Analyzed)
            {
                detailStats.text = PendingDetail(s);
                detailDensity.text = detailBest.text = "";
                graphCaption.text = "곡 흐름";
                foreach (var bar in graphBars)
                {
                    var brt = bar.rectTransform;
                    brt.anchorMax = new Vector2(brt.anchorMax.x, 0.04f);
                }
                return;
            }
            var times = s.NoteTimes(difficulty);
            float density = times.Count / Mathf.Max(1f, s.length);
            detailStats.text =
                $"<color={UiKit.Hex(Palette.TextDim)}>BPM</color>   {Mathf.RoundToInt(s.bpm)}\n" +
                $"<color={UiKit.Hex(Palette.TextDim)}>길이</color>   {UiKit.FormatTime(s.length)}\n" +
                $"<color={UiKit.Hex(Palette.TextDim)}>노트</color>   {times.Count:N0}개  (초당 {density:F1})";
            detailDensity.text = $"<color={UiKit.Hex(Difficulties.Color(difficulty))}><b>Lv. {Difficulties.Level(times.Count, s.length)}</b></color>";
            int bestScore = GameSession.BestScore(m.mode, difficulty, s.entry != null ? s.entry.chart : s.chart);
            detailBest.text = bestScore > 0
                ? $"<color={UiKit.Hex(Palette.TextDim)}>{m.title} · {Difficulties.Label(difficulty)} 최고 점수</color>\n<size=52><b>{bestScore:N0}</b></size>"
                : $"<color={UiKit.Hex(Palette.TextDim)}>{m.title} · {Difficulties.Label(difficulty)} 최고 점수</color>\n<size=40><color={UiKit.Hex(Palette.TrackEdge)}>기록 없음</color></size>";

            // 곡 모양: 구간별 노트 수
            var bins = new int[GraphBins];
            int peak = 1;
            foreach (var t in times)
            {
                int b = Mathf.Clamp(Mathf.FloorToInt(t / s.length * GraphBins), 0, GraphBins - 1);
                peak = Mathf.Max(peak, ++bins[b]);
            }
            for (int b = 0; b < GraphBins; b++)
            {
                var rt = graphBars[b].rectTransform;
                rt.anchorMax = new Vector2(rt.anchorMax.x, Mathf.Max(0.04f, bins[b] / (float)peak));
            }
        }

        // ------------------------------------------------------------ UI 구성

        void BuildCanvas()
        {
            var canvasGo = new GameObject("MenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasRoot = (RectTransform)canvasGo.transform;

            BuildBackdrop();
            BuildModePage();
            BuildSongPage();

            fade = UiKit.Panel(canvasRoot, "Fade", Palette.Background, Vector2.zero, Vector2.one);
        }

        void BuildBackdrop()
        {
            // 은은한 원형 무늬 — 리듬의 "맥동"을 암시
            var bg = UiKit.Group(canvasRoot, "Backdrop", Vector2.zero, Vector2.one);
            UiKit.Dot(bg, ProceduralAssets.ThinRing, Palette.WithAlpha(Palette.TrackEdge, 0.25f), new Vector2(0.92f, 0.12f), new Vector2(900f, 900f));
            UiKit.Dot(bg, ProceduralAssets.ThinRing, Palette.WithAlpha(Palette.TrackEdge, 0.18f), new Vector2(0.92f, 0.12f), new Vector2(1300f, 1300f));
            UiKit.Dot(bg, ProceduralAssets.ThinRing, Palette.WithAlpha(Palette.TrackEdge, 0.2f), new Vector2(0.04f, 0.95f), new Vector2(600f, 600f));
            UiKit.Panel(bg, "TopLine", Palette.WithAlpha(Palette.TrackEdge, 0.6f), new Vector2(0.05f, 0.795f), new Vector2(0.95f, 0.797f));
            UiKit.Panel(bg, "BottomLine", Palette.WithAlpha(Palette.TrackEdge, 0.6f), new Vector2(0.05f, 0.135f), new Vector2(0.95f, 0.137f));
        }

        void BuildModePage()
        {
            var page = UiKit.Group(canvasRoot, "ModePage", Vector2.zero, Vector2.one);
            modePage = page.gameObject.AddComponent<CanvasGroup>();
            UiKit.Label(page, "RHYTHM GAME", 26, Palette.TextDim, new Vector2(0.05f, 0.93f), FontStyle.Bold, TextAnchor.MiddleLeft);
            var head = UiKit.Label(page, "스타일 선택", 72, Palette.Text, new Vector2(0.05f, 0.855f), FontStyle.Bold, TextAnchor.MiddleLeft);
            UiKit.Shadow(head);
            UiKit.Label(page, "어떤 방식으로 플레이할까요?", 28, Palette.TextDim, new Vector2(0.95f, 0.855f), FontStyle.Normal, TextAnchor.MiddleRight);

            float w = 0.168f, gap = 0.0155f, x0 = 0.5f - (modes.Count * w + (modes.Count - 1) * gap) / 2f;
            for (int i = 0; i < modes.Count; i++)
            {
                float x = x0 + i * (w + gap);
                var slot = UiKit.Group(page, "Slot" + i, new Vector2(x, 0.22f), new Vector2(x + w, 0.74f));
                var card = new Card { root = UiKit.Group(slot, "Card", Vector2.zero, Vector2.one) };
                card.group = card.root.gameObject.AddComponent<CanvasGroup>();
                card.frame = UiKit.Panel(card.root, "Frame", Palette.TrackEdge, Vector2.zero, Vector2.one);
                card.body = UiKit.Panel(card.root, "Body", Palette.Track, Vector2.zero, Vector2.one);
                card.body.rectTransform.offsetMin = new Vector2(4f, 4f);
                card.body.rectTransform.offsetMax = new Vector2(-4f, -4f);
                var color = ModeColor(i);
                UiKit.Panel(card.body.transform, "Accent", color, new Vector2(0f, 0.975f), Vector2.one);

                var icon = UiKit.Group(card.body.transform, "Icon", new Vector2(0.5f, 0.69f), new Vector2(0.5f, 0.69f));
                icon.sizeDelta = new Vector2(200f, 200f);
                BuildIcon(icon, modes[i].mode, color);

                var name = UiKit.Label(card.body.transform, modes[i].title, 36, Palette.Text, new Vector2(0.5f, 0.37f), FontStyle.Bold, TextAnchor.MiddleCenter, 320f);
                UiKit.Shadow(name, 2f);
                UiKit.Label(card.body.transform, modes[i].description, 22, Palette.TextDim, new Vector2(0.5f, 0.235f), FontStyle.Normal, TextAnchor.MiddleCenter, 300f);
                UiKit.Label(card.body.transform, modes[i].keys, 24, color, new Vector2(0.5f, 0.08f), FontStyle.Bold, TextAnchor.MiddleCenter, 300f);

                // 마우스: 클릭하면 그 스타일로 노래 선택
                card.body.raycastTarget = true;
                int index = i;
                card.body.gameObject.AddComponent<Button>().onClick.AddListener(() => { SelectMode(index); ShowPage(Page.Song); });
                cards.Add(card);
            }

            UiKit.Label(page, "← →  스타일 고르기        ENTER  노래 선택으로", 28, Palette.TextDim, new Vector2(0.5f, 0.085f));
        }

        void BuildSongPage()
        {
            var page = UiKit.Group(canvasRoot, "SongPage", Vector2.zero, Vector2.one);
            songPage = page.gameObject.AddComponent<CanvasGroup>();
            songHeaderMode = UiKit.Label(page, "", 26, Palette.TextDim, new Vector2(0.05f, 0.93f), FontStyle.Bold, TextAnchor.MiddleLeft);
            var head = UiKit.Label(page, "노래 선택", 72, Palette.Text, new Vector2(0.05f, 0.855f), FontStyle.Bold, TextAnchor.MiddleLeft);
            UiKit.Shadow(head);
            songCount = UiKit.Label(page, "", 28, Palette.TextDim, new Vector2(0.95f, 0.855f), FontStyle.Normal, TextAnchor.MiddleRight);

            // 노래 등록 · 폴더 열기 버튼 (N / F 키와 같다)
            MakeButton(page, "+  노래 등록   N", new Vector2(0.765f, 0.93f), 290f, Palette.Good, RegisterSong);
            MakeButton(page, "폴더 열기   F", new Vector2(0.95f, 0.93f), 220f, Palette.TextDim, () => { SongLibrary.OpenFolder(); ShowToast("이 폴더에 노래 파일을 넣으면 자동으로 등록·분석됩니다"); });

            // 왼쪽: 곡 목록 (내 노래가 바뀔 때마다 RebuildRows로 다시 만든다)
            rowArea = UiKit.Group(page, "Rows", Vector2.zero, Vector2.one);

            // 오른쪽 위: 난이도 탭 (← → 또는 클릭)
            for (int i = 0; i < Difficulties.All.Length; i++)
            {
                var d = Difficulties.All[i];
                float x0 = 0.52f + i * 0.1075f;
                var tab = UiKit.Panel(page, "Tab" + d, Palette.Track, new Vector2(x0, 0.748f), new Vector2(x0 + 0.1045f, 0.79f));
                var text = UiKit.Label(tab.transform, Difficulties.Label(d), 22, Palette.TextDim, new Vector2(0.5f, 0.5f), FontStyle.Bold, TextAnchor.MiddleCenter, 200f);
                tab.raycastTarget = true;
                tab.gameObject.AddComponent<Button>().onClick.AddListener(() => SelectDifficulty((int)d));
                difficultyTabs.Add((tab, text));
            }

            // 오른쪽: 곡 정보
            var detail = UiKit.Panel(page, "Detail", Palette.WithAlpha(Palette.Track, 0.85f), new Vector2(0.52f, 0.165f), new Vector2(0.95f, 0.74f));
            detailAccent = UiKit.Panel(detail.transform, "Accent", Palette.Text, new Vector2(0f, 0.985f), Vector2.one);
            detailTitle = UiKit.Label(detail.transform, "", 52, Palette.Text, new Vector2(0.05f, 0.88f), FontStyle.Bold, TextAnchor.MiddleLeft, 760f);
            UiKit.Shadow(detailTitle);
            detailArtist = UiKit.Label(detail.transform, "", 26, Palette.TextDim, new Vector2(0.05f, 0.78f), FontStyle.Normal, TextAnchor.MiddleLeft, 760f);
            detailStats = UiKit.Label(detail.transform, "", 30, Palette.Text, new Vector2(0.05f, 0.6f), FontStyle.Normal, TextAnchor.MiddleLeft, 520f);
            detailStats.lineSpacing = 1.25f;
            UiKit.Label(detail.transform, "레벨", 22, Palette.TextDim, new Vector2(0.95f, 0.69f), FontStyle.Normal, TextAnchor.MiddleRight, 300f);
            detailDensity = UiKit.Label(detail.transform, "", 40, Palette.Perfect, new Vector2(0.95f, 0.62f), FontStyle.Normal, TextAnchor.MiddleRight, 300f);
            detailBest = UiKit.Label(detail.transform, "", 24, Palette.Text, new Vector2(0.95f, 0.47f), FontStyle.Normal, TextAnchor.MiddleRight, 400f);

            // 곡 모양 그래프 (구간별 노트 밀도) — 미리 듣는 위치가 밝게 표시된다
            graphCaption = UiKit.Label(detail.transform, "곡 흐름", 20, Palette.TextDim, new Vector2(0.05f, 0.33f), FontStyle.Normal, TextAnchor.MiddleLeft, 700f);
            var graph = UiKit.Group(detail.transform, "Graph", new Vector2(0.05f, 0.07f), new Vector2(0.95f, 0.29f));
            for (int b = 0; b < GraphBins; b++)
            {
                float x = b / (float)GraphBins;
                graphBars.Add(UiKit.Panel(graph, "Bar", Palette.TextDim, new Vector2(x, 0f), new Vector2(x + 0.7f / GraphBins, 0.5f)));
            }

            toast = UiKit.Label(page, "", 26, Palette.Text, new Vector2(0.05f, 0.15f), FontStyle.Bold, TextAnchor.MiddleLeft, 900f);
            toast.color = Palette.WithAlpha(Palette.Text, 0f);
            UiKit.Label(page, "↑ ↓  노래      ← →  난이도      Q E  스타일      ENTER  시작      N  노래 등록      DEL  내 노래 지우기      ESC  뒤로", 26, Palette.TextDim, new Vector2(0.5f, 0.085f), FontStyle.Normal, TextAnchor.MiddleCenter, 1800f);
        }

        void MakeButton(Transform parent, string label, Vector2 anchorRight, float width, Color color, Action onClick)
        {
            var rt = UiKit.Group(parent, "Button", anchorRight, anchorRight);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.sizeDelta = new Vector2(width, 54f);
            var frame = rt.gameObject.AddComponent<Image>();
            frame.color = Palette.WithAlpha(color, 0.9f);
            var body = UiKit.Panel(rt, "Body", Palette.Track, Vector2.zero, Vector2.one);
            body.rectTransform.offsetMin = new Vector2(2f, 2f);
            body.rectTransform.offsetMax = new Vector2(-2f, -2f);
            var text = UiKit.Label(rt, label, 24, color, new Vector2(0.5f, 0.5f), FontStyle.Bold, TextAnchor.MiddleCenter, width);
            text.rectTransform.sizeDelta = new Vector2(width, 54f);
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = frame;
            button.onClick.AddListener(() => onClick());
        }

        void RebuildRows()
        {
            foreach (var r in rows) Destroy(r.root.gameObject);
            rows.Clear();
            for (int i = 0; i < songInfos.Count; i++)
            {
                var info = songInfos[i];
                var r = new Row { root = UiKit.Group(rowArea, "Row" + i, Vector2.zero, Vector2.one) };
                r.frame = UiKit.Panel(r.root, "Frame", Palette.TrackEdge, Vector2.zero, Vector2.one);
                r.body = UiKit.Panel(r.root, "Body", Palette.Track, Vector2.zero, Vector2.one);
                r.body.rectTransform.offsetMin = new Vector2(3f, 3f);
                r.body.rectTransform.offsetMax = new Vector2(-3f, -3f);
                r.progress = UiKit.Panel(r.body.transform, "Progress", Palette.WithAlpha(Palette.Good, 0.18f), Vector2.zero, new Vector2(0f, 1f));
                r.strip = UiKit.Panel(r.body.transform, "Strip", Palette.Text, Vector2.zero, new Vector2(0.012f, 1f));
                string shortTitle = info.title.Length > 24 ? info.title.Substring(0, 23) + "…" : info.title;
                r.title = UiKit.Label(r.body.transform, shortTitle, 32, Palette.Text, new Vector2(0.04f, 0.66f), FontStyle.Bold, TextAnchor.MiddleLeft, 560f);
                r.sub = UiKit.Label(r.body.transform, $"{info.artist}   ·   {Mathf.RoundToInt(info.bpm)} BPM   ·   {UiKit.FormatTime(info.length)}", 22, Palette.TextDim, new Vector2(0.04f, 0.28f), FontStyle.Normal, TextAnchor.MiddleLeft, 600f);
                r.best = UiKit.Label(r.body.transform, "", 22, Palette.Perfect, new Vector2(0.97f, 0.66f), FontStyle.Bold, TextAnchor.MiddleRight, 300f);
                r.body.raycastTarget = true;
                int index = i;
                r.body.gameObject.AddComponent<Button>().onClick.AddListener(() =>
                {
                    if (songIndex == index) Play(); // 고른 곡을 한 번 더 누르면 시작
                    else SelectSong(index);
                });
                rows.Add(r);
            }
        }

        /// <summary>아직 분석 중이거나 실패한 내 노래 줄: 진행 막대와 상태 글.</summary>
        void UpdatePendingRow(Row r, SongInfo info)
        {
            var e = info.entry;
            r.progress.gameObject.SetActive(e.state == SongLibrary.State.Analyzing);
            r.progress.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(e.progress), 1f);
            r.best.text = "";
            r.sub.text = e.state switch
            {
                SongLibrary.State.Analyzing => $"<color={UiKit.Hex(Palette.Good)}>채보 만드는 중  {Mathf.RoundToInt(e.progress * 100f)}%</color>",
                SongLibrary.State.Queued => "분석 대기 중…",
                _ => $"<color={UiKit.Hex(Palette.Miss)}>채보를 만들지 못함 — {e.error}</color>",
            };
        }

        static string PendingDetail(SongInfo info)
        {
            var e = info.entry;
            string dim = UiKit.Hex(Palette.TextDim);
            return e.state switch
            {
                SongLibrary.State.Analyzing =>
                    $"<color={UiKit.Hex(Palette.Good)}>채보 자동 생성 중  {Mathf.RoundToInt(e.progress * 100f)}%</color>\n" +
                    $"<color={dim}>BPM · 박자 · 타격 지점을 찾고 있어요</color>",
                SongLibrary.State.Queued => $"<color={dim}>분석 대기 중 — 앞의 곡이 끝나면 시작해요</color>",
                _ => $"<color={UiKit.Hex(Palette.Miss)}>채보를 만들지 못했어요</color>\n<size=24><color={dim}>{e.error}</color></size>",
            };
        }

        /// <summary>스타일마다 플레이 모습을 축소한 아이콘.</summary>
        void BuildIcon(RectTransform icon, GameMode mode, Color color)
        {
            Sprite circle = ProceduralAssets.Circle, ring = ProceduralAssets.Ring, tri = ProceduralAssets.Triangle;
            Color dim = Palette.WithAlpha(Palette.TrackEdge, 0.9f), lane = Color.Lerp(Palette.Background, Palette.Track, 0.6f);
            switch (mode)
            {
                case GameMode.Line:
                    UiKit.Panel(icon, "Track", lane, new Vector2(0f, 0.38f), new Vector2(1f, 0.62f));
                    UiKit.Dot(icon, ring, Palette.Target, new Vector2(0.17f, 0.5f), new Vector2(54f, 54f));
                    UiKit.Dot(icon, circle, Palette.BeatNote, new Vector2(0.48f, 0.5f), new Vector2(42f, 42f));
                    UiKit.Dot(icon, circle, Palette.AccentNote, new Vector2(0.7f, 0.5f), new Vector2(34f, 34f));
                    UiKit.Dot(icon, circle, Palette.BeatNote, new Vector2(0.9f, 0.5f), new Vector2(42f, 42f));
                    break;
                case GameMode.Drop:
                    for (int l = 0; l < 4; l++)
                        UiKit.Panel(icon, "Lane", lane, new Vector2(0.1f + l * 0.205f, 0f), new Vector2(0.29f + l * 0.205f, 1f));
                    UiKit.Panel(icon, "HitLine", Palette.Target, new Vector2(0.08f, 0.18f), new Vector2(0.92f, 0.2f));
                    UiKit.Panel(icon, "Note", Palette.AccentNote, new Vector2(0.11f, 0.62f), new Vector2(0.28f, 0.7f));
                    UiKit.Panel(icon, "Note", Palette.BeatNote, new Vector2(0.52f, 0.36f), new Vector2(0.69f, 0.44f));
                    UiKit.Panel(icon, "Note", Palette.BeatNote, new Vector2(0.32f, 0.82f), new Vector2(0.49f, 0.9f));
                    break;
                case GameMode.Radial:
                    UiKit.Panel(icon, "PathH", lane, new Vector2(0f, 0.43f), new Vector2(1f, 0.57f));
                    UiKit.Panel(icon, "PathV", lane, new Vector2(0.43f, 0f), new Vector2(0.57f, 1f));
                    UiKit.Dot(icon, circle, Palette.Portal, new Vector2(0.5f, 0.5f), new Vector2(46f, 46f));
                    UiKit.Dot(icon, ring, Palette.BeatNote, new Vector2(0.27f, 0.5f), new Vector2(38f, 38f));
                    UiKit.Dot(icon, ring, Palette.TrioMid, new Vector2(0.5f, 0.27f), new Vector2(38f, 38f));
                    UiKit.Dot(icon, ring, Palette.RadialUp, new Vector2(0.5f, 0.73f), new Vector2(38f, 38f));
                    UiKit.Dot(icon, ring, Palette.AccentNote, new Vector2(0.73f, 0.5f), new Vector2(38f, 38f));
                    UiKit.Dot(icon, circle, Palette.AccentNote, new Vector2(0.93f, 0.5f), new Vector2(26f, 26f));
                    UiKit.Dot(icon, circle, Palette.RadialUp, new Vector2(0.5f, 0.95f), new Vector2(26f, 26f));
                    break;
                case GameMode.Runner:
                    UiKit.Panel(icon, "Building", lane, new Vector2(0.05f, 0.25f), new Vector2(0.3f, 0.7f));
                    UiKit.Panel(icon, "Building", lane, new Vector2(0.62f, 0.25f), new Vector2(0.85f, 0.85f));
                    UiKit.Panel(icon, "Ground", dim, new Vector2(0f, 0.23f), new Vector2(1f, 0.26f));
                    UiKit.Dot(icon, circle, Palette.Target, new Vector2(0.25f, 0.43f), new Vector2(42f, 54f));
                    UiKit.Panel(icon, "Band", Palette.TrioMid, new Vector2(0.15f, 0.52f), new Vector2(0.35f, 0.545f));
                    UiKit.Panel(icon, "Crate", Palette.BeatNote, new Vector2(0.5f, 0.26f), new Vector2(0.62f, 0.38f));
                    UiKit.Panel(icon, "Rope", dim, new Vector2(0.835f, 0.5f), new Vector2(0.845f, 1f));
                    UiKit.Panel(icon, "Bar", Palette.AccentNote, new Vector2(0.76f, 0.44f), new Vector2(0.92f, 0.54f));
                    break;
                default: // Move
                    for (int y = 0; y < 3; y++)
                    for (int x = 0; x < 3; x++)
                        UiKit.Panel(icon, "Cell", (x + y) % 2 == 0 ? lane : Palette.Track, new Vector2(0.06f + x * 0.3f, 0.06f + y * 0.3f), new Vector2(0.34f + x * 0.3f, 0.34f + y * 0.3f));
                    UiKit.Panel(icon, "Next", Palette.WithAlpha(Palette.AccentNote, 0.45f), new Vector2(0.66f, 0.36f), new Vector2(0.94f, 0.64f));
                    UiKit.Dot(icon, tri, Palette.AccentNote, new Vector2(0.8f, 0.5f), new Vector2(28f, 28f), -90f);
                    UiKit.Dot(icon, ring, Palette.AccentNote, new Vector2(0.8f, 0.5f), new Vector2(76f, 76f));
                    UiKit.Dot(icon, circle, Palette.Target, new Vector2(0.5f, 0.5f), new Vector2(44f, 44f));
                    break;
            }
        }

#if UNITY_EDITOR
        [ContextMenu("프로젝트의 모든 채보를 노래 목록에 넣기")]
        void CollectAllCharts()
        {
            songs.Clear();
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("t:RhythmChart"))
                songs.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<RhythmChart>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)));
            UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
