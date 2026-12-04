using System.Collections.Generic;
using UnityEngine;

namespace RhythmGame.Game
{
    /// <summary>
    /// PULSE LINE 무대: 한 줄 트랙·타깃·노트·마디선. 상태는 컨트롤러에서 읽기만 한다.
    /// 롱노트는 노트 뒤로 막대가 이어지고, 누르고 있는 동안 머리가 타깃에 붙어 막대가 줄어든다.
    /// 연타는 큰 노란 노트 — 타깃에 닿으면 끝날 때까지 붙어 있고, 칠 때마다 흔들린다.
    /// </summary>
    public class RhythmStage : RhythmStageBase
    {
        [Header("배치 (월드 단위)")]
        public float laneY = 1.2f;
        public float hitX = -6f;
        public float spawnX = 10f;
        public float scrollSpeed = 7f;
        public float noteSize = 1.1f;

        [Header("타격 연출")]
        public float targetPop = 0.22f;
        public float popDuration = 0.14f;

        public Vector3 TargetPosition => new Vector3(hitX, laneY, 0f);
        public override Vector3 JudgeAnchor => TargetPosition + new Vector3(0f, 1.5f, 0f);
        public override Vector3 ComboAnchor => TargetPosition + new Vector3(0f, -1.7f, 0f);

        class NoteView
        {
            public Transform root;
            public SpriteRenderer body, rim, bar, cap;
        }

        readonly Dictionary<RhythmGameController.NoteState, NoteView> active = new Dictionary<RhythmGameController.NoteState, NoteView>();
        readonly Stack<NoteView> notePool = new Stack<NoteView>();
        readonly List<SpriteRenderer> barLines = new List<SpriteRenderer>();
        readonly List<RhythmGameController.NoteState> toRemove = new List<RhythmGameController.NoteState>();

        Transform target;
        SpriteRenderer targetRing, targetFill, targetGlow;
        float popTime = 99f;
        Color popColor;
        AudioClip hitLow, hitHigh;

        Transform mashRoot;
        SpriteRenderer mashBody, mashBar;
        float mashHitAge = 99f;

        float X(float t, float now) => hitX + (t - now) * scrollSpeed;

        protected override void Build()
        {
            hitLow = ProceduralAssets.MakeHitSound(true);
            hitHigh = ProceduralAssets.MakeHitSound(false);

            // 트랙
            Quad("TrackEdge", new Vector3(0f, laneY, 0f), new Vector2(40f, 1.9f), Palette.TrackEdge, -10);
            Quad("Track", new Vector3(0f, laneY, 0f), new Vector2(40f, 1.7f), Palette.Track, -9);

            // 타깃
            target = new GameObject("Target").transform;
            target.SetParent(transform, false);
            target.localPosition = TargetPosition;
            targetFill = Sprite("Fill", target, ProceduralAssets.Circle, Palette.WithAlpha(Palette.Shadow, 0.6f), -5, noteSize * 1.05f);
            targetRing = Sprite("Ring", target, ProceduralAssets.Ring, Palette.Target, -4, noteSize * 1.25f);
            targetGlow = Sprite("Glow", target, ProceduralAssets.Circle, Palette.WithAlpha(Palette.Target, 0f), 9999, noteSize * 1.25f);

            for (int i = 0; i < 16; i++)
            {
                var line = Quad("BarLine", Vector3.zero, new Vector2(0.06f, 1.7f), Palette.TrackEdge, -8);
                line.gameObject.SetActive(false);
                barLines.Add(line);
            }

            // 연타 노트 (한 번에 하나)
            mashBar = Quad("MashBar", Vector3.zero, Vector2.one, Palette.WithAlpha(Palette.Perfect, 0.35f), 5000);
            mashRoot = new GameObject("Mash").transform;
            mashRoot.SetParent(transform, false);
            Sprite("Rim", mashRoot, ProceduralAssets.Circle, Palette.NoteRim, 5001, noteSize * 1.5f);
            mashBody = Sprite("Body", mashRoot, ProceduralAssets.Circle, Palette.Perfect, 5002, noteSize * 1.36f);
            Sprite("Core", mashRoot, ProceduralAssets.Ring, Palette.WithAlpha(Palette.Background, 0.6f), 5003, noteSize * 0.8f);
            mashRoot.gameObject.SetActive(false);
            mashBar.gameObject.SetActive(false);
        }

        protected override void Update()
        {
            base.Update();
            float now = game.SongTime;
            float ahead = (spawnX - hitX) / scrollSpeed;

            // 노트 생성·이동
            var notes = game.Notes;
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                if (n.time - now > ahead) break;
                if (n.kind == NoteKind.Mash) continue;

                bool hold = n.kind == NoteKind.Hold;
                float x = n.holding ? hitX : X(n.time, now);
                float tailX = hold ? Mathf.Min(X(n.endTime, now), spawnX + 2f) : x;
                bool visible = !n.Cleared && tailX > -11f;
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
                view.root.localPosition = new Vector3(x, laneY, 0f);

                // 놓친 노트는 흐려지며 지나간다. 먼저 올 노트가 앞에 그려지도록 정렬
                float alpha = n.Failed ? 0.35f : 1f;
                var color = game.LaneColor(n.lane);
                view.body.color = Palette.WithAlpha(n.holding ? Color.Lerp(color, Palette.Target, 0.35f + 0.15f * Mathf.Sin(Time.time * 30f)) : color, alpha);
                view.rim.color = Palette.WithAlpha(Palette.NoteRim, alpha);
                int order = 1 + 4 * (notes.Count - i);
                view.body.sortingOrder = order + 2;
                view.rim.sortingOrder = order + 1;
                if (hold)
                {
                    float len = Mathf.Max(0f, tailX - x);
                    view.bar.transform.localPosition = new Vector3(x + len / 2f, laneY, 0f);
                    view.bar.transform.localScale = new Vector3(len, noteSize * 0.42f, 1f);
                    view.bar.color = Palette.WithAlpha(color, (n.holding ? 0.85f : 0.55f) * alpha);
                    view.bar.sortingOrder = order;
                    view.cap.transform.localPosition = new Vector3(tailX, laneY, 0f);
                    view.cap.color = Palette.WithAlpha(color, alpha);
                    view.cap.sortingOrder = order;
                }
            }
            foreach (var n in toRemove) Return(n);
            toRemove.Clear();

            UpdateMash(now, ahead);
            UpdateBarLines(now);
            UpdateTarget();
        }

        void UpdateMash(float now, float ahead)
        {
            var m = CurrentMash(now, ahead);
            mashRoot.gameObject.SetActive(m != null);
            mashBar.gameObject.SetActive(m != null);
            if (m == null) return;
            mashHitAge += Time.deltaTime;
            float x = Mathf.Max(hitX, X(m.time, now));
            float tailX = X(m.endTime, now);
            mashRoot.localPosition = new Vector3(x + MashShake(mashHitAge), laneY, 0f);
            mashRoot.localScale = Vector3.one * (1f + 0.15f * (1f - Ease.OutCubic(mashHitAge / 0.1f)));
            float fill = Mathf.Clamp01(m.hits / (float)m.required);
            mashBody.color = Color.Lerp(Palette.Perfect, Palette.Target, 0.5f * fill);
            float len = Mathf.Max(0f, tailX - x);
            mashBar.transform.localPosition = new Vector3(x + len / 2f, laneY, 0f);
            mashBar.transform.localScale = new Vector3(len, noteSize * 1.1f, 1f);
        }

        void UpdateBarLines(float now)
        {
            float bar = game.Bpm > 0f ? 240f / game.Bpm : 0f;
            int used = 0;
            if (bar > 0f && game.State != RunState.Failed)
            {
                float behind = (hitX + 11f) / scrollSpeed;
                int k = Mathf.CeilToInt((now - behind - game.FirstBeatTime) / bar);
                for (; used < barLines.Count; k++)
                {
                    float t = game.FirstBeatTime + k * bar;
                    float x = X(t, now);
                    if (x > spawnX || t > game.SongLength) break;
                    barLines[used].transform.localPosition = new Vector3(x, laneY, 0f);
                    barLines[used].gameObject.SetActive(true);
                    used++;
                }
            }
            for (int i = used; i < barLines.Count; i++) barLines[i].gameObject.SetActive(false);
        }

        void UpdateTarget()
        {
            popTime += Time.deltaTime;
            float s = 1f + targetPop * (1f - Ease.OutCubic(popTime / popDuration));
            target.localScale = Vector3.one * s;
            targetGlow.color = Palette.WithAlpha(popColor, 0.55f * (1f - Ease.OutCubic(popTime / 0.25f)));

            // 대기 중에는 링이 은은히 숨쉰다
            float breathe = 0.5f + 0.5f * Mathf.Cos(Time.time * Mathf.PI * 2f * 0.8f);
            targetRing.color = Palette.WithAlpha(Palette.Target, game.State == RunState.Playing ? 1f : 0.6f + 0.4f * breathe);
        }

        protected override void OnPressed(int lane)
        {
            popTime = 0f;
            popColor = game.LaneColor(lane);
            sfx.PlayOneShot(lane == 0 ? hitLow : hitHigh, 0.6f);
            targetFill.color = Palette.WithAlpha(popColor, 0.35f);
            CancelInvoke(nameof(ResetFill));
            Invoke(nameof(ResetFill), 0.08f);
        }

        void ResetFill() => targetFill.color = Palette.WithAlpha(Palette.Shadow, 0.6f);

        protected override void OnMashHit(RhythmGameController.NoteState note)
        {
            mashHitAge = 0f;
            Burst(TargetPosition, Palette.Perfect, 3, false);
        }

        protected override void OnJudged(RhythmGameController.NoteState note, Judgement j, float error)
        {
            if (note.Cleared && active.ContainsKey(note)) Return(note);
            if (j == Judgement.Miss) return;
            var color = note.kind == NoteKind.Mash ? Palette.Perfect : game.LaneColor(note.lane);
            Burst(TargetPosition, color, j == Judgement.Perfect ? burstCount : burstCount / 2, j == Judgement.Perfect);
        }

        // ------------------------------------------------------------ 노트 풀

        NoteView Rent(int lane, bool hold)
        {
            NoteView v;
            if (notePool.Count > 0) v = notePool.Pop();
            else
            {
                v = new NoteView { root = new GameObject("Note").transform };
                v.root.SetParent(transform, false);
                v.rim = Sprite("Rim", v.root, ProceduralAssets.Circle, Palette.NoteRim, 1, noteSize * 1.12f);
                v.body = Sprite("Body", v.root, ProceduralAssets.Circle, Palette.BeatNote, 2, noteSize * 0.92f);
                v.bar = Sprite("HoldBar", transform, ProceduralAssets.Square, Color.white, 0, 1f);
                v.cap = Sprite("HoldCap", transform, ProceduralAssets.Circle, Color.white, 0, noteSize * 0.5f);
            }
            v.body.color = game.LaneColor(lane);
            v.rim.color = Palette.NoteRim;
            // 시안 노트는 조금 작게 해 색 외에도 모양으로 구분된다
            v.root.localScale = Vector3.one * (lane == 0 ? 1f : 0.82f);
            v.root.gameObject.SetActive(true);
            v.bar.gameObject.SetActive(hold);
            v.cap.gameObject.SetActive(hold);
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
            v.cap.gameObject.SetActive(false);
            notePool.Push(v);
        }

        protected override void OnRunReset()
        {
            foreach (var v in active.Values) Park(v);
            active.Clear();
            mashHitAge = 99f;
        }
    }
}
