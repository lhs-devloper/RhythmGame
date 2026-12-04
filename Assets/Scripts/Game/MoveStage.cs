using System.Collections.Generic;
using UnityEngine;

namespace RhythmGame.Game
{
    /// <summary>
    /// BEAT STEP 무대: 격자 위 캐릭터가 박자에 맞춰 한 칸씩 이동한다.
    /// 다음에 갈 칸이 화살표와 함께 빛나고, 조여 오는 고리가 칸에 맞는 순간 그 방향 키를 누른다.
    /// 롱노트 칸은 도착한 뒤 끝까지 눌러 충전하고, 연타 구간에는 제자리에 상자가 나타나 연타로 연다.
    /// 놓쳐도 경로는 그대로 — 캐릭터가 비틀거리며 끌려간다.
    /// </summary>
    public class MoveStage : RhythmStageBase
    {
        [Header("배치 (월드 단위)")]
        public Vector2 center = new Vector2(0f, 0.4f);
        public float cellSize = 1.05f;
        [Tooltip("다음 칸이 미리 보이는 시간 (초)")]
        public float lookAhead = 1.3f;
        public int maxMarkers = 4;

        [Header("소리")]
        public float[] laneFrequencies = { 392f, 523.25f, 659.25f, 783.99f };

        public override Vector3 JudgeAnchor => new Vector3(0f, GridTop + 0.55f, 0f);
        public override Vector3 ComboAnchor => new Vector3(-GridHalfWidth - 1.8f, 1.2f, 0f);

        Vector2Int Grid => game.moveGrid;
        float GridTop => center.y + Grid.y * cellSize / 2f;
        float GridHalfWidth => Grid.x * cellSize / 2f;

        Vector3 CellPos(Vector2Int c) => new Vector3(
            center.x + (c.x - (Grid.x - 1) / 2f) * cellSize,
            center.y + (c.y - (Grid.y - 1) / 2f) * cellSize, 0f);

        static float ArrowAngle(int lane)
        {
            var d = RhythmGameController.Directions[lane];
            return Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg - 90f;
        }

        class Marker
        {
            public Transform root;
            public SpriteRenderer tile, arrow, ring, charge;
        }

        readonly Dictionary<RhythmGameController.NoteState, Marker> active = new Dictionary<RhythmGameController.NoteState, Marker>();
        readonly Stack<Marker> pool = new Stack<Marker>();
        readonly List<RhythmGameController.NoteState> toRemove = new List<RhythmGameController.NoteState>();
        readonly HashSet<RhythmGameController.NoteState> moved = new HashSet<RhythmGameController.NoteState>();

        Transform player, playerBody;
        SpriteRenderer playerFill, playerEye;
        Vector2Int fromCell, toCell;
        float moveAge = 99f, hurtTime = 99f, popTime = 99f;
        int facing = 3;

        Transform chest;
        SpriteRenderer chestBody, chestRing;
        float mashHitAge = 99f;
        AudioClip[] stepClips;
        AudioClip bumpClip;

        protected override void Build()
        {
            stepClips = new AudioClip[4];
            for (int i = 0; i < 4; i++) stepClips[i] = ProceduralAssets.MakePop(laneFrequencies[Mathf.Min(i, laneFrequencies.Length - 1)], false);
            bumpClip = ProceduralAssets.MakeHitSound(true);

            // 격자
            Quad("Board", (Vector3)center, new Vector2(Grid.x * cellSize + 0.2f, Grid.y * cellSize + 0.2f), Palette.TrackEdge, -12);
            for (int y = 0; y < Grid.y; y++)
            for (int x = 0; x < Grid.x; x++)
            {
                bool dark = (x + y) % 2 == 0;
                Quad("Cell", CellPos(new Vector2Int(x, y)), Vector2.one * (cellSize - 0.06f), dark ? Palette.Track : Color.Lerp(Palette.Track, Palette.Portal, 0.6f), -11);
            }

            // 캐릭터
            player = new GameObject("Player").transform;
            player.SetParent(transform, false);
            playerBody = new GameObject("Body").transform;
            playerBody.SetParent(player, false);
            Sprite("Rim", playerBody, ProceduralAssets.Circle, Palette.NoteRim, 200, cellSize * 0.74f);
            playerFill = Sprite("Fill", playerBody, ProceduralAssets.Circle, Palette.Target, 201, cellSize * 0.64f);
            playerEye = Sprite("Eye", playerBody, ProceduralAssets.Circle, Palette.Background, 202, cellSize * 0.16f);

            // 연타 상자
            chest = new GameObject("Chest").transform;
            chest.SetParent(transform, false);
            var cr = Sprite("Rim", chest, ProceduralAssets.Square, Palette.NoteRim, 150, 1f);
            cr.transform.localScale = Vector3.one * cellSize * 0.86f;
            chestBody = Sprite("Body", chest, ProceduralAssets.Square, Palette.Perfect, 151, 1f);
            chestBody.transform.localScale = Vector3.one * cellSize * 0.76f;
            var band = Sprite("Band", chest, ProceduralAssets.Square, Palette.BeatNote, 152, 1f);
            band.transform.localScale = new Vector3(cellSize * 0.76f, cellSize * 0.12f, 1f);
            chestRing = Sprite("Ring", transform, ProceduralAssets.Ring, Palette.Perfect, 160, 1f);
            chest.gameObject.SetActive(false);
            chestRing.gameObject.SetActive(false);

            ResetPlayer();
        }

        void ResetPlayer()
        {
            fromCell = toCell = game.StartCell;
            moveAge = hurtTime = popTime = mashHitAge = 99f;
            facing = 3;
            moved.Clear();
        }

        protected override void Update()
        {
            base.Update();
            float now = game.SongTime;

            // 다음 칸 표시: 판정 전 노트 몇 개 + 충전 중인 롱노트
            int shown = 0;
            var notes = game.Notes;
            foreach (var n in notes)
            {
                if (n.kind == NoteKind.Mash) { if (!n.judged) break; continue; } // 연타 뒤의 칸은 연타가 끝난 다음에 보인다
                bool show = n.holding || (!n.judged && n.time - now <= lookAhead && shown < maxMarkers);
                if (!n.judged && n.time - now > lookAhead) break;
                if (!show)
                {
                    if (active.ContainsKey(n)) toRemove.Add(n);
                    continue;
                }
                if (!n.holding) shown++;
                if (!active.TryGetValue(n, out var m))
                {
                    m = Rent();
                    active.Add(n, m);
                }
                DrawMarker(n, m, now, shown);
            }
            // 판정이 끝나 목록 끝까지 안 간 표시 정리
            foreach (var kv in active)
                if (!toRemove.Contains(kv.Key) && kv.Key.judged && !kv.Key.holding) toRemove.Add(kv.Key);
            foreach (var n in toRemove) Return(n);
            toRemove.Clear();

            UpdateMash(now);
            UpdatePlayer();
        }

        void DrawMarker(RhythmGameController.NoteState n, Marker m, float now, int rank)
        {
            var color = game.LaneColor(n.lane);
            m.root.localPosition = CellPos(n.cell);
            m.arrow.transform.localRotation = Quaternion.Euler(0f, 0f, ArrowAngle(n.lane));
            bool next = rank == 1 && !n.holding;
            float fade = n.holding ? 1f : next ? 1f : Mathf.Lerp(0.55f, 0.25f, (rank - 2) / 2f);
            m.tile.color = Palette.WithAlpha(color, 0.35f * fade);
            m.arrow.color = Palette.WithAlpha(color, fade);

            // 조여 오는 고리: 노트 시간에 칸 크기와 같아진다
            m.ring.gameObject.SetActive(next || n.holding);
            float k = Mathf.Clamp01((n.time - now) / lookAhead);
            m.ring.transform.localScale = Vector3.one * cellSize * (n.holding ? 1f : Mathf.Lerp(1f, 2.6f, k));
            m.ring.color = Palette.WithAlpha(color, n.holding ? 0.9f : 0.4f + 0.6f * (1f - k));

            // 롱노트: 도착 전엔 옅은 충전칸, 누르는 동안 차오른다
            bool hold = n.kind == NoteKind.Hold;
            m.charge.gameObject.SetActive(hold);
            if (hold)
            {
                float p = n.holding ? Mathf.Clamp01((now - n.time) / n.Duration) : 0f;
                m.charge.transform.localScale = new Vector3(cellSize * 0.8f, cellSize * 0.8f * Mathf.Max(0.12f, p), 1f);
                m.charge.transform.localPosition = new Vector3(0f, -cellSize * 0.4f * (1f - Mathf.Max(0.12f, p)), 0f);
                m.charge.color = Palette.WithAlpha(color, n.holding ? 0.75f : 0.3f * fade);
            }
        }

        void UpdateMash(float now)
        {
            var m = CurrentMash(now, lookAhead);
            chest.gameObject.SetActive(m != null);
            chestRing.gameObject.SetActive(m != null);
            if (m == null) return;
            mashHitAge += Time.deltaTime;
            // 상자는 캐릭터 옆 칸이 아니라 캐릭터가 서 있는 칸 위에 뜬다
            var pos = CellPos(m.cell) + Vector3.up * cellSize * 0.75f;
            chest.localPosition = pos + Vector3.right * MashShake(mashHitAge);
            chest.localScale = Vector3.one * (1f + 0.2f * (1f - Ease.OutCubic(mashHitAge / 0.1f)));
            float fill = Mathf.Clamp01(m.hits / (float)m.required);
            chestBody.color = Color.Lerp(Palette.Perfect, Palette.Target, 0.6f * fill);
            float k = Mathf.Clamp01((m.time - now) / lookAhead);
            chestRing.transform.localPosition = pos;
            chestRing.transform.localScale = Vector3.one * cellSize * Mathf.Lerp(1.1f, 3f, k);
            chestRing.color = Palette.WithAlpha(Palette.Perfect, 0.4f + 0.6f * (1f - k));
        }

        void UpdatePlayer()
        {
            float dt = Time.deltaTime;
            moveAge += dt;
            hurtTime += dt;
            popTime += dt;

            float p = Ease.OutCubic(Mathf.Clamp01(moveAge / 0.1f));
            var pos = Vector3.Lerp(CellPos(fromCell), CellPos(toCell), p);
            float hop = moveAge < 0.1f ? Mathf.Sin(moveAge / 0.1f * Mathf.PI) * 0.25f : 0f;
            float shake = hurtTime < 0.25f ? Mathf.Sin(hurtTime * 90f) * 0.1f * (1f - hurtTime / 0.25f) : 0f;
            player.localPosition = pos + new Vector3(shake, hop, 0f);

            // 대기 중엔 숨쉬고, 박자마다 살짝 튄다
            float beat = game.BeatInterval > 0f ? Mathf.Repeat((game.SongTime - game.FirstBeatTime) / game.BeatInterval, 1f) : 0f;
            float bounce = game.State == RunState.Playing ? 0.06f * (1f - Ease.OutCubic(beat / 0.5f)) : 0.04f * Mathf.Sin(Time.time * 4f);
            float squash = 0.15f * (1f - Ease.OutCubic(popTime / 0.12f));
            playerBody.localScale = new Vector3(1f + squash + bounce, 1f - squash + bounce, 1f);

            var d = RhythmGameController.Directions[facing];
            playerEye.transform.localPosition = new Vector3(d.x, d.y, 0f) * cellSize * 0.16f;
            playerFill.color = hurtTime < 0.25f ? Color.Lerp(Palette.Miss, Palette.Target, hurtTime / 0.25f) : Palette.Target;
        }

        void StepTo(RhythmGameController.NoteState n)
        {
            if (!moved.Add(n)) return; // 롱노트는 머리 판정 때 한 번만 움직인다
            fromCell = toCell;
            toCell = n.cell;
            facing = n.lane;
            moveAge = 0f;
        }

        protected override void OnPressed(int lane)
        {
            popTime = 0f;
            sfx.PlayOneShot(stepClips[lane], 0.45f);
        }

        protected override void OnMashHit(RhythmGameController.NoteState note)
        {
            mashHitAge = 0f;
            Burst(chest.localPosition, Palette.Perfect, 3, false);
        }

        protected override void OnJudged(RhythmGameController.NoteState note, Judgement j, float error)
        {
            if (note.kind == NoteKind.Mash)
            {
                if (j != Judgement.Miss) Burst(chest.localPosition, Palette.Perfect, burstCount * 2, true);
                else hurtTime = 0f;
                return;
            }
            StepTo(note);
            if (j == Judgement.Miss) { hurtTime = 0f; sfx.PlayOneShot(bumpClip, 0.4f); }
            if (note.Cleared && active.ContainsKey(note)) Return(note);
            if (j != Judgement.Miss) Burst(CellPos(note.cell), game.LaneColor(note.lane), j == Judgement.Perfect ? burstCount : burstCount / 2, j == Judgement.Perfect);
        }

        protected override void OnRunReset()
        {
            foreach (var v in active.Values) Park(v);
            active.Clear();
            ResetPlayer();
        }

        Marker Rent()
        {
            if (pool.Count > 0)
            {
                var p = pool.Pop();
                p.root.gameObject.SetActive(true);
                return p;
            }
            var m = new Marker { root = new GameObject("Marker").transform };
            m.root.SetParent(transform, false);
            m.tile = Sprite("Tile", m.root, ProceduralAssets.Square, Color.white, 100, 1f);
            m.tile.transform.localScale = Vector3.one * (cellSize - 0.1f);
            m.charge = Sprite("Charge", m.root, ProceduralAssets.Square, Color.white, 101, 1f);
            m.arrow = Sprite("Arrow", m.root, ProceduralAssets.Triangle, Color.white, 102, cellSize * 0.45f);
            m.ring = Sprite("Ring", m.root, ProceduralAssets.Ring, Color.white, 103, cellSize);
            return m;
        }

        void Return(RhythmGameController.NoteState n)
        {
            if (!active.TryGetValue(n, out var m)) return;
            active.Remove(n);
            Park(m);
        }

        void Park(Marker m)
        {
            m.root.gameObject.SetActive(false);
            pool.Push(m);
        }
    }
}
