using System.Collections.Generic;
using UnityEngine;

namespace RhythmGame.Game
{
    /// <summary>
    /// DROP 무대: 세로 레인(3 또는 4개) 위에서 노트가 떨어진다.
    /// 노트가 아래 판정선에 닿는 순간 그 레인의 키를 누른다. 놓친 노트는 흐려지며 판정선 아래로 빠져나간다.
    /// </summary>
    public class DropStage : RhythmStageBase
    {
        [Header("배치 (월드 단위)")]
        public float laneWidth = 1.7f;
        public float hitY = -2.0f;
        public float spawnY = 5.6f;
        public float scrollSpeed = 8f;
        public float noteHeight = 0.38f;
        [Tooltip("놓친 노트가 판정선 아래로 사라지기까지의 거리")]
        public float missFall = 1.1f;

        [Header("소리")]
        public float[] laneFrequencies = { 392f, 523.25f, 659.25f, 783.99f }; // G4, C5, E5, G5

        [Header("타격 연출")]
        public float beamDuration = 0.18f;
        public float popDuration = 0.14f;

        public override Vector3 JudgeAnchor => new Vector3(0f, hitY + 2.2f, 0f);
        public override Vector3 ComboAnchor => new Vector3(-0.5f * Count * laneWidth - 2.6f, 0.8f, 0f);

        int Count => game.LaneCount;
        public float LaneX(int lane) => (lane - (Count - 1) / 2f) * laneWidth;
        float Bottom => hitY - 3.5f;

        class NoteView
        {
            public Transform root;
            public SpriteRenderer body, rim, shine, bar;
        }

        class LaneFx
        {
            public SpriteRenderer receptor, receptorFill, beam;
            public float pressTime = 99f;
        }

        readonly Dictionary<RhythmGameController.NoteState, NoteView> active = new Dictionary<RhythmGameController.NoteState, NoteView>();
        readonly Stack<NoteView> pool = new Stack<NoteView>();
        readonly List<RhythmGameController.NoteState> toRemove = new List<RhythmGameController.NoteState>();
        readonly List<SpriteRenderer> barLines = new List<SpriteRenderer>();
        LaneFx[] lanes;
        AudioClip[] popClips;
        Transform mashRoot;
        SpriteRenderer mashBody, mashBar;
        float mashHitAge = 99f;

        protected override void Build()
        {
            lanes = new LaneFx[Count];
            popClips = new AudioClip[Count];
            for (int i = 0; i < Count; i++) popClips[i] = ProceduralAssets.MakePop(i < laneFrequencies.Length ? laneFrequencies[i] : 392f * Mathf.Pow(2f, i / 3f), false);

            float total = laneWidth * Count;
            float height = spawnY - Bottom + 2f;
            float midY = (spawnY + 2f + Bottom) / 2f;

            // 레인 판: 테두리 + 바탕
            Quad("TrackEdge", new Vector3(0f, midY, 0f), new Vector2(total + 0.2f, height), Palette.TrackEdge, -10);
            Quad("Track", new Vector3(0f, midY, 0f), new Vector2(total, height), Palette.Track, -9);

            for (int lane = 0; lane < Count; lane++)
            {
                var color = game.LaneColor(lane);
                float x = LaneX(lane);
                var fx = new LaneFx();

                if (lane > 0)
                    Quad("Divider" + lane, new Vector3(x - laneWidth / 2f, midY, 0f), new Vector2(0.04f, height), Palette.TrackEdge, -7);

                // 누를 때 레인을 따라 올라가는 빛줄기
                fx.beam = Quad("Beam" + lane, new Vector3(x, hitY + 1.6f, 0f), new Vector2(laneWidth, 3.2f), Palette.WithAlpha(color, 0f), -6);

                // 판정선 위 레인별 받침 (키를 누르면 채워진다)
                fx.receptorFill = Quad("ReceptorFill" + lane, new Vector3(x, hitY, 0f), new Vector2(laneWidth * 0.86f, noteHeight), Palette.WithAlpha(Palette.Shadow, 0.6f), 50);
                fx.receptor = Quad("Receptor" + lane, new Vector3(x, hitY, 0f), new Vector2(laneWidth * 0.92f, noteHeight + 0.12f), Palette.WithAlpha(color, 0.9f), 49);
                lanes[lane] = fx;
            }

            // 판정선
            Quad("HitLine", new Vector3(0f, hitY, 0f), new Vector2(total + 0.2f, 0.06f), Palette.Target, 48);

            // 연타: 모든 레인을 덮는 노란 판 (아무 키나 연타)
            mashBar = Quad("MashBar", Vector3.zero, Vector2.one, Palette.WithAlpha(Palette.Perfect, 0.25f), 90);
            mashRoot = new GameObject("Mash").transform;
            mashRoot.SetParent(transform, false);
            var mr = Sprite("Rim", mashRoot, ProceduralAssets.Square, Palette.NoteRim, 110, 1f);
            mr.transform.localScale = new Vector3(total + 0.1f, noteHeight * 1.6f + 0.1f, 1f);
            mashBody = Sprite("Body", mashRoot, ProceduralAssets.Square, Palette.Perfect, 111, 1f);
            mashBody.transform.localScale = new Vector3(total, noteHeight * 1.6f, 1f);
            mashRoot.gameObject.SetActive(false);
            mashBar.gameObject.SetActive(false);

            for (int i = 0; i < 12; i++)
            {
                var line = Quad("BarLine", Vector3.zero, new Vector2(total, 0.04f), Palette.TrackEdge, -8);
                line.gameObject.SetActive(false);
                barLines.Add(line);
            }
        }

        protected override void Update()
        {
            base.Update();
            float now = game.SongTime;
            float ahead = (spawnY - hitY) / scrollSpeed;

            var notes = game.Notes;
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                if (n.time - now > ahead) break;
                if (n.kind == NoteKind.Mash) continue;

                bool hold = n.kind == NoteKind.Hold;
                float y = n.holding ? hitY : hitY + (n.time - now) * scrollSpeed;
                float tailY = hold ? Mathf.Min(hitY + (n.endTime - now) * scrollSpeed, spawnY + 2f) : y;
                bool visible = !n.Cleared && tailY > hitY - missFall;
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
                float x = LaneX(n.lane);
                view.root.localPosition = new Vector3(x, y, 0f);
                // 놓친 노트는 판정선 아래로 빠지며 사라진다 (키 안내를 가리지 않게)
                float alpha = n.Failed ? 0.35f * Mathf.Clamp01((tailY - (hitY - missFall)) / missFall) : 1f;
                var color = game.LaneColor(n.lane);
                view.body.color = Palette.WithAlpha(n.holding ? Color.Lerp(color, Palette.Target, 0.35f + 0.15f * Mathf.Sin(Time.time * 30f)) : color, alpha);
                view.rim.color = Palette.WithAlpha(Palette.NoteRim, alpha);
                view.shine.color = Palette.WithAlpha(Palette.Target, 0.45f * alpha);
                if (hold)
                {
                    float len = Mathf.Max(0f, tailY - y);
                    view.bar.transform.localPosition = new Vector3(x, y + len / 2f, 0f);
                    view.bar.transform.localScale = new Vector3(laneWidth * 0.5f, len, 1f);
                    view.bar.color = Palette.WithAlpha(color, (n.holding ? 0.8f : 0.5f) * alpha);
                }
            }
            foreach (var n in toRemove) Return(n);
            toRemove.Clear();

            UpdateMash(now, ahead);
            UpdateBarLines(now);
            UpdateLanes();
        }

        void UpdateMash(float now, float ahead)
        {
            var m = CurrentMash(now, ahead);
            mashRoot.gameObject.SetActive(m != null);
            mashBar.gameObject.SetActive(m != null);
            if (m == null) return;
            mashHitAge += Time.deltaTime;
            float y = Mathf.Max(hitY, hitY + (m.time - now) * scrollSpeed);
            float tailY = hitY + (m.endTime - now) * scrollSpeed;
            mashRoot.localPosition = new Vector3(MashShake(mashHitAge), y, 0f);
            mashRoot.localScale = new Vector3(1f, 1f + 0.25f * (1f - Ease.OutCubic(mashHitAge / 0.1f)), 1f);
            mashBody.color = Color.Lerp(Palette.Perfect, Palette.Target, 0.5f * Mathf.Clamp01(m.hits / (float)m.required));
            float len = Mathf.Max(0f, tailY - y);
            mashBar.transform.localPosition = new Vector3(0f, y + len / 2f, 0f);
            mashBar.transform.localScale = new Vector3(laneWidth * Count, len, 1f);
        }

        protected override void OnMashHit(RhythmGameController.NoteState note)
        {
            mashHitAge = 0f;
            Burst(new Vector3(0f, hitY, 0f), Palette.Perfect, 3, false);
        }

        void UpdateBarLines(float now)
        {
            float bar = game.Bpm > 0f ? 240f / game.Bpm : 0f;
            int used = 0;
            if (bar > 0f && game.State != RunState.Failed)
            {
                float behind = (hitY - Bottom) / scrollSpeed;
                int k = Mathf.CeilToInt((now - behind - game.FirstBeatTime) / bar);
                for (; used < barLines.Count; k++)
                {
                    float t = game.FirstBeatTime + k * bar;
                    float y = hitY + (t - now) * scrollSpeed;
                    if (y > spawnY || t > game.SongLength) break;
                    barLines[used].transform.localPosition = new Vector3(0f, y, 0f);
                    barLines[used].gameObject.SetActive(true);
                    used++;
                }
            }
            for (int i = used; i < barLines.Count; i++) barLines[i].gameObject.SetActive(false);
        }

        void UpdateLanes()
        {
            float breathe = 0.5f + 0.5f * Mathf.Cos(Time.time * Mathf.PI * 2f * 0.8f);
            for (int lane = 0; lane < Count; lane++)
            {
                var fx = lanes[lane];
                var color = game.LaneColor(lane);
                fx.pressTime += Time.deltaTime;
                float beam = 1f - Ease.OutCubic(fx.pressTime / beamDuration);
                fx.beam.color = Palette.WithAlpha(color, 0.28f * beam);
                fx.receptorFill.color = Color.Lerp(Palette.WithAlpha(Palette.Shadow, 0.6f), Palette.WithAlpha(color, 0.7f), 1f - Ease.OutCubic(fx.pressTime / popDuration));
                fx.receptor.color = Palette.WithAlpha(color, game.State == RunState.Playing ? 0.9f : 0.5f + 0.4f * breathe);
            }
        }

        protected override void OnPressed(int lane)
        {
            lanes[lane].pressTime = 0f;
            sfx.PlayOneShot(popClips[lane], 0.5f);
        }

        protected override void OnJudged(RhythmGameController.NoteState note, Judgement j, float error)
        {
            if (note.Cleared && active.ContainsKey(note)) Return(note);
            if (j == Judgement.Miss) return;
            if (note.kind == NoteKind.Mash) Burst(new Vector3(0f, hitY, 0f), Palette.Perfect, burstCount * 2, true);
            else Burst(new Vector3(LaneX(note.lane), hitY, 0f), game.LaneColor(note.lane), j == Judgement.Perfect ? burstCount : burstCount / 2, j == Judgement.Perfect);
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
                float w = laneWidth * 0.86f;
                v = new NoteView { root = new GameObject("Note").transform };
                v.root.SetParent(transform, false);
                v.rim = Sprite("Rim", v.root, ProceduralAssets.Square, Palette.NoteRim, 99, 1f);
                v.rim.transform.localScale = new Vector3(w + 0.1f, noteHeight + 0.1f, 1f);
                v.body = Sprite("Body", v.root, ProceduralAssets.Square, Palette.BeatNote, 100, 1f);
                v.body.transform.localScale = new Vector3(w, noteHeight, 1f);
                v.shine = Sprite("Shine", v.root, ProceduralAssets.Square, Palette.Target, 101, 1f);
                v.shine.transform.localScale = new Vector3(w * 0.8f, noteHeight * 0.18f, 1f);
                v.shine.transform.localPosition = new Vector3(0f, noteHeight * 0.22f, 0f);
                v.bar = Sprite("HoldBar", transform, ProceduralAssets.Square, Color.white, 95, 1f);
            }
            v.root.gameObject.SetActive(true);
            v.bar.gameObject.SetActive(hold);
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
