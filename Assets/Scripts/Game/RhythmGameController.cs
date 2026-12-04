using System;
using System.Collections.Generic;
using RhythmGame.Analysis;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RhythmGame.Game
{
    public enum RunState { Ready, Playing, Cleared, Failed }
    public enum Judgement { Perfect, Good, Miss }

    public enum GameMode
    {
        Line,   // 한 줄 트랙, 2색 노트 (레인 0 = 주황 F/J, 레인 1 = 시안 D/K)
        Drop,   // 세로 레인 위에서 아래로 떨어짐 (레인 수는 dropLanes: 3 또는 4)
        Radial, // 네 방향에서 가운데로 모여듦 (레인 0/1/2/3 = ← ↓ ↑ →)
        Runner, // 달리는 캐릭터가 장애물을 점프(레인 0) / 슬라이드(레인 1)로 넘음
        Move,   // 격자 위 캐릭터가 박자에 맞춰 한 칸씩 이동 (레인 = 이동 방향 ← ↓ ↑ →)
    }

    public enum NoteKind
    {
        Tap,  // 한 번 누름
        Hold, // 롱노트: 머리에서 누르고 끝까지 유지
        Mash, // 연타: 구간 동안 아무 키나 정해진 횟수 이상
    }

    /// <summary>
    /// 런 상태의 단일 소유자. 노트 시간·판정·점수·게이지를 관리한다.
    /// 무대(RhythmStageBase 구현)와 HUD(RhythmHud)는 이 컴포넌트의 이벤트를 구독한다.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class RhythmGameController : MonoBehaviour
    {
        public class NoteState
        {
            public float time;
            public int lane;
            public bool judged;           // 머리(또는 연타 전체) 판정 완료
            public Judgement result;

            public NoteKind kind;
            public float endTime;         // 롱노트·연타의 끝
            public bool holding;          // 롱노트 머리를 맞추고 누르고 있는 중
            public bool tailDone;         // 롱노트 끝 판정 완료
            public Judgement tailResult;
            public int hits, required;    // 연타 횟수 / 목표
            public Vector2Int cell;       // Move 모드: 이 노트로 도착하는 칸

            public float Duration => endTime - time;
            /// <summary>화면에서 치워도 되는 상태 (성공적으로 끝남).</summary>
            public bool Cleared => kind == NoteKind.Hold
                ? tailDone && result != Judgement.Miss && tailResult != Judgement.Miss
                : judged && result != Judgement.Miss;
            /// <summary>실패해서 흐리게 그려야 하는 상태.</summary>
            public bool Failed => judged && result == Judgement.Miss || kind == NoteKind.Hold && tailDone && tailResult == Judgement.Miss;
        }

        /// <summary>키 가이드의 키캡 하나. 여러 키가 같은 레인을 칠 수 있다.</summary>
        public struct KeyCap
        {
            public Key[] keys;
            public string label;
            public int lane;
        }

        [Header("모드")]
        public GameMode mode = GameMode.Line;
        [Tooltip("메뉴 없이 이 씬을 바로 Play할 때의 난이도 (메뉴에서 오면 메뉴의 선택을 쓴다)")]
        public Difficulty difficulty = Difficulty.Normal;
        [Tooltip("Drop 모드의 레인 수 (3: J K L / 방향키, 4: D F J K)")]
        [Range(3, 4)] public int dropLanes = 4;
        [Tooltip("Runner 모드: 이 간격(초)보다 가까운 노트는 버린다 (점프·슬라이드가 가능한 밀도로)")]
        public float runnerMinGap = 0.3f;
        [Tooltip("Move 모드: 이 간격(초)보다 가까운 노트는 버린다")]
        public float moveMinGap = 0.3f;
        [Tooltip("Move 모드 격자 크기 (칸)")]
        public Vector2Int moveGrid = new Vector2Int(7, 5);

        [Header("롱노트 / 연타")]
        public bool longNotes = true;
        [Tooltip("몇 마디마다 롱노트를 넣을지 (각 구간의 2번째 마디 첫 노트)")]
        public int holdEveryBars = 4;
        public float holdBeats = 2f;
        [Tooltip("손을 이만큼(초) 일찍 떼는 것까지는 성공으로 본다")]
        public float holdReleaseGrace = 0.1f;
        public bool mashNotes = true;
        [Tooltip("몇 마디마다 연타 구간을 넣을지 (각 구간의 마지막 마디)")]
        public int mashEveryBars = 16;
        public float mashHitsPerSecond = 6f;
        public int scoreMashHit = 20;

        [Header("곡 (비우면 데모곡을 생성해 실시간 분석)")]
        public RhythmChart chart;

        [Header("판정 범위 (초, ±)")]
        public float perfectWindow = 0.045f;
        public float goodWindow = 0.1f;
        public float missWindow = 0.14f;

        [Header("타이밍 보정 (초). +면 노트가 늦게 온다")]
        public float audioOffset = 0f;

        [Header("시작 전 대기 (초)")]
        public float leadIn = 2f;

        [Header("게이지 (0이 되면 실패)")]
        [Range(0f, 1f)] public float gaugeStart = 0.6f;
        public float gaugePerfect = 0.02f;
        public float gaugeGood = 0.01f;
        public float gaugeMiss = 0.08f;

        [Header("점수")]
        public int scorePerfect = 300;
        public int scoreGood = 100;

        public RunState State { get; private set; } = RunState.Ready;
        public IReadOnlyList<NoteState> Notes => notes;
        public float SongLength { get; private set; }
        public float Bpm { get; private set; }
        public float FirstBeatTime { get; private set; }
        public int Score { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public int Perfects { get; private set; }
        public int Goods { get; private set; }
        public int Misses { get; private set; }
        public float Gauge { get; private set; }
        public int JudgedCount => Perfects + Goods + Misses;
        public float Accuracy => JudgedCount == 0 ? 1f : (Perfects + Goods * 0.5f) / JudgedCount;
        public float BeatInterval => Bpm > 0f ? 60f / Bpm : 0.5f;
        public string SongTitle => chart != null ? chart.DisplayTitle : "데모곡";
        /// <summary>이번 런이 끝날 때 기록된 최고 점수와, 그 기록을 새로 세웠는지.</summary>
        public int BestScore { get; private set; }
        public bool NewRecord { get; private set; }
        /// <summary>Move 모드 시작 칸.</summary>
        public Vector2Int StartCell => new Vector2Int(moveGrid.x / 2, moveGrid.y / 2);

        public int LaneCount => mode switch
        {
            GameMode.Line => 2,
            GameMode.Runner => 2,
            GameMode.Radial => 4,
            GameMode.Move => 4,
            _ => Mathf.Clamp(dropLanes, 3, 4),
        };

        /// <summary>HUD 키 가이드 순서대로의 키 목록. 같은 레인에 키가 여러 개일 수 있다.</summary>
        public IReadOnlyList<KeyCap> KeyGuide => mode switch
        {
            GameMode.Line => LineKeys,
            GameMode.Radial => ArrowKeys,
            GameMode.Move => ArrowKeys,
            GameMode.Runner => RunnerKeys,
            _ => LaneCount == 4 ? QuadKeys : TrioKeys,
        };

        public string KeyGuideText => mode switch
        {
            GameMode.Line => "주황 노트 = F / J      시안 노트 = D / K      ESC = 처음으로",
            GameMode.Radial => "방향키 또는 W A S D — 노트가 온 방향의 키      ESC = 처음으로",
            GameMode.Move => "방향키 또는 W A S D — 빛나는 칸 쪽으로 이동      ESC = 처음으로",
            GameMode.Runner => "점프 = ↑ / F / SPACE      슬라이드 = ↓ / J      ESC = 처음으로",
            _ => LaneCount == 4
                ? "레인 왼쪽부터 D · F · J · K      ESC = 처음으로"
                : "왼쪽 = J / ←      가운데 = K / ↓      오른쪽 = L / →      ESC = 처음으로",
        };

        public Color LaneColor(int lane)
        {
            if (mode == GameMode.Line || mode == GameMode.Runner) return lane == 0 ? Palette.BeatNote : Palette.AccentNote;
            if (mode == GameMode.Radial || mode == GameMode.Move)
                return lane == 0 ? Palette.BeatNote : lane == 1 ? Palette.TrioMid : lane == 2 ? Palette.RadialUp : Palette.AccentNote;
            if (LaneCount == 4) return lane == 0 || lane == 3 ? Palette.AccentNote : Palette.BeatNote; // 바깥 시안, 안쪽 주황
            return lane == 0 ? Palette.BeatNote : lane == 1 ? Palette.TrioMid : Palette.AccentNote;
        }

        /// <summary>레인 0/1/2/3 = ← ↓ ↑ → (Radial, Move).</summary>
        public static readonly Vector2Int[] Directions = { Vector2Int.left, Vector2Int.down, Vector2Int.up, Vector2Int.right };

        static readonly KeyCap[] LineKeys =
        {
            new KeyCap { keys = new[] { Key.D }, label = "D", lane = 1 },
            new KeyCap { keys = new[] { Key.F }, label = "F", lane = 0 },
            new KeyCap { keys = new[] { Key.J }, label = "J", lane = 0 },
            new KeyCap { keys = new[] { Key.K }, label = "K", lane = 1 },
        };

        static readonly KeyCap[] TrioKeys =
        {
            new KeyCap { keys = new[] { Key.J, Key.LeftArrow }, label = "J  ←", lane = 0 },
            new KeyCap { keys = new[] { Key.K, Key.DownArrow }, label = "K  ↓", lane = 1 },
            new KeyCap { keys = new[] { Key.L, Key.RightArrow }, label = "L  →", lane = 2 },
        };

        static readonly KeyCap[] QuadKeys =
        {
            new KeyCap { keys = new[] { Key.D }, label = "D", lane = 0 },
            new KeyCap { keys = new[] { Key.F }, label = "F", lane = 1 },
            new KeyCap { keys = new[] { Key.J }, label = "J", lane = 2 },
            new KeyCap { keys = new[] { Key.K }, label = "K", lane = 3 },
        };

        static readonly KeyCap[] ArrowKeys =
        {
            new KeyCap { keys = new[] { Key.LeftArrow, Key.A }, label = "←", lane = 0 },
            new KeyCap { keys = new[] { Key.DownArrow, Key.S }, label = "↓", lane = 1 },
            new KeyCap { keys = new[] { Key.UpArrow, Key.W }, label = "↑", lane = 2 },
            new KeyCap { keys = new[] { Key.RightArrow, Key.D }, label = "→", lane = 3 },
        };

        static readonly KeyCap[] RunnerKeys =
        {
            new KeyCap { keys = new[] { Key.UpArrow, Key.F, Key.Space }, label = "↑ F", lane = 0 },
            new KeyCap { keys = new[] { Key.DownArrow, Key.J }, label = "↓ J", lane = 1 },
        };

        /// <summary>현재 곡 위치(초). 시작 전에는 음수(리드인).</summary>
        public float SongTime => State == RunState.Playing
            ? (float)(AudioSettings.dspTime - dspSongStart) - audioOffset
            : frozenSongTime;

        /// <summary>그 레인을 지금 누르고 있는지.</summary>
        public bool IsHeld(int lane) => lane >= 0 && lane < held.Length && held[lane];

        public event Action<RunState> StateChanged;
        public event Action<NoteState, Judgement, float> Judged;   // 노트, 판정, 오차(초, +면 늦음). 롱노트는 머리와 끝에 한 번씩
        public event Action<int> Pressed;                          // 레인
        public event Action<NoteState> MashHit;                    // 연타 한 번
        public event Action RunReset;

        readonly List<NoteState> notes = new List<NoteState>();
        readonly List<NoteState> activeHolds = new List<NoteState>();
        readonly bool[] held = new bool[4];
        readonly bool[] keyboardHeld = new bool[4];
        AudioSource music;
        AudioClip songClip;
        List<ChartNote> chartNotes;
        double dspSongStart;
        float frozenSongTime;
        int nextPending;

        void Awake()
        {
            music = GetComponent<AudioSource>();
            music.playOnAwake = false;
            music.loop = false;
            if (GameSession.TryTakeSelection(out var picked))
            {
                chart = picked; // 메뉴에서 고른 곡 (null = 데모곡)
                difficulty = GameSession.Difficulty;
            }
            LoadSong();
            ResetRun();
        }

        void LoadSong()
        {
            if (chart != null && chart.audioClip != null && chart.analysis != null && chart.analysis.notes.Count > 0)
            {
                songClip = chart.audioClip;
                chartNotes = Difficulties.Notes(chart.analysis, difficulty, chart.settings);
                Bpm = chart.analysis.bpm;
                FirstBeatTime = chart.analysis.firstBeatTime;
            }
            else
            {
                songClip = ProceduralAssets.MakeDemoSong(out var samples, out int rate);
                var settings = new RhythmAnalysisSettings { subdivision = 4, minNoteInterval = 0.2f, minNoteStrength = 0.25f };
                var analysis = RhythmAnalyzer.Analyze(samples, rate, settings);
                chartNotes = Difficulties.Notes(analysis, difficulty, settings);
                Bpm = analysis.bpm;
                FirstBeatTime = analysis.firstBeatTime;
            }
            music.clip = songClip;
            SongLength = songClip.length;
        }

        // ------------------------------------------------------------ 채보 구성

        /// <summary>
        /// 대역 → 레인. 4레인에서는 대역마다 이웃한 두 레인을 번갈아 쓴다
        /// (저역 1·2, 중역 2·3, 고역 3·4) — 같은 소리가 이어져도 한 레인에 몰리지 않게.
        /// </summary>
        int LaneFor(ChartNote n, int[] bandCounter)
        {
            int band = Mathf.Clamp((int)n.band, 0, 2);
            if (mode == GameMode.Line) return band == 0 ? 0 : 1;
            if (mode == GameMode.Runner) return band == 0 ? 0 : band == 2 ? 1 : (bandCounter[1]++ & 1); // 저역 점프, 고역 슬라이드, 중역 번갈아
            if (LaneCount == 3) return band;
            return band + (bandCounter[band]++ & 1);
        }

        void BuildNotes()
        {
            notes.Clear();
            var bandCounter = new int[3];
            float minGap = mode == GameMode.Runner ? runnerMinGap : mode == GameMode.Move ? moveMinGap : 0f;
            float lastTime = float.NegativeInfinity;
            foreach (var n in chartNotes)
            {
                if (n.time - lastTime < minGap) continue;
                lastTime = n.time;
                notes.Add(new NoteState { time = n.time, lane = LaneFor(n, bandCounter) });
            }
            AddSpecialNotes();
            if (mode == GameMode.Move) AssignMoveCells();
        }

        /// <summary>
        /// 마디 단위로 롱노트와 연타 구간을 만든다. 분석기는 소리의 길이를 모르므로 곡 구조(마디)를 기준으로 배치한다.
        /// 그 구간(앞뒤 반 박 여유 포함)에 있던 일반 노트는 지운다 — 어느 모드에서도 손이 겹치지 않게.
        /// </summary>
        void AddSpecialNotes()
        {
            float beat = BeatInterval, bar = beat * 4f;
            if (notes.Count == 0 || bar <= 0f || (!longNotes && !mashNotes)) return;

            var specials = new List<NoteState>();
            int lastBar = Mathf.FloorToInt((SongLength - FirstBeatTime) / bar) - 1;
            for (int b = 1; b < lastBar; b++)
            {
                float start = FirstBeatTime + b * bar;
                if (mashNotes && mashEveryBars > 0 && b % mashEveryBars == mashEveryBars - 1)
                {
                    var first = FirstTapIn(start, start + bar);
                    if (first == null) continue; // 소리가 없는 마디는 건너뛴다
                    float end = start + bar - beat * 0.5f;
                    specials.Add(new NoteState
                    {
                        kind = NoteKind.Mash, time = start, endTime = end, lane = first.lane,
                        required = Mathf.Max(4, Mathf.RoundToInt((end - start) * mashHitsPerSecond)),
                    });
                }
                else if (longNotes && holdEveryBars > 0 && b % holdEveryBars == 1)
                {
                    var head = FirstTapIn(start - beat * 0.25f, start + beat * 2f); // 엇박 곡도 잡히게 두 박까지 찾는다
                    if (head == null) continue;
                    specials.Add(new NoteState { kind = NoteKind.Hold, time = head.time, endTime = head.time + holdBeats * beat, lane = head.lane });
                }
            }

            foreach (var s in specials)
            {
                float from = s.time - beat * 0.5f, to = s.endTime + beat * 0.5f;
                notes.RemoveAll(n => n.kind == NoteKind.Tap && n.time >= from && n.time <= to);
            }
            notes.AddRange(specials);
            notes.Sort((a, b) => a.time.CompareTo(b.time));
        }

        NoteState FirstTapIn(float from, float to)
        {
            foreach (var n in notes)
            {
                if (n.time >= to) break;
                if (n.time >= from && n.kind == NoteKind.Tap) return n;
            }
            return null;
        }

        /// <summary>Move 모드: 경로를 미리 걸어 보며 칸을 정한다. 격자 밖으로 나가면 반대 방향으로 뒤집는다.</summary>
        void AssignMoveCells()
        {
            var pos = StartCell;
            foreach (var n in notes)
            {
                if (n.kind != NoteKind.Mash)
                {
                    var next = pos + Directions[n.lane];
                    if (next.x < 0 || next.y < 0 || next.x >= moveGrid.x || next.y >= moveGrid.y)
                    {
                        n.lane = 3 - n.lane; // ← ↔ →, ↓ ↔ ↑
                        next = pos + Directions[n.lane];
                    }
                    pos = next;
                }
                n.cell = pos; // 연타는 제자리
            }
        }

        // ------------------------------------------------------------ 런

        public void ResetRun()
        {
            music.Stop();
            BuildNotes();
            activeHolds.Clear();
            Array.Clear(held, 0, held.Length);
            Array.Clear(keyboardHeld, 0, keyboardHeld.Length);
            nextPending = 0;
            Score = Combo = MaxCombo = Perfects = Goods = Misses = 0;
            Gauge = gaugeStart;
            BestScore = GameSession.BestScore(mode, difficulty, chart);
            NewRecord = false;
            frozenSongTime = -leadIn;
            State = RunState.Ready;
            RunReset?.Invoke();
            StateChanged?.Invoke(State);
        }

        public void StartRun()
        {
            if (State != RunState.Ready) return;
            dspSongStart = AudioSettings.dspTime + leadIn;
            music.PlayScheduled(dspSongStart);
            SetState(RunState.Playing);
        }

        void SetState(RunState s)
        {
            if (State == RunState.Playing) frozenSongTime = SongTime;
            State = s;
            if (s == RunState.Cleared || s == RunState.Failed)
            {
                NewRecord = GameSession.SubmitScore(mode, difficulty, chart, Score);
                BestScore = GameSession.BestScore(mode, difficulty, chart);
            }
            StateChanged?.Invoke(s);
        }

        void Update()
        {
            var kb = Keyboard.current;
            switch (State)
            {
                case RunState.Ready:
                    if (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)) StartRun();
                    else if (kb != null && kb.escapeKey.wasPressedThisFrame) GameSession.GoToMenu();
                    break;

                case RunState.Playing:
                    if (kb != null)
                    {
                        ReadKeyboard(kb);
                        if (kb.escapeKey.wasPressedThisFrame) { ResetRun(); return; }
                    }
                    UpdateHolds();
                    SweepMisses();
                    if (State == RunState.Playing && SongTime >= SongLength) SetState(RunState.Cleared);
                    break;

                default:
                    if (kb != null && kb.escapeKey.wasPressedThisFrame) { GameSession.GoToMenu(); break; }
                    if (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.rKey.wasPressedThisFrame))
                    {
                        ResetRun();
                        StartRun();
                    }
                    break;
            }
        }

        void ReadKeyboard(Keyboard kb)
        {
            Span<bool> down = stackalloc bool[4];
            foreach (var cap in KeyGuide)
            foreach (var key in cap.keys)
            {
                var k = kb[key];
                if (k.wasPressedThisFrame && State == RunState.Playing) { Press(cap.lane); keyboardHeld[cap.lane] = true; }
                down[cap.lane] |= k.isPressed;
            }
            // 키보드로 누른 레인은 그 레인의 키를 모두 떼면 놓은 것으로 본다
            for (int lane = 0; lane < keyboardHeld.Length; lane++)
                if (keyboardHeld[lane] && !down[lane])
                {
                    keyboardHeld[lane] = false;
                    Release(lane);
                }
        }

        /// <summary>키 입력 처리. 가장 이른 미판정 노트가 판정 범위 안이면 판정한다. 연타 구간이면 횟수를 센다.</summary>
        public void Press(int lane)
        {
            if (State != RunState.Playing) return;
            held[lane] = true;
            Pressed?.Invoke(lane);

            float now = SongTime;
            if (nextPending >= notes.Count) return;
            var note = notes[nextPending];

            if (note.kind == NoteKind.Mash)
            {
                if (now >= note.time - goodWindow && now <= note.endTime)
                {
                    note.hits++;
                    Score += scoreMashHit;
                    MashHit?.Invoke(note);
                }
                return;
            }

            float error = now - note.time;
            if (Mathf.Abs(error) > missWindow) return;   // 노트가 멀면 헛스윙 (벌점 없음)

            if (note.lane != lane) Judge(note, Judgement.Miss, error);
            else if (Mathf.Abs(error) <= perfectWindow) Judge(note, Judgement.Perfect, error);
            else if (Mathf.Abs(error) <= goodWindow) Judge(note, Judgement.Good, error);
            else Judge(note, Judgement.Miss, error);
        }

        /// <summary>레인에서 손을 뗐다. 누르고 있던 롱노트가 있으면 끝 판정에 쓰인다.</summary>
        public void Release(int lane)
        {
            if (lane >= 0 && lane < held.Length) held[lane] = false;
        }

        void UpdateHolds()
        {
            float now = SongTime;
            for (int i = activeHolds.Count - 1; i >= 0 && State == RunState.Playing; i--)
            {
                var n = activeHolds[i];
                bool finished = now >= n.endTime;
                bool letGo = !held[n.lane];
                if (!finished && !(letGo)) continue;
                // 끝 직전(grace)에 뗀 것은 성공
                var j = finished || now >= n.endTime - holdReleaseGrace ? Judgement.Perfect : Judgement.Miss;
                activeHolds.RemoveAt(i);
                n.holding = false;
                n.tailDone = true;
                n.tailResult = j;
                Count(j);
                Judged?.Invoke(n, j, 0f);
                CheckFail();
            }
        }

        void SweepMisses()
        {
            float now = SongTime;
            while (State == RunState.Playing && nextPending < notes.Count)
            {
                var n = notes[nextPending];
                if (n.kind == NoteKind.Mash)
                {
                    if (now <= n.endTime) break;
                    float ratio = n.hits / (float)n.required;
                    Judge(n, ratio >= 1f ? Judgement.Perfect : ratio >= 0.5f ? Judgement.Good : Judgement.Miss, 0f);
                }
                else if (now - n.time > missWindow) Judge(n, Judgement.Miss, now - n.time);
                else break;
            }
        }

        void Judge(NoteState note, Judgement j, float error)
        {
            note.judged = true;
            note.result = j;
            while (nextPending < notes.Count && notes[nextPending].judged) nextPending++;

            if (note.kind == NoteKind.Hold)
            {
                if (j == Judgement.Miss) { note.tailDone = true; note.tailResult = Judgement.Miss; } // 머리를 놓치면 끝도 없다
                else { note.holding = true; activeHolds.Add(note); }
            }

            Count(j);
            Judged?.Invoke(note, j, error);
            CheckFail();
        }

        void Count(Judgement j)
        {
            switch (j)
            {
                case Judgement.Perfect:
                    Perfects++;
                    Combo++;
                    Score += scorePerfect;
                    Gauge = Mathf.Min(1f, Gauge + gaugePerfect);
                    break;
                case Judgement.Good:
                    Goods++;
                    Combo++;
                    Score += scoreGood;
                    Gauge = Mathf.Min(1f, Gauge + gaugeGood);
                    break;
                default:
                    Misses++;
                    Combo = 0;
                    Gauge = Mathf.Max(0f, Gauge - gaugeMiss);
                    break;
            }
            MaxCombo = Mathf.Max(MaxCombo, Combo);
        }

        void CheckFail()
        {
            if (Gauge > 0f || State != RunState.Playing) return;
            music.Stop();
            activeHolds.Clear();
            SetState(RunState.Failed);
        }
    }
}
