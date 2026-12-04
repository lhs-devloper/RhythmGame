using System.Collections.Generic;
using UnityEngine;

namespace RhythmGame.Game
{
    /// <summary>
    /// RADIAL 무대: 노트가 위·아래·왼쪽·오른쪽 네 방향에서 가운데로 모여든다.
    /// 가운데를 둘러싼 네 패드에 노트가 겹치는 순간, 노트가 온 방향의 키를 누른다.
    /// 놓친 노트는 흐려지며 가운데로 빨려 들어간다. 가운데 허브는 박자에 맞춰 맥동한다.
    /// </summary>
    public class RadialStage : RhythmStageBase
    {
        [Header("배치 (월드 단위)")]
        public Vector2 center = new Vector2(0f, 0.3f);
        public float padDistance = 1.6f;
        public float spawnDistance = 8f;
        public float speed = 7.5f;
        public float noteSize = 0.95f;

        [Header("소리")]
        public float[] laneFrequencies = { 392f, 523.25f, 659.25f, 783.99f };

        [Header("타격 연출")]
        public float padPop = 0.3f;
        public float popDuration = 0.14f;

        public override Vector3 JudgeAnchor => (Vector3)center;
        public override Vector3 ComboAnchor => new Vector3(-6.2f, 2.4f, 0f);
        public override bool ShowKeyCaps => false; // 아래쪽 레인이 화면 아래까지 쓰인다. 키는 패드의 화살표로 안내

        // 레인 0/1/2/3 = ← ↓ ↑ →
        static readonly Vector2[] Directions = { Vector2.left, Vector2.down, Vector2.up, Vector2.right };

        Vector3 Point(int lane, float distance) => (Vector3)(center + Directions[lane] * distance);
        static float ArrowAngle(int lane) => Mathf.Atan2(Directions[lane].y, Directions[lane].x) * Mathf.Rad2Deg - 90f;

        class NoteView
        {
            public Transform root;
            public SpriteRenderer body, rim, arrow, bar;
        }

        class Pad
        {
            public Transform root;
            public SpriteRenderer ring, fill, arrow, glow;
            public float popTime = 99f;
        }

        readonly Dictionary<RhythmGameController.NoteState, NoteView> active = new Dictionary<RhythmGameController.NoteState, NoteView>();
        readonly Stack<NoteView> pool = new Stack<NoteView>();
        readonly List<RhythmGameController.NoteState> toRemove = new List<RhythmGameController.NoteState>();
        readonly Pad[] pads = new Pad[4];
        Transform hub;
        SpriteRenderer hubRing;
        AudioClip[] popClips;
        SpriteRenderer mashRing, mashFill;
        float mashHitAge = 99f;

        protected override void Build()
        {
            popClips = new AudioClip[4];
            for (int i = 0; i < 4; i++) popClips[i] = ProceduralAssets.MakePop(laneFrequencies[Mathf.Min(i, laneFrequencies.Length - 1)], false);

            // 가운데 허브
            hub = new GameObject("Hub").transform;
            hub.SetParent(transform, false);
            hub.localPosition = center;
            Sprite("HubFill", hub, ProceduralAssets.Circle, Palette.Portal, -5, 1.5f);
            hubRing = Sprite("HubRing", hub, ProceduralAssets.Ring, Palette.TrackEdge, -4, 1.6f);

            // 연타: 바깥에서 허브로 조여 오는 노란 고리. 허브에 닿으면 끝날 때까지 아무 방향키나 연타
            mashFill = Sprite("MashFill", transform, ProceduralAssets.Circle, Palette.Perfect, 60, 1.5f);
            mashFill.transform.localPosition = center;
            mashRing = Sprite("MashRing", transform, ProceduralAssets.ThinRing, Palette.Perfect, 61, 1f);
            mashRing.transform.localPosition = center;
            mashFill.gameObject.SetActive(false);
            mashRing.gameObject.SetActive(false);

            for (int lane = 0; lane < 4; lane++)
            {
                var color = game.LaneColor(lane);
                var dir = Directions[lane];

                // 노트가 지나오는 길
                float len = spawnDistance - padDistance + 1f;
                var lanePos = Point(lane, padDistance + len / 2f);
                bool horizontal = Mathf.Abs(dir.x) > 0f;
                Quad("Path" + lane, lanePos, horizontal ? new Vector2(len, 1.15f) : new Vector2(1.15f, len), Palette.WithAlpha(Palette.Track, 0.9f), -10);
                Quad("PathLine" + lane, lanePos, horizontal ? new Vector2(len, 0.04f) : new Vector2(0.04f, len), Palette.WithAlpha(color, 0.18f), -9);

                // 패드: 링 + 바깥을 가리키는 화살표
                var pad = new Pad { root = new GameObject("Pad" + lane).transform };
                pad.root.SetParent(transform, false);
                pad.root.localPosition = Point(lane, padDistance);
                pad.fill = Sprite("Fill", pad.root, ProceduralAssets.Circle, Palette.WithAlpha(Palette.Shadow, 0.7f), 40, noteSize * 1.15f);
                pad.ring = Sprite("Ring", pad.root, ProceduralAssets.Ring, color, 41, noteSize * 1.4f);
                pad.arrow = Sprite("Arrow", pad.root, ProceduralAssets.Triangle, Palette.WithAlpha(color, 0.55f), 42, noteSize * 0.5f);
                pad.arrow.transform.localRotation = Quaternion.Euler(0f, 0f, ArrowAngle(lane));
                pad.glow = Sprite("Glow", pad.root, ProceduralAssets.Circle, Palette.WithAlpha(color, 0f), 9999, noteSize * 1.4f);
                pads[lane] = pad;
            }
        }

        protected override void Update()
        {
            base.Update();
            float now = game.SongTime;
            float ahead = (spawnDistance - padDistance) / speed;

            var notes = game.Notes;
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                if (n.time - now > ahead) break;
                if (n.kind == NoteKind.Mash) continue;

                bool hold = n.kind == NoteKind.Hold;
                float d = n.holding ? padDistance : padDistance + (n.time - now) * speed;
                float tailD = hold ? Mathf.Min(padDistance + (n.endTime - now) * speed, spawnDistance + 1f) : d;
                bool visible = !n.Cleared && Mathf.Max(d, tailD) > 0.35f;
                if (!visible)
                {
                    if (active.ContainsKey(n)) toRemove.Add(n);
                    continue;
                }
                if (!active.TryGetValue(n, out var view))
                {
                    view = Rent(n.lane, hold);
                    active.Add(n, view);
                }
                float headD = Mathf.Max(d, 0.35f);
                view.root.localPosition = Point(n.lane, headD);
                // 놓친 노트는 가운데로 빨려 들어가며 작아지고 흐려진다
                float sink = d < padDistance ? Mathf.Clamp01(d / padDistance) : 1f;
                view.root.localScale = Vector3.one * Mathf.Lerp(0.4f, 1f, sink);
                float alpha = n.Failed ? 0.4f * Mathf.Max(sink, hold ? 0.5f : 0f) : 1f;
                var color = game.LaneColor(n.lane);
                view.body.color = Palette.WithAlpha(n.holding ? Color.Lerp(color, Palette.Target, 0.35f + 0.15f * Mathf.Sin(Time.time * 30f)) : color, alpha);
                view.rim.color = Palette.WithAlpha(Palette.NoteRim, alpha);
                view.arrow.color = Palette.WithAlpha(Palette.Background, 0.75f * alpha);
                int order = 100 + 4 * (notes.Count - i);
                view.rim.sortingOrder = order + 1;
                view.body.sortingOrder = order + 2;
                view.arrow.sortingOrder = order + 3;
                if (hold)
                {
                    float len = Mathf.Max(0f, tailD - headD);
                    bool horizontal = Directions[n.lane].x != 0f;
                    view.bar.transform.localPosition = Point(n.lane, headD + len / 2f);
                    view.bar.transform.localScale = horizontal ? new Vector3(len, noteSize * 0.45f, 1f) : new Vector3(noteSize * 0.45f, len, 1f);
                    view.bar.color = Palette.WithAlpha(color, (n.holding ? 0.8f : 0.5f) * alpha);
                    view.bar.sortingOrder = order;
                }
            }
            foreach (var n in toRemove) Return(n);
            toRemove.Clear();

            UpdateMash(now, ahead);
            UpdatePads(now);
        }

        void UpdateMash(float now, float ahead)
        {
            var m = CurrentMash(now, 1f);
            mashRing.gameObject.SetActive(m != null);
            mashFill.gameObject.SetActive(m != null && now >= m.time - game.goodWindow);
            if (m == null) return;
            mashHitAge += Time.deltaTime;
            // 1초 동안 허브 바깥 3칸 거리에서 조여 온다 (화면을 덮지 않게)
            float radius = 0.85f + 3f * Mathf.Clamp01((m.time - now) / 1f);
            float kick = 0.15f * (1f - Ease.OutCubic(mashHitAge / 0.1f));
            mashRing.transform.localScale = Vector3.one * (2f * radius + kick);
            mashRing.transform.localPosition = (Vector3)center + Vector3.right * MashShake(mashHitAge);
            float fill = Mathf.Clamp01(m.hits / (float)m.required);
            mashFill.transform.localScale = Vector3.one * (1.5f * Mathf.Lerp(0.3f, 1f, fill) + kick);
            mashFill.color = Palette.WithAlpha(Palette.Perfect, 0.35f + 0.5f * fill);
        }

        protected override void OnMashHit(RhythmGameController.NoteState note)
        {
            mashHitAge = 0f;
            Burst(center, Palette.Perfect, 3, false);
        }

        void UpdatePads(float now)
        {
            // 허브는 박자에 맞춰 맥동 (대기 중에는 은은히 숨쉰다)
            float beatPhase = game.BeatInterval > 0f ? Mathf.Repeat((now - game.FirstBeatTime) / game.BeatInterval, 1f) : 0f;
            float pulse = game.State == RunState.Playing && now >= 0f
                ? 1f - Ease.OutCubic(Mathf.Clamp01(beatPhase / 0.6f))
                : 0.5f + 0.5f * Mathf.Cos(Time.time * Mathf.PI * 2f * 0.8f);
            hub.localScale = Vector3.one * (1f + 0.08f * pulse);
            hubRing.color = Color.Lerp(Palette.TrackEdge, Palette.Target, 0.5f * pulse);

            for (int lane = 0; lane < 4; lane++)
            {
                var pad = pads[lane];
                var color = game.LaneColor(lane);
                pad.popTime += Time.deltaTime;
                float pop = 1f - Ease.OutCubic(pad.popTime / popDuration);
                pad.root.localScale = Vector3.one * (1f + padPop * pop);
                pad.glow.color = Palette.WithAlpha(color, 0.6f * (1f - Ease.OutCubic(pad.popTime / 0.25f)));
                pad.fill.color = Color.Lerp(Palette.WithAlpha(Palette.Shadow, 0.7f), Palette.WithAlpha(color, 0.5f), pop);
            }
        }

        protected override void OnPressed(int lane)
        {
            pads[lane].popTime = 0f;
            sfx.PlayOneShot(popClips[lane], 0.5f);
        }

        protected override void OnJudged(RhythmGameController.NoteState note, Judgement j, float error)
        {
            if (note.Cleared && active.ContainsKey(note)) Return(note);
            if (j == Judgement.Miss) return;
            if (note.kind == NoteKind.Mash) Burst(center, Palette.Perfect, burstCount * 2, true);
            else Burst(Point(note.lane, padDistance), game.LaneColor(note.lane), j == Judgement.Perfect ? burstCount : burstCount / 2, j == Judgement.Perfect);
        }

        protected override void OnRunReset()
        {
            foreach (var v in active.Values) Park(v);
            active.Clear();
            mashHitAge = 99f;
        }

        NoteView Rent(int lane, bool hold)
        {
            NoteView v;
            if (pool.Count > 0) v = pool.Pop();
            else
            {
                v = new NoteView { root = new GameObject("Note").transform };
                v.root.SetParent(transform, false);
                v.rim = Sprite("Rim", v.root, ProceduralAssets.Circle, Palette.NoteRim, 100, noteSize * 1.12f);
                v.body = Sprite("Body", v.root, ProceduralAssets.Circle, Palette.BeatNote, 101, noteSize);
                v.arrow = Sprite("Arrow", v.root, ProceduralAssets.Triangle, Palette.Background, 102, noteSize * 0.45f);
                v.bar = Sprite("HoldBar", transform, ProceduralAssets.Square, Color.white, 99, 1f);
            }
            v.bar.gameObject.SetActive(hold);
            v.arrow.transform.localRotation = Quaternion.Euler(0f, 0f, ArrowAngle(lane));
            v.root.gameObject.SetActive(true);
            return v;
        }

        void Return(RhythmGameController.NoteState n)
        {
            var v = active[n];
            active.Remove(n);
            Park(v);
        }

        void Park(NoteView v)
        {
            v.root.gameObject.SetActive(false);
            v.bar.gameObject.SetActive(false);
            pool.Push(v);
        }
    }
}
