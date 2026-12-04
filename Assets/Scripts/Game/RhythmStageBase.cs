using System.Collections.Generic;
using UnityEngine;

namespace RhythmGame.Game
{
    /// <summary>모드별 무대의 공통 기반: 컨트롤러 이벤트 구독, 타격 입자, 효과음, 스프라이트 헬퍼.</summary>
    public abstract class RhythmStageBase : MonoBehaviour
    {
        public RhythmGameController game;

        [Header("타격 입자")]
        public int burstCount = 10;

        /// <summary>판정 문구를 띄울 월드 위치.</summary>
        public abstract Vector3 JudgeAnchor { get; }
        /// <summary>콤보 숫자를 띄울 월드 위치.</summary>
        public abstract Vector3 ComboAnchor { get; }
        /// <summary>false면 HUD가 화면 아래 키캡을 그리지 않는다 (무대가 아래쪽까지 쓰는 경우).</summary>
        public virtual bool ShowKeyCaps => true;

        class Particle
        {
            public SpriteRenderer sr;
            public Vector2 velocity;
            public float age, life;
        }

        readonly List<Particle> particles = new List<Particle>();
        readonly Stack<SpriteRenderer> particlePool = new Stack<SpriteRenderer>();
        protected AudioSource sfx;

        protected virtual void Start()
        {
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false;

            var cam = Camera.main;
            if (cam != null)
            {
                cam.backgroundColor = Palette.Background;
                cam.clearFlags = CameraClearFlags.SolidColor;
            }

            Build();
            game.Judged += OnJudged;
            game.Pressed += OnPressed;
            game.MashHit += OnMashHit;
            game.RunReset += OnRunReset;
        }

        protected virtual void OnDestroy()
        {
            if (game == null) return;
            game.Judged -= OnJudged;
            game.Pressed -= OnPressed;
            game.MashHit -= OnMashHit;
            game.RunReset -= OnRunReset;
        }

        protected virtual void Update() => UpdateParticles();

        protected abstract void Build();
        protected abstract void OnPressed(int lane);
        protected abstract void OnJudged(RhythmGameController.NoteState note, Judgement j, float error);
        protected abstract void OnRunReset();
        protected virtual void OnMashHit(RhythmGameController.NoteState note) { }

        /// <summary>화면에 보일 다음 연타 노트 (없으면 null). 연타는 몇 마디에 하나라 한 번에 하나만 그린다.</summary>
        protected RhythmGameController.NoteState CurrentMash(float now, float ahead)
        {
            foreach (var n in game.Notes)
            {
                if (n.kind != NoteKind.Mash || n.judged) continue;
                return n.time - now <= ahead ? n : null;
            }
            return null;
        }

        /// <summary>연타 중 흔들림 (마지막 타격 직후 크게).</summary>
        protected float MashShake(float sinceHit) => sinceHit < 0.12f ? Mathf.Sin(sinceHit * 120f) * 0.08f * (1f - sinceHit / 0.12f) : 0f;

        // ------------------------------------------------------------ 입자

        protected void Burst(Vector3 pos, Color color, int count, bool perfect)
        {
            for (int i = 0; i < count; i++)
            {
                var sr = particlePool.Count > 0 ? particlePool.Pop() : Sprite("Spark", transform, ProceduralAssets.Square, color, 10000, 1f);
                sr.gameObject.SetActive(true);
                float ang = (i + Random.value * 0.6f) / count * Mathf.PI * 2f;
                float speed = Random.Range(4f, perfect ? 9f : 6f);
                sr.color = i % 3 == 0 && perfect ? Palette.Perfect : color;
                sr.transform.localPosition = pos;
                sr.transform.localScale = Vector3.one * Random.Range(0.12f, 0.22f);
                sr.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 90f));
                particles.Add(new Particle { sr = sr, velocity = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * speed, life = Random.Range(0.25f, 0.4f) });
            }
        }

        void UpdateParticles()
        {
            float dt = Time.deltaTime;
            for (int i = particles.Count - 1; i >= 0; i--)
            {
                var p = particles[i];
                p.age += dt;
                float k = p.age / p.life;
                if (k >= 1f)
                {
                    p.sr.gameObject.SetActive(false);
                    particlePool.Push(p.sr);
                    particles.RemoveAt(i);
                    continue;
                }
                p.velocity *= 1f - 6f * dt;
                p.sr.transform.localPosition += (Vector3)(p.velocity * dt);
                p.sr.color = Palette.WithAlpha(p.sr.color, 1f - k);
            }
        }

        // ------------------------------------------------------------ 헬퍼

        protected SpriteRenderer Quad(string name, Vector3 pos, Vector2 size, Color color, int order)
        {
            var sr = Sprite(name, transform, ProceduralAssets.Square, color, order, 1f);
            sr.transform.localPosition = pos;
            sr.transform.localScale = new Vector3(size.x, size.y, 1f);
            return sr;
        }

        protected static SpriteRenderer Sprite(string name, Transform parent, Sprite sprite, Color color, int order, float scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localScale = Vector3.one * scale;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = color;
            sr.sortingOrder = order;
            return sr;
        }
    }
}
