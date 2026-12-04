using UnityEngine;
using UnityEngine.UI;

namespace RhythmGame.Game
{
    /// <summary>코드로 uGUI를 짜는 작은 도우미. 좌표는 부모 기준 비율(앵커)로 준다.</summary>
    public static class UiKit
    {
        static Font font;
        public static Font Font => font != null ? font : font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 32);

        public static RectTransform Group(Transform parent, string name, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        public static Image Panel(Transform parent, string name, Color color, Vector2 min, Vector2 max, Sprite sprite = null)
        {
            var rt = Group(parent, name, min, max);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.sprite = sprite;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>앵커 한 점에 고정 크기(px)로 놓는 이미지 — 원·아이콘이 찌그러지지 않게.</summary>
        public static Image Dot(Transform parent, Sprite sprite, Color color, Vector2 at, Vector2 sizePx, float rotation = 0f)
        {
            var img = Panel(parent, sprite != null ? sprite.name : "Dot", color, at, at, sprite);
            var rt = img.rectTransform;
            rt.sizeDelta = sizePx;
            rt.localRotation = Quaternion.Euler(0f, 0f, rotation);
            return img;
        }

        public static Text Label(Transform parent, string text, int size, Color color, Vector2 anchor, FontStyle style = FontStyle.Normal, TextAnchor align = TextAnchor.MiddleCenter, float width = 1600f)
        {
            var rt = Group(parent, "Label", anchor, anchor);
            rt.pivot = align == TextAnchor.UpperLeft || align == TextAnchor.MiddleLeft ? new Vector2(0f, align == TextAnchor.UpperLeft ? 1f : 0.5f)
                     : align == TextAnchor.UpperRight || align == TextAnchor.MiddleRight ? new Vector2(1f, align == TextAnchor.UpperRight ? 1f : 0.5f)
                     : new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width, size * 2.4f);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        public static void Shadow(Graphic g, float distance = 3f)
        {
            var s = g.gameObject.AddComponent<Shadow>();
            s.effectColor = Palette.WithAlpha(Palette.Shadow, 0.9f);
            s.effectDistance = new Vector2(distance, -distance);
        }

        public static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

        public static string FormatTime(float seconds)
        {
            int s = Mathf.Max(0, Mathf.RoundToInt(seconds));
            return $"{s / 60}:{s % 60:00}";
        }
    }
}
