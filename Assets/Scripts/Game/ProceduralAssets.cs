using System;
using UnityEngine;

namespace RhythmGame.Game
{
    /// <summary>외부 에셋 없이 쓰는 스프라이트·효과음·데모곡 생성기.</summary>
    public static class ProceduralAssets
    {
        const int SampleRate = 44100;
        static Sprite circle, ring, thinRing, square, triangle;

        // Play 진입 시 도메인 리로드가 꺼져 있으면 static이 남지만 런타임 스프라이트는 파괴된다.
        // UnityEngine.Object의 == null 검사로 다시 만든다 (??= 는 파괴 여부를 감지하지 못함).
        public static Sprite Circle => circle != null ? circle : circle = MakeCircleSprite(128, 0f);
        public static Sprite Ring => ring != null ? ring : ring = MakeCircleSprite(128, 0.82f);
        /// <summary>크게 키워도 두꺼워지지 않는 가는 고리 (조여 오는 연출용).</summary>
        public static Sprite ThinRing => thinRing != null ? thinRing : thinRing = MakeCircleSprite(256, 0.95f);
        public static Sprite Square => square != null ? square : square = MakeSquareSprite();
        /// <summary>위를 가리키는 삼각형 (화살표용).</summary>
        public static Sprite Triangle => triangle != null ? triangle : triangle = MakeTriangleSprite(96);

        static Sprite MakeTriangleSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            Vector2 a = new Vector2(0.5f, 0.92f), b = new Vector2(0.06f, 0.12f), c = new Vector2(0.94f, 0.12f);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2((x + 0.5f) / size, (y + 0.5f) / size);
                // 세 변까지의 부호 있는 거리 중 최소값 → 안티에일리어싱된 알파
                float d = Mathf.Min(EdgeDistance(p, a, b), Mathf.Min(EdgeDistance(p, b, c), EdgeDistance(p, c, a)));
                px[y * size + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01(d * size + 0.5f)));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }

        static float EdgeDistance(Vector2 p, Vector2 from, Vector2 to)
        {
            var e = to - from;
            return (e.x * (p.y - from.y) - e.y * (p.x - from.x)) / e.magnitude; // 반시계 정점 순서: 안쪽이 +
        }

        static Sprite MakeCircleSprite(int size, float innerRadius)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
                float outer = Mathf.Clamp01((1f - d) * r);               // 바깥 안티에일리어싱
                float inner = innerRadius > 0f ? Mathf.Clamp01((d - innerRadius) * r) : 1f;
                px[y * size + x] = new Color32(255, 255, 255, (byte)(255 * outer * inner));
            }
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }

        static Sprite MakeSquareSprite()
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4);
        }

        // ------------------------------------------------------------ 효과음

        /// <summary>
        /// 음정이 있는 팝 사운드. cue=true면 구슬이 튀어나올 때의 부드러운 "뽁" (위로 휘는 음정),
        /// false면 타격 시의 밝은 "팡" (배음 + 짧은 잡음).
        /// </summary>
        public static AudioClip MakePop(float freq, bool cue)
        {
            float dur = cue ? 0.09f : 0.14f;
            int len = (int)(dur * SampleRate);
            var data = new float[len];
            var rng = new System.Random((int)freq);
            double phase = 0;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                float f = cue ? freq * (0.7f + 0.3f * MathF.Min(1f, t / 0.04f)) : freq;
                phase += 2.0 * Math.PI * f / SampleRate;
                float attack = MathF.Min(1f, t / 0.003f);
                if (cue)
                {
                    data[i] = 0.5f * attack * MathF.Exp(-t / 0.03f) * (float)Math.Sin(phase);
                }
                else
                {
                    float noise = (float)(rng.NextDouble() * 2 - 1);
                    data[i] = attack * (0.45f * MathF.Exp(-t / 0.05f) * (float)Math.Sin(phase)
                                      + 0.2f * MathF.Exp(-t / 0.04f) * (float)Math.Sin(phase * 2)
                                      + 0.2f * MathF.Exp(-t / 0.008f) * noise);
                }
            }
            var clip = AudioClip.Create(cue ? "Cue" : "Pop", len, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public static AudioClip MakeHitSound(bool low)
        {
            int len = (int)(0.12f * SampleRate);
            var data = new float[len];
            var rng = new System.Random(low ? 7 : 11);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)SampleRate;
                if (low)
                {
                    float f = 90f + 120f * MathF.Exp(-t / 0.015f);
                    data[i] = 0.7f * MathF.Exp(-t / 0.05f) * MathF.Sin(2f * MathF.PI * f * t);
                }
                else
                {
                    float noise = (float)(rng.NextDouble() * 2 - 1);
                    data[i] = MathF.Exp(-t / 0.02f) * (0.35f * MathF.Sin(2f * MathF.PI * 1200f * t) + 0.25f * noise);
                }
            }
            var clip = AudioClip.Create(low ? "HitLow" : "HitHigh", len, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ------------------------------------------------------------ 데모곡

        /// <summary>110 BPM 드럼 + 베이스 + 패드 데모곡. 차트는 이 오디오를 RhythmAnalyzer로 분석해 만든다.</summary>
        public static AudioClip MakeDemoSong(out float[] samples, out int sampleRate)
        {
            const float bpm = 110f;
            const int bars = 20;
            float step = 60f / bpm / 4f; // 16분음표
            float barLen = step * 16f;
            float lead = 0.5f;
            sampleRate = SampleRate;
            samples = new float[(int)((lead + bars * barLen + 2f) * SampleRate)];
            var rng = new System.Random(42);
            float[] roots = { 55f, 43.65f, 65.41f, 49f };              // A, F, C, G
            float[][] chords = { new[] { 220f, 261.6f, 329.6f }, new[] { 174.6f, 220f, 261.6f }, new[] { 261.6f, 329.6f, 392f }, new[] { 196f, 246.9f, 293.7f } };

            for (int bar = 0; bar < bars; bar++)
            {
                float barStart = lead + bar * barLen;
                int chord = (bar / 2) % 4;
                bool intro = bar < 1;
                Pad(samples, barStart, barLen, chords[chord], 0.035f);

                for (int s = 0; s < 16; s++)
                {
                    float t = barStart + s * step;
                    if (s % 2 == 0) Hat(samples, t, rng, s % 4 == 0 ? 0.10f : 0.07f);
                    if (intro) continue;

                    bool kick = s == 0 || s == 8 || (bar % 2 == 1 && s == 10) || (bar % 4 == 3 && s == 14);
                    if (kick)
                    {
                        Kick(samples, t);
                        Bass(samples, t, roots[chord], 0.3f);
                    }
                    if (s == 4 || s == 12) Snare(samples, t, rng);
                    if (bar % 4 == 3 && s == 15) Snare(samples, t, rng, 0.6f);
                }
            }
            Kick(samples, lead + bars * barLen);

            float peak = 0f;
            foreach (var v in samples) peak = Mathf.Max(peak, Mathf.Abs(v));
            if (peak > 0f) for (int i = 0; i < samples.Length; i++) samples[i] *= 0.9f / peak;

            var clip = AudioClip.Create("DemoSong", samples.Length, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        static void Kick(float[] buf, float time)
        {
            int start = (int)(time * SampleRate), len = (int)(0.3f * SampleRate);
            for (int i = 0; i < len && start + i < buf.Length; i++)
            {
                float t = i / (float)SampleRate;
                float f = 48f + 80f * MathF.Exp(-t / 0.025f);
                buf[start + i] += 0.9f * MathF.Exp(-t / 0.08f) * MathF.Sin(2f * MathF.PI * f * t);
            }
        }

        static void Snare(float[] buf, float time, System.Random rng, float gain = 1f)
        {
            int start = (int)(time * SampleRate), len = (int)(0.2f * SampleRate);
            float lp = 0f;
            for (int i = 0; i < len && start + i < buf.Length; i++)
            {
                float t = i / (float)SampleRate;
                float noise = (float)(rng.NextDouble() * 2 - 1);
                lp += (noise - lp) * 0.5f;
                buf[start + i] += gain * (0.45f * MathF.Exp(-t / 0.07f) * lp + 0.35f * MathF.Exp(-t / 0.04f) * MathF.Sin(2f * MathF.PI * 190f * t));
            }
        }

        static void Hat(float[] buf, float time, System.Random rng, float gain)
        {
            int start = (int)(time * SampleRate), len = (int)(0.05f * SampleRate);
            float prev = 0f;
            for (int i = 0; i < len && start + i < buf.Length; i++)
            {
                float t = i / (float)SampleRate;
                float noise = (float)(rng.NextDouble() * 2 - 1);
                buf[start + i] += gain * MathF.Exp(-t / 0.012f) * (noise - prev);
                prev = noise;
            }
        }

        static void Bass(float[] buf, float time, float freq, float gain)
        {
            int start = (int)(time * SampleRate), len = (int)(0.35f * SampleRate);
            for (int i = 0; i < len && start + i < buf.Length; i++)
            {
                float t = i / (float)SampleRate;
                float env = MathF.Min(1f, t / 0.005f) * MathF.Exp(-t / 0.18f);
                buf[start + i] += gain * env * MathF.Sin(2f * MathF.PI * freq * 2f * t);
            }
        }

        static void Pad(float[] buf, float time, float length, float[] freqs, float gain)
        {
            int start = (int)(time * SampleRate), len = (int)(length * SampleRate);
            for (int i = 0; i < len && start + i < buf.Length; i++)
            {
                float t = i / (float)SampleRate;
                float env = MathF.Min(1f, t / 0.4f) * MathF.Min(1f, (length - t) / 0.2f);
                float v = 0f;
                foreach (var f in freqs) v += MathF.Sin(2f * MathF.PI * f * t);
                buf[start + i] += gain * env * v;
            }
        }
    }
}
