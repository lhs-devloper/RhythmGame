using System;
using System.Runtime.InteropServices;

namespace RhythmGame.Game
{
    /// <summary>오디오 파일 하나를 고르는 OS 파일 대화상자. 지원하지 않는 플랫폼에서는 Supported가 false.</summary>
    public static class FilePicker
    {
#if UNITY_EDITOR
        public static bool Supported => true;

        public static string PickAudio(string title)
        {
            var path = UnityEditor.EditorUtility.OpenFilePanelWithFilters(title, "", new[] { "오디오", "mp3,wav,ogg" });
            return string.IsNullOrEmpty(path) ? null : path;
        }
#elif UNITY_STANDALONE_WIN
        public static bool Supported => true;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OpenFileName
        {
            public int structSize;
            public IntPtr owner, instance;
            public string filter, customFilter;
            public int maxCustomFilter, filterIndex;
            public IntPtr file;
            public int maxFile;
            public string fileTitle;
            public int maxFileTitle;
            public string initialDir, title;
            public int flags;
            public short fileOffset, fileExtension;
            public string defExt;
            public IntPtr custData, hook;
            public string templateName;
            public IntPtr reserved;
            public int reserved2, flagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] static extern bool GetOpenFileNameW(ref OpenFileName ofn);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();

        const int MaxPath = 2048;
        const int OfnExplorer = 0x80000, OfnFileMustExist = 0x1000, OfnPathMustExist = 0x800, OfnNoChangeDir = 0x8;

        public static string PickAudio(string title)
        {
            IntPtr buffer = Marshal.AllocHGlobal(MaxPath * 2);
            try
            {
                Marshal.Copy(new byte[MaxPath * 2], 0, buffer, MaxPath * 2);
                var ofn = new OpenFileName
                {
                    structSize = Marshal.SizeOf<OpenFileName>(),
                    owner = GetActiveWindow(),
                    filter = "오디오 (mp3, wav, ogg)\0*.mp3;*.wav;*.ogg\0\0",
                    filterIndex = 1,
                    file = buffer,
                    maxFile = MaxPath,
                    title = title,
                    flags = OfnExplorer | OfnFileMustExist | OfnPathMustExist | OfnNoChangeDir,
                };
                return GetOpenFileNameW(ref ofn) ? Marshal.PtrToStringUni(buffer) : null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
#else
        public static bool Supported => false;
        public static string PickAudio(string title) => null;
#endif
    }
}
