using RhythmGame.Analysis;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RhythmGame.Game
{
    /// <summary>
    /// 씬 사이에 넘기는 선택 상태(메뉴 → 게임 씬)와 최고 점수 저장.
    /// 게임 씬을 메뉴 없이 바로 Play하면 선택이 없으므로 씬에 지정된 채보를 그대로 쓴다.
    /// </summary>
    public static class GameSession
    {
        public const string MenuScene = "MainMenu";

        static bool pending;
        static RhythmChart pendingChart;

        /// <summary>마지막으로 고른 난이도 (다음 실행에도 기억).</summary>
        public static Difficulty Difficulty
        {
            get => (Difficulty)Mathf.Clamp(PlayerPrefs.GetInt("difficulty", (int)Difficulty.Normal), 0, Difficulties.All.Length - 1);
            set { PlayerPrefs.SetInt("difficulty", (int)value); PlayerPrefs.Save(); }
        }

        /// <summary>메뉴로 돌아왔을 때 이어서 보여 줄 커서 (스타일·노래).</summary>
        public static bool HasMenuCursor { get; private set; }
        public static int MenuModeIndex { get; private set; }
        public static int MenuSongIndex { get; private set; }

        // Play 진입 시 도메인 리로드가 꺼져 있어도 이전 세션의 선택이 남지 않게
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            pending = false;
            pendingChart = null;
            HasMenuCursor = false;
            MenuModeIndex = MenuSongIndex = 0;
        }

        /// <summary>메뉴에서 고른 곡(null = 데모곡)을 다음 게임 씬에 넘기고 그 씬을 연다.</summary>
        public static void Launch(string scene, RhythmChart chart, int modeIndex, int songIndex)
        {
            pending = true;
            pendingChart = chart;
            HasMenuCursor = true;
            MenuModeIndex = modeIndex;
            MenuSongIndex = songIndex;
            SceneManager.LoadScene(scene);
        }

        /// <summary>메뉴에서 넘어온 곡이 있으면 꺼낸다 (한 번만).</summary>
        public static bool TryTakeSelection(out RhythmChart chart)
        {
            chart = pendingChart;
            bool had = pending;
            pending = false;
            pendingChart = null;
            return had;
        }

        public static bool MenuAvailable => Application.CanStreamedLevelBeLoaded(MenuScene);

        public static void GoToMenu()
        {
            if (MenuAvailable) SceneManager.LoadScene(MenuScene);
        }

        // ------------------------------------------------------------ 최고 점수

        // 최고 점수는 스타일 · 난이도 · 곡마다 따로
        static string Key(GameMode mode, Difficulty difficulty, RhythmChart chart) => $"best.{mode}.{difficulty}.{(chart != null ? chart.name : "demo")}";

        public static int BestScore(GameMode mode, Difficulty difficulty, RhythmChart chart) => PlayerPrefs.GetInt(Key(mode, difficulty, chart), 0);

        /// <summary>점수를 기록한다. 최고 기록을 넘었으면 true.</summary>
        public static bool SubmitScore(GameMode mode, Difficulty difficulty, RhythmChart chart, int score)
        {
            if (score <= BestScore(mode, difficulty, chart)) return false;
            PlayerPrefs.SetInt(Key(mode, difficulty, chart), score);
            PlayerPrefs.Save();
            return true;
        }
    }
}
