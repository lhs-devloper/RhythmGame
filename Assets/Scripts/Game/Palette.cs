using UnityEngine;

namespace RhythmGame.Game
{
    /// <summary>
    /// 아트 바이블 — 모든 색은 여기서만 가져온다.
    /// 스타일: 어두운 무대 위 한 줄 트랙, 빛나는 둥근 노트가 맥동하는 타깃 링으로 미끄러져 온다.
    /// 무드: 조명은 없다 — 노트와 타깃이 광원. 차가운 남색 바탕, 따뜻한 주황 / 차가운 시안 두 색의 대비.
    /// </summary>
    public static class Palette
    {
        public static readonly Color Background = Hex("#10142A"); // 잉크 남색
        public static readonly Color Track      = Hex("#1C2347"); // 트랙
        public static readonly Color TrackEdge  = Hex("#3A4890"); // 트랙 테두리, 마디선
        public static readonly Color Target     = Hex("#EEF1FF"); // 타깃 링
        public static readonly Color BeatNote   = Hex("#FF8A3D"); // 주황 노트 (F / J)
        public static readonly Color AccentNote = Hex("#3DD6F5"); // 시안 노트 (D / K), TRIO 오른쪽
        public static readonly Color TrioMid    = Hex("#F05AA0"); // TRIO 가운데 (마젠타)
        public static readonly Color RadialUp   = Hex("#A98BFF"); // RADIAL 위쪽 (보라)
        public static readonly Color Portal     = Hex("#252E5C"); // TRIO 포털
        public static readonly Color NoteRim    = Hex("#0A0D1C"); // 노트 테두리
        public static readonly Color Text       = Hex("#EEF1FF");
        public static readonly Color TextDim    = Hex("#8C93C0");
        public static readonly Color Perfect    = Hex("#F7E04B"); // 강조색
        public static readonly Color Good       = Hex("#7CF08A");
        public static readonly Color Miss       = Hex("#FF4D6D");
        public static readonly Color Shadow     = Hex("#060814");

        public static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            return c;
        }
    }
}
