using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using RhythmGame.Analysis;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace RhythmGame.Game
{
    /// <summary>
    /// 플레이어가 등록한 노래(내 노래). 노래 폴더의 mp3/wav/ogg를 찾아 자동으로 분석해 채보를 만들고,
    /// 결과를 폴더 안 .charts/에 캐시해 다음부터는 바로 불러온다. 파일이 바뀌면 다시 분석한다.
    /// 오디오는 무거우므로 고른 곡만 메모리에 올리고 최근 몇 곡만 유지한다.
    /// </summary>
    public static class SongLibrary
    {
        public enum State { Queued, Analyzing, Ready, Failed }

        public class Entry
        {
            public string path;
            public string fileName;
            public long size, ticks;
            public State state;
            public float progress;          // 분석 진행률 0..1
            public string error;
            public string title, artist;
            public RhythmChart chart;       // Ready일 때. chart.audioClip은 불러온 동안만 채워진다
            public bool clipLoading;
            public string clipError;

            public bool ClipReady => chart != null && chart.audioClip != null;
        }

        [Serializable]
        class CacheFile
        {
            public int version;
            public long size, ticks;
            public string title, artist;
            public RhythmAnalysisSettings settings;
            public RhythmAnalysisResult analysis;
        }

        /// <summary>분석 방식이 바뀌면 올려서 옛 캐시를 버린다.</summary>
        const int CacheVersion = 1;
        const int MaxLoadedClips = 2;

        public static readonly string[] Extensions = { ".mp3", ".wav", ".ogg" };

        static readonly List<Entry> entries = new List<Entry>();
        static readonly LinkedList<Entry> loadedClips = new LinkedList<Entry>(); // 최근에 쓴 곡이 앞
        static Runner runner;
        static bool working;

        /// <summary>목록이나 상태가 바뀔 때마다 증가한다 (UI 갱신 판단용).</summary>
        public static int Version { get; private set; }
        public static IReadOnlyList<Entry> Entries => entries;

        public static string Folder => Path.Combine(Application.persistentDataPath, "Songs");
        static string CacheFolder => Path.Combine(Folder, ".charts");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            entries.Clear();
            loadedClips.Clear();
            runner = null;
            working = false;
            Version = 0;
        }

        static bool IsAudio(string path) => Array.IndexOf(Extensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;

        // ------------------------------------------------------------ 폴더 스캔

        /// <summary>노래 폴더를 다시 읽는다. 새 파일은 캐시가 있으면 바로, 없으면 분석 대기열에 넣는다.</summary>
        public static void Refresh()
        {
            Directory.CreateDirectory(Folder);
            var files = new List<string>();
            foreach (var f in Directory.GetFiles(Folder))
                if (IsAudio(f)) files.Add(f);
            files.Sort(StringComparer.OrdinalIgnoreCase);

            bool changed = false;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var e = entries[i];
                var info = new FileInfo(e.path);
                if (info.Exists && info.Length == e.size && info.LastWriteTimeUtc.Ticks == e.ticks) continue;
                if (e.state == State.Analyzing) continue; // 끝나면 다음 스캔에서 다시 확인
                Forget(e);
                entries.RemoveAt(i);
                changed = true;
            }

            foreach (var f in files)
            {
                if (entries.Exists(e => string.Equals(e.path, f, StringComparison.OrdinalIgnoreCase))) continue;
                entries.Add(CreateEntry(f));
                changed = true;
            }
            if (changed)
            {
                entries.Sort((a, b) => string.Compare(a.fileName, b.fileName, StringComparison.OrdinalIgnoreCase));
                Version++;
            }
            Pump();
        }

        static Entry CreateEntry(string path)
        {
            var info = new FileInfo(path);
            var e = new Entry
            {
                path = path,
                fileName = Path.GetFileNameWithoutExtension(path),
                size = info.Length,
                ticks = info.LastWriteTimeUtc.Ticks,
                state = State.Queued,
            };
            ReadTags(path, e.fileName, out e.title, out e.artist);

            // 같은 파일을 이미 분석했으면 그 결과를 쓴다
            try
            {
                var cachePath = CachePath(e);
                if (File.Exists(cachePath))
                {
                    var cache = JsonUtility.FromJson<CacheFile>(File.ReadAllText(cachePath));
                    if (cache != null && cache.version == CacheVersion && cache.size == e.size && cache.ticks == e.ticks && cache.analysis != null)
                    {
                        e.title = cache.title;
                        e.artist = cache.artist;
                        e.chart = MakeChart(e, cache.settings, cache.analysis);
                        e.state = State.Ready;
                        e.progress = 1f;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SongLibrary] 캐시를 읽지 못해 다시 분석합니다: {e.fileName} ({ex.Message})");
            }
            return e;
        }

        static string CachePath(Entry e) => Path.Combine(CacheFolder, Path.GetFileName(e.path) + ".json");

        static RhythmChart MakeChart(Entry e, RhythmAnalysisSettings settings, RhythmAnalysisResult analysis)
        {
            var chart = ScriptableObject.CreateInstance<RhythmChart>();
            chart.name = "user." + e.fileName; // 최고 점수 저장 키로도 쓰인다
            chart.hideFlags = HideFlags.DontUnloadUnusedAsset;
            chart.title = e.title;
            chart.artist = e.artist;
            chart.settings = settings ?? new RhythmAnalysisSettings();
            chart.analysis = analysis;
            return chart;
        }

        // ------------------------------------------------------------ 등록 · 삭제

        /// <summary>파일을 노래 폴더로 복사해 등록한다. 등록된 곡은 자동으로 분석된다.</summary>
        public static Entry Register(string sourcePath, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath)) { error = "파일을 찾을 수 없습니다."; return null; }
            if (!IsAudio(sourcePath)) { error = "mp3 · wav · ogg 파일만 등록할 수 있습니다."; return null; }

            Directory.CreateDirectory(Folder);
            string full = Path.GetFullPath(sourcePath);
            string dest = full;
            if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(Folder), StringComparison.OrdinalIgnoreCase))
            {
                string name = Path.GetFileNameWithoutExtension(full), ext = Path.GetExtension(full);
                dest = Path.Combine(Folder, name + ext);
                for (int n = 2; File.Exists(dest); n++) dest = Path.Combine(Folder, $"{name} ({n}){ext}");
                try
                {
                    File.Copy(full, dest);
                    File.SetAttributes(dest, FileAttributes.Normal); // 원본이 읽기 전용이어도 나중에 지울 수 있게
                }
                catch (Exception ex) { error = "복사하지 못했습니다: " + ex.Message; return null; }
            }
            Refresh();
            return entries.Find(e => string.Equals(e.path, dest, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>노래 파일과 그 채보 캐시를 지운다. 실패하면 false와 이유.</summary>
        public static bool Remove(Entry e, out string error)
        {
            error = null;
            if (e == null) return false;
            if (e.state == State.Analyzing) { error = "분석이 끝난 뒤에 지울 수 있어요"; return false; }
            try
            {
                foreach (var path in new[] { e.path, CachePath(e) })
                {
                    if (!File.Exists(path)) continue;
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                error = "지우지 못했어요: " + ex.Message;
                return false;
            }
            Forget(e);
            entries.Remove(e);
            Version++;
            return true;
        }

        static void Forget(Entry e)
        {
            UnloadClip(e);
            if (e.chart != null) Object.Destroy(e.chart);
            e.chart = null;
        }

        /// <summary>탐색기(Finder)에서 노래 폴더를 연다.</summary>
        public static void OpenFolder()
        {
            Directory.CreateDirectory(Folder);
            Application.OpenURL("file:///" + Folder.Replace('\\', '/'));
        }

        // ------------------------------------------------------------ 오디오

        /// <summary>곡의 오디오를 메모리에 올린다 (비동기). 이미 있으면 최근 사용으로 표시만 한다.</summary>
        public static void RequestClip(Entry e)
        {
            if (e == null || e.state != State.Ready) return;
            if (e.ClipReady) { Touch(e); return; }
            if (e.clipLoading) return;
            e.clipLoading = true;
            e.clipError = null;
            Runner.Instance.StartCoroutine(LoadClipRoutine(e));
        }

        static IEnumerator LoadClipRoutine(Entry e)
        {
            AudioClip clip = null;
            string error = null;
            yield return LoadAudio(e.path, (c, err) => { clip = c; error = err; });
            e.clipLoading = false;
            if (clip == null || e.chart == null) { e.clipError = error ?? "오디오를 불러오지 못했습니다."; Version++; yield break; }
            AttachClip(e, clip);
            Version++;
        }

        static void AttachClip(Entry e, AudioClip clip)
        {
            clip.name = e.fileName;
            clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            e.chart.audioClip = clip;
            Touch(e);
        }

        static void Touch(Entry e)
        {
            loadedClips.Remove(e);
            loadedClips.AddFirst(e);
            while (loadedClips.Count > MaxLoadedClips)
            {
                var old = loadedClips.Last.Value;
                loadedClips.RemoveLast();
                if (old.chart != null && old.chart.audioClip != null)
                {
                    Object.Destroy(old.chart.audioClip);
                    old.chart.audioClip = null;
                }
            }
        }

        static void UnloadClip(Entry e)
        {
            loadedClips.Remove(e);
            if (e.chart != null && e.chart.audioClip != null)
            {
                Object.Destroy(e.chart.audioClip);
                e.chart.audioClip = null;
            }
        }

        static AudioType TypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".mp3" => AudioType.MPEG,
            ".ogg" => AudioType.OGGVORBIS,
            _ => AudioType.WAV,
        };

        /// <summary>파일 앞부분으로 실제 오디오인지 확인한다 (깨진 파일을 Unity 디코더에 넘기면 콘솔 오류가 난다).</summary>
        static bool LooksLikeAudio(string path)
        {
            try
            {
                var b = new byte[12];
                using (var fs = File.OpenRead(path))
                    if (fs.Read(b, 0, 12) < 12) return false;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".wav") return b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'A' && b[10] == 'V' && b[11] == 'E';
                if (ext == ".ogg") return b[0] == 'O' && b[1] == 'g' && b[2] == 'g' && b[3] == 'S';
                return (b[0] == 'I' && b[1] == 'D' && b[2] == '3') || (b[0] == 0xFF && (b[1] & 0xE0) == 0xE0); // ID3 태그 또는 MPEG 프레임
            }
            catch { return false; }
        }

        static IEnumerator LoadAudio(string path, Action<AudioClip, string> done)
        {
            if (!LooksLikeAudio(path)) { done(null, "오디오 파일이 아니거나 손상되었습니다."); yield break; }
            using var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, TypeOf(path));
            var handler = (DownloadHandlerAudioClip)req.downloadHandler;
            handler.streamAudio = false;
            handler.compressed = false; // 샘플을 읽어야 하므로 풀어서 올린다
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) { done(null, "오디오를 읽지 못했습니다: " + req.error); yield break; }

            var clip = handler.audioClip;
            if (clip == null || clip.samples == 0) { done(null, "지원하지 않는 오디오 형식입니다."); yield break; }
            if (clip.loadState != AudioDataLoadState.Loaded)
            {
                clip.LoadAudioData();
                while (clip.loadState == AudioDataLoadState.Loading) yield return null;
            }
            if (clip.loadState != AudioDataLoadState.Loaded) { Object.Destroy(clip); done(null, "오디오를 디코딩하지 못했습니다."); yield break; }
            done(clip, null);
        }

        // ------------------------------------------------------------ 자동 분석

        static void Pump()
        {
            if (working) return;
            var next = entries.Find(e => e.state == State.Queued);
            if (next == null) return;
            working = true;
            Runner.Instance.StartCoroutine(AnalyzeRoutine(next));
        }

        static IEnumerator AnalyzeRoutine(Entry e)
        {
            e.state = State.Analyzing;
            e.progress = 0f;
            Version++;

            AudioClip clip = null;
            string error = null;
            yield return LoadAudio(e.path, (c, err) => { clip = c; error = err; });

            RhythmAnalysisResult result = null;
            var settings = new RhythmAnalysisSettings();
            if (clip != null)
            {
                e.progress = 0.05f;
                float[] mono = null;
                if (!RhythmAnalyzer.TryGetMonoSamples(clip, out mono, out error)) mono = null;
                if (mono != null)
                {
                    // 무거운 계산은 백그라운드 스레드에서 (화면이 멈추지 않게)
                    int rate = clip.frequency;
                    var task = Task.Run(() => RhythmAnalyzer.Analyze(mono, rate, settings, p => e.progress = 0.05f + 0.95f * p));
                    while (!task.IsCompleted) yield return null;
                    if (task.IsFaulted) error = "분석 실패: " + task.Exception?.GetBaseException().Message;
                    else result = task.Result;
                }
            }

            if (result != null && result.notes.Count == 0) error = "노트를 만들 만한 박자를 찾지 못했습니다.";

            if (runner == null) { if (clip != null) Object.Destroy(clip); yield break; } // Play 종료 등으로 라이브러리가 초기화됨

            if (error != null || result == null)
            {
                if (clip != null) Object.Destroy(clip);
                e.state = State.Failed;
                e.error = error ?? "알 수 없는 오류";
                Debug.LogWarning($"[SongLibrary] {e.fileName}: {e.error}");
            }
            else
            {
                e.chart = MakeChart(e, settings, result);
                AttachClip(e, clip); // 방금 불러온 오디오를 그대로 미리 듣기·플레이에 쓴다
                SaveCache(e, settings, result);
                e.state = State.Ready;
                e.progress = 1f;
                Debug.Log($"[SongLibrary] 채보 생성: {e.title} — BPM {result.bpm:F1}, 노트 {result.notes.Count}개");
            }
            Version++;
            working = false;
            Pump();
        }

        static void SaveCache(Entry e, RhythmAnalysisSettings settings, RhythmAnalysisResult result)
        {
            try
            {
                Directory.CreateDirectory(CacheFolder);
                var cache = new CacheFile { version = CacheVersion, size = e.size, ticks = e.ticks, title = e.title, artist = e.artist, settings = settings, analysis = result };
                File.WriteAllText(CachePath(e), JsonUtility.ToJson(cache));
            }
            catch (Exception ex) { Debug.LogWarning($"[SongLibrary] 채보 캐시 저장 실패: {ex.Message}"); }
        }

        /// <summary>코루틴을 돌릴 숨은 오브젝트 (씬이 바뀌어도 유지).</summary>
        class Runner : MonoBehaviour
        {
            public static Runner Instance
            {
                get
                {
                    if (runner == null)
                    {
                        var go = new GameObject("SongLibrary") { hideFlags = HideFlags.HideAndDontSave };
                        DontDestroyOnLoad(go);
                        runner = go.AddComponent<Runner>();
                    }
                    return runner;
                }
            }
        }

        // ------------------------------------------------------------ 곡 이름

        /// <summary>mp3의 ID3v2 태그(제목·아티스트)를 읽고, 없으면 "아티스트 - 제목" 꼴의 파일 이름을 나눈다.</summary>
        static void ReadTags(string path, string fileName, out string title, out string artist)
        {
            title = artist = null;
            try
            {
                if (Path.GetExtension(path).ToLowerInvariant() == ".mp3") ReadId3(path, out title, out artist);
            }
            catch { /* 태그가 깨져 있으면 파일 이름으로 */ }

            if (string.IsNullOrWhiteSpace(title))
            {
                int dash = fileName.IndexOf(" - ", StringComparison.Ordinal);
                if (dash > 0)
                {
                    artist ??= fileName.Substring(0, dash).Trim();
                    title = fileName.Substring(dash + 3).Trim();
                }
                else title = fileName.Replace('_', ' ');
            }
            title = title.Trim();
            artist = string.IsNullOrWhiteSpace(artist) ? "" : artist.Trim();
        }

        static void ReadId3(string path, out string title, out string artist)
        {
            title = artist = null;
            using var fs = File.OpenRead(path);
            var head = new byte[10];
            if (fs.Read(head, 0, 10) < 10 || head[0] != 'I' || head[1] != 'D' || head[2] != '3') return;
            int major = head[3];
            if (major < 3 || major > 4) return;
            int tagSize = Syncsafe(head, 6);
            var tag = new byte[Mathf.Min(tagSize, 1 << 20)];
            int read = fs.Read(tag, 0, tag.Length);

            int pos = 0;
            if ((head[5] & 0x40) != 0 && read >= 4) // 확장 헤더 건너뛰기
                pos += major == 4 ? Syncsafe(tag, 0) : BigEndian(tag, 0) + 4;

            while (pos + 10 <= read && tag[pos] != 0)
            {
                string id = Encoding.ASCII.GetString(tag, pos, 4);
                int size = major == 4 ? Syncsafe(tag, pos + 4) : BigEndian(tag, pos + 4);
                pos += 10;
                if (size <= 0 || pos + size > read) break;
                if (id == "TIT2") title = DecodeText(tag, pos, size);
                else if (id == "TPE1") artist = DecodeText(tag, pos, size);
                pos += size;
                if (title != null && artist != null) break;
            }
        }

        static int Syncsafe(byte[] b, int i) => (b[i] & 0x7F) << 21 | (b[i + 1] & 0x7F) << 14 | (b[i + 2] & 0x7F) << 7 | (b[i + 3] & 0x7F);
        static int BigEndian(byte[] b, int i) => b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3];

        static string DecodeText(byte[] b, int start, int size)
        {
            if (size < 2) return null;
            int s = start + 1, n = size - 1;
            if (b[start] == 0)
            {
                // ISO-8859-1로 표시돼 있어도 실제로는 CP949 등인 경우가 많다 → ASCII가 아니면 파일 이름을 쓴다
                for (int i = s; i < s + n; i++) if (b[i] >= 0x80) return null;
                return Encoding.ASCII.GetString(b, s, n).TrimEnd('\0').Trim();
            }
            var enc = b[start] switch
            {
                1 => Encoding.Unicode,          // BOM이 있는 UTF-16 (BOM은 아래에서 판단)
                2 => Encoding.BigEndianUnicode,
                _ => Encoding.UTF8,
            };
            if (b[start] == 1 && n >= 2)
            {
                if (b[s] == 0xFE && b[s + 1] == 0xFF) enc = Encoding.BigEndianUnicode;
                if ((b[s] == 0xFF && b[s + 1] == 0xFE) || (b[s] == 0xFE && b[s + 1] == 0xFF)) { s += 2; n -= 2; }
            }
            return enc.GetString(b, s, n).TrimEnd('\0').Trim();
        }
    }
}
