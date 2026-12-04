using System.Collections.Generic;
using UnityEngine;

namespace RhythmGame.Game
{
    /// <summary>
    /// RUNNER 무대: 캐릭터가 오른쪽으로 달리고, 장애물이 박자에 맞춰 다가온다.
    /// 낮은 상자(레인 0, 주황)는 점프, 위에 매달린 바(레인 1, 시안)는 슬라이드.
    /// 맞추면 장애물이 튕겨 날아가고, 놓치면 캐릭터가 부딪혀 비틀거린다.
    /// </summary>
    public class RunnerStage : RhythmStageBase
    {
        [Header("배치 (월드 단위)")]
        public float runnerX = -5f;
        public float groundY = -1.6f;
        public float spawnX = 10.5f;
        public float scrollSpeed = 9f;

        [Header("캐릭터 동작")]
        public float jumpHeight = 1.9f;
        public float jumpDuration = 0.42f;
        public float slideDuration = 0.38f;

        [Header("소리")]
        public float jumpFrequency = 523.25f;
        public float slideFrequency = 329.63f;

        const float BodyW = 0.9f, BodyH = 1.2f;
        const float BarBottom = 1.0f;          // 지면 위 바의 아래쪽 높이 (서 있으면 머리가 닿고, 슬라이드하면 지나간다)

        public override Vector3 JudgeAnchor => new Vector3(runnerX, groundY + 3.4f, 0f);
        public override Vector3 ComboAnchor => new Vector3(runnerX + 4.2f, groundY + 3.8f, 0f);

        class Obstacle
        {
            public Transform root;
            public SpriteRenderer body, rim, mark, rope;
            public Vector2 velocity;
            public float spin, age;
            public bool hold;
        }

        readonly Dictionary<RhythmGameController.NoteState, Obstacle> active = new Dictionary<RhythmGameController.NoteState, Obstacle>();
        readonly Stack<Obstacle>[] pools = { new Stack<Obstacle>(), new Stack<Obstacle>(), new Stack<Obstacle>(), new Stack<Obstacle>() }; // 레인 + (긴 장애물이면 2)
        readonly List<RhythmGameController.NoteState> toRemove = new List<RhythmGameController.NoteState>();
        readonly List<(Obstacle o, int lane)> flying = new List<(Obstacle, int)>();
        readonly List<SpriteRenderer> beatTicks = new List<SpriteRenderer>();
        readonly List<Transform> skyline = new List<Transform>();

        Transform runner, runnerBody;
        SpriteRenderer body, eye, shadow;
        float jumpTime = 99f, slideTime = 99f, hurtTime = 99f;
        AudioClip jumpClip, slideClip, bumpClip;

        RhythmGameController.NoteState holdNote;   // 지금 버티는 중인 롱노트 (공중 유지 / 슬라이드 유지)
        Transform mashWall;
        SpriteRenderer mashBody, mashCrack;
        float mashHitAge = 99f, punchTime = 99f;
        bool mashLive;
        Vector2 wallVelocity; float wallFlyAge = 99f; bool wallFlying;

        protected override void Build()
        {
            jumpClip = ProceduralAssets.MakePop(jumpFrequency, false);
            slideClip = ProceduralAssets.MakePop(slideFrequency, false);
            bumpClip = ProceduralAssets.MakeHitSound(true);

            // 먼 배경: 천천히 흐르는 건물 실루엣
            for (int i = 0; i < 9; i++)
            {
                float h = 1.5f + (i * 37 % 5) * 0.55f;
                var b = Quad("Skyline", Vector3.zero, new Vector2(1.6f + (i * 13 % 3) * 0.5f, h), Color.Lerp(Palette.Background, Palette.Portal, 0.5f), -30);
                b.transform.localPosition = new Vector3(-10f + i * 2.6f, groundY + h / 2f, 0f);
                skyline.Add(b.transform);
            }

            // 지면
            Quad("Ground", new Vector3(0f, groundY - 4f, 0f), new Vector2(40f, 8f), Palette.Track, -20);
            Quad("GroundEdge", new Vector3(0f, groundY, 0f), new Vector2(40f, 0.08f), Palette.TrackEdge, -19);
            for (int i = 0; i < 24; i++)
            {
                var t = Quad("BeatTick", Vector3.zero, new Vector2(0.08f, 0.35f), Palette.TrackEdge, -18);
                t.gameObject.SetActive(false);
                beatTicks.Add(t);
            }

            // 판정 위치 표시: 캐릭터 발밑의 밝은 막대
            Quad("HitMark", new Vector3(runnerX, groundY - 0.25f, 0f), new Vector2(BodyW + 0.3f, 0.1f), Palette.WithAlpha(Palette.Target, 0.8f), -17);

            // 캐릭터: 발 기준 피벗 → 슬라이드 때 아래로 납작해진다
            runner = new GameObject("Runner").transform;
            runner.SetParent(transform, false);
            runner.localPosition = new Vector3(runnerX, groundY, 0f);
            shadow = Sprite("Shadow", transform, ProceduralAssets.Circle, Palette.WithAlpha(Palette.Shadow, 0.6f), 79, 1f);
            shadow.transform.localScale = new Vector3(1.1f, 0.22f, 1f);
            runnerBody = new GameObject("Body").transform;
            runnerBody.SetParent(runner, false);
            var rim = Sprite("Rim", runnerBody, ProceduralAssets.Circle, Palette.NoteRim, 80, 1f); // 장애물(60~)보다 앞에
            rim.transform.localScale = new Vector3(BodyW + 0.12f, BodyH + 0.12f, 1f);
            rim.transform.localPosition = new Vector3(0f, BodyH / 2f, 0f);
            body = Sprite("Fill", runnerBody, ProceduralAssets.Circle, Palette.Target, 81, 1f);
            body.transform.localScale = new Vector3(BodyW, BodyH, 1f);
            body.transform.localPosition = new Vector3(0f, BodyH / 2f, 0f);
            eye = Sprite("Eye", runnerBody, ProceduralAssets.Circle, Palette.Background, 82, 0.2f);
            eye.transform.localPosition = new Vector3(0.18f, BodyH * 0.68f, 0f);
            var band = Sprite("Band", runnerBody, ProceduralAssets.Square, Palette.TrioMid, 82, 1f);
            band.transform.localScale = new Vector3(BodyW * 0.92f, 0.12f, 1f);
            band.transform.localPosition = new Vector3(0f, BodyH * 0.86f, 0f);

            // 연타: 길을 막는 큰 벽. 앞에 멈춰 서서 연타로 부순다
            mashWall = new GameObject("MashWall").transform;
            mashWall.SetParent(transform, false);
            var wr = Sprite("Rim", mashWall, ProceduralAssets.Square, Palette.NoteRim, 70, 1f);
            wr.transform.localScale = new Vector3(1.4f, 3.1f, 1f);
            wr.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            mashBody = Sprite("Body", mashWall, ProceduralAssets.Square, Palette.Perfect, 71, 1f);
            mashBody.transform.localScale = new Vector3(1.25f, 2.95f, 1f);
            mashBody.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            mashCrack = Sprite("Crack", mashWall, ProceduralAssets.Square, Palette.Background, 72, 1f);
            mashCrack.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            mashCrack.transform.localRotation = Quaternion.Euler(0f, 0f, 35f);
            mashWall.gameObject.SetActive(false);
        }

        void UpdateMash(float now, float ahead)
        {
            if (wallFlying)
            {
                wallFlyAge += Time.deltaTime;
                wallVelocity += Vector2.down * 30f * Time.deltaTime;
                mashWall.localPosition += (Vector3)(wallVelocity * Time.deltaTime);
                mashWall.localRotation = Quaternion.Euler(0f, 0f, -400f * wallFlyAge);
                if (wallFlyAge > 0.6f) { wallFlying = false; mashWall.localRotation = Quaternion.identity; }
                return;
            }
            var m = CurrentMash(now, ahead);
            mashLive = m != null && now >= m.time - game.goodWindow;
            mashWall.gameObject.SetActive(m != null);
            if (m == null) return;
            mashHitAge += Time.deltaTime;
            float x = Mathf.Max(runnerX + 1.1f, runnerX + 1.1f + (m.time - now) * scrollSpeed);
            mashWall.localPosition = new Vector3(x + MashShake(mashHitAge), groundY, 0f);
            float fill = Mathf.Clamp01(m.hits / (float)m.required);
            mashBody.color = Color.Lerp(Palette.Perfect, Palette.BeatNote, fill);
            mashCrack.transform.localScale = new Vector3(0.1f, 2.6f * fill, 1f); // 칠수록 금이 길어진다
        }

        protected override void OnMashHit(RhythmGameController.NoteState note)
        {
            mashHitAge = 0f;
            punchTime = 0f;
            Burst(mashWall.localPosition + new Vector3(-0.6f, 0.8f + Random.value, 0f), Palette.Perfect, 3, false);
        }

        void ResizeHold(Obstacle o, int lane, float len)
        {
            float h = 0.6f, cy = lane == 0 ? h / 2f : BarBottom + 0.3f;
            o.rim.transform.localScale = new Vector3(len + 0.12f, h + 0.12f, 1f);
            o.rim.transform.localPosition = new Vector3(len / 2f, cy, 0f);
            o.body.transform.localScale = new Vector3(len, h, 1f);
            o.body.transform.localPosition = new Vector3(len / 2f, cy, 0f);
            o.mark.transform.localPosition = new Vector3(0.35f, cy, 0f);
            if (o.rope != null)
            {
                o.rope.transform.localScale = new Vector3(len, 0.06f, 1f); // 천장 레일
                o.rope.transform.localPosition = new Vector3(len / 2f, cy + 0.5f, 0f);
            }
        }

        protected override void Update()
        {
            base.Update();
            float now = game.SongTime;
            float ahead = (spawnX - runnerX) / scrollSpeed;

            var notes = game.Notes;
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                if (n.time - now > ahead) break;
                if (n.kind == NoteKind.Mash) continue;

                bool hold = n.kind == NoteKind.Hold;
                float x = runnerX + (n.time - now) * scrollSpeed;
                float tailX = hold ? runnerX + (n.endTime - now) * scrollSpeed : x;
                // 긴 장애물은 넘은 뒤에도 화면 밖으로 흘러나갈 때까지 그린다
                bool visible = (hold || !n.Cleared) && tailX > -11f;
                if (!visible)
                {
                    if (active.ContainsKey(n)) toRemove.Add(n);
                    continue;
                }
                if (!active.TryGetValue(n, out var o))
                {
                    o = Rent(n.lane, hold);
                    active.Add(n, o);
                }
                o.root.localPosition = new Vector3(x, groundY, 0f);
                if (hold) ResizeHold(o, n.lane, Mathf.Max(0.3f, tailX - x));
                SetAlpha(o, n.lane, n.Failed ? 0.35f : 1f);
            }
            foreach (var n in toRemove) Return(n);
            toRemove.Clear();

            UpdateMash(now, ahead);
            UpdateFlying();
            UpdateScenery(now);
            UpdateRunner();
        }

        void SetAlpha(Obstacle o, int lane, float alpha)
        {
            o.body.color = Palette.WithAlpha(game.LaneColor(lane), alpha);
            o.rim.color = Palette.WithAlpha(Palette.NoteRim, alpha);
            o.mark.color = Palette.WithAlpha(Palette.Background, 0.7f * alpha);
            if (o.rope != null) o.rope.color = Palette.WithAlpha(Palette.TrackEdge, alpha);
        }

        void UpdateFlying()
        {
            float dt = Time.deltaTime;
            for (int i = flying.Count - 1; i >= 0; i--)
            {
                var (o, lane) = flying[i];
                o.age += dt;
                o.velocity += Vector2.down * 30f * dt;
                o.root.localPosition += (Vector3)(o.velocity * dt);
                o.root.localRotation = Quaternion.Euler(0f, 0f, o.spin * o.age);
                SetAlpha(o, lane, 1f - o.age / 0.5f);
                if (o.age >= 0.5f)
                {
                    o.root.gameObject.SetActive(false);
                    o.root.localRotation = Quaternion.identity;
                    pools[lane + (o.hold ? 2 : 0)].Push(o);
                    flying.RemoveAt(i);
                }
            }
        }

        void UpdateScenery(float now)
        {
            float scroll = now * scrollSpeed;
            // 배경은 느리게 (원근감)
            for (int i = 0; i < skyline.Count; i++)
            {
                var p = skyline[i].localPosition;
                p.x = Mathf.Repeat(-10f + i * 2.6f - scroll * 0.15f + 11.5f, 23.4f) - 11.5f;
                skyline[i].localPosition = p;
            }

            // 지면의 박자 눈금: 마디 첫 박은 길게
            int used = 0;
            float beat = game.BeatInterval;
            if (beat > 0f)
            {
                int k = Mathf.CeilToInt((now - (runnerX + 11f) / scrollSpeed - game.FirstBeatTime) / beat);
                for (; used < beatTicks.Count; k++)
                {
                    float t = game.FirstBeatTime + k * beat;
                    float x = runnerX + (t - now) * scrollSpeed;
                    if (x > spawnX) break;
                    bool downbeat = ((k % 4) + 4) % 4 == 0;
                    var tick = beatTicks[used++];
                    tick.transform.localPosition = new Vector3(x, groundY - (downbeat ? 0.3f : 0.2f), 0f);
                    tick.transform.localScale = new Vector3(0.08f, downbeat ? 0.5f : 0.3f, 1f);
                    tick.gameObject.SetActive(true);
                }
            }
            for (int i = used; i < beatTicks.Count; i++) beatTicks[i].gameObject.SetActive(false);
        }

        void UpdateRunner()
        {
            float dt = Time.deltaTime;
            jumpTime += dt;
            slideTime += dt;
            hurtTime += dt;
            bool running = game.State == RunState.Playing;

            punchTime += dt;
            if (holdNote != null && !holdNote.holding)
            {
                // 버티기가 끝났다: 공중이었으면 꼭대기에서 내려온다
                if (holdNote.lane == 0) jumpTime = jumpDuration * 0.5f;
                holdNote = null;
            }

            float y = 0f;
            Vector2 scale = Vector2.one;
            if (holdNote != null && holdNote.lane == 0)
            {
                // 긴 벽 위로 떠서 버틴다
                float p = Mathf.Clamp01(jumpTime / (jumpDuration * 0.5f));
                y = jumpHeight * (1f - (1f - p) * (1f - p)) + 0.06f * Mathf.Sin(Time.time * 12f);
                scale = new Vector2(1.05f, 0.95f);
            }
            else if (holdNote != null && holdNote.lane == 1)
            {
                scale = new Vector2(1.35f, 0.5f);
            }
            else if (punchTime < 0.12f)
            {
                scale = new Vector2(1.2f, 0.9f); // 벽을 친다
            }
            else if (jumpTime < jumpDuration)
            {
                float p = jumpTime / jumpDuration;
                y = jumpHeight * 4f * p * (1f - p);
                scale = new Vector2(0.9f, 1.1f);
            }
            else if (slideTime < slideDuration)
            {
                scale = new Vector2(1.35f, 0.5f);
            }
            else if (running)
            {
                // 달리는 흔들림: 박자에 맞춰 두 번 튄다
                float phase = game.BeatInterval > 0f ? game.SongTime / game.BeatInterval : Time.time * 2f;
                y = 0.08f * Mathf.Abs(Mathf.Sin(phase * Mathf.PI));
            }

            float shake = hurtTime < 0.25f ? Mathf.Sin(hurtTime * 90f) * 0.12f * (1f - hurtTime / 0.25f) : 0f;
            float lunge = punchTime < 0.12f ? 0.35f * (1f - punchTime / 0.12f) : 0f;
            runner.localPosition = new Vector3(runnerX + shake + lunge, groundY + y, 0f);
            runnerBody.localScale = new Vector3(scale.x, scale.y, 1f);
            body.color = hurtTime < 0.25f ? Color.Lerp(Palette.Miss, Palette.Target, hurtTime / 0.25f) : Palette.Target;
            shadow.transform.localPosition = new Vector3(runnerX, groundY, 0f);
            shadow.transform.localScale = new Vector3(1.1f * Mathf.Lerp(1f, 0.6f, y / jumpHeight), 0.22f, 1f);
        }

        protected override void OnPressed(int lane)
        {
            if (mashLive) return; // 벽 앞에서는 점프·슬라이드 대신 주먹 (OnMashHit)
            if (lane == 0)
            {
                jumpTime = 0f;
                slideTime = 99f;
                sfx.PlayOneShot(jumpClip, 0.45f);
            }
            else
            {
                slideTime = 0f;
                jumpTime = 99f;
                sfx.PlayOneShot(slideClip, 0.45f);
            }
        }

        protected override void OnJudged(RhythmGameController.NoteState note, Judgement j, float error)
        {
            if (note.kind == NoteKind.Mash)
            {
                if (j == Judgement.Miss) { hurtTime = 0f; sfx.PlayOneShot(bumpClip, 0.5f); mashWall.gameObject.SetActive(false); return; }
                // 벽이 부서져 날아간다
                wallFlying = true;
                wallFlyAge = 0f;
                wallVelocity = new Vector2(9f, 8f);
                mashLive = false;
                Burst(mashWall.localPosition + Vector3.up * 1.5f, Palette.Perfect, burstCount * 2, true);
                return;
            }
            if (j == Judgement.Miss)
            {
                hurtTime = 0f;
                sfx.PlayOneShot(bumpClip, 0.5f);
                return;
            }
            var color = game.LaneColor(note.lane);
            if (note.kind == NoteKind.Hold)
            {
                if (!note.tailDone) holdNote = note; // 머리 성공: 버티기 시작
                Burst(new Vector3(runnerX + 0.4f, groundY + (note.lane == 0 ? 0.8f : 0.4f), 0f), color, j == Judgement.Perfect ? burstCount : burstCount / 2, j == Judgement.Perfect);
                return;
            }
            Vector3 at = new Vector3(runnerX + 0.4f, groundY + (note.lane == 0 ? 0.4f : BarBottom + 0.3f), 0f);
            if (active.TryGetValue(note, out var o))
            {
                // 장애물이 튕겨 날아간다
                active.Remove(note);
                o.age = 0f;
                o.velocity = note.lane == 0 ? new Vector2(7f, 9f) : new Vector2(6f, 11f);
                o.spin = note.lane == 0 ? -540f : 420f;
                flying.Add((o, note.lane));
            }
            Burst(at, color, j == Judgement.Perfect ? burstCount : burstCount / 2, j == Judgement.Perfect);
        }

        protected override void OnRunReset()
        {
            foreach (var kv in active) Park(kv.Value, kv.Key.lane);
            active.Clear();
            foreach (var (o, lane) in flying) Park(o, lane);
            flying.Clear();
            jumpTime = slideTime = hurtTime = punchTime = mashHitAge = 99f;
            holdNote = null;
            mashLive = wallFlying = false;
            mashWall.gameObject.SetActive(false);
            mashWall.localRotation = Quaternion.identity;
        }

        void Park(Obstacle o, int lane)
        {
            o.root.gameObject.SetActive(false);
            o.root.localRotation = Quaternion.identity;
            pools[lane + (o.hold ? 2 : 0)].Push(o);
        }

        Obstacle Rent(int lane, bool hold)
        {
            Obstacle o;
            int key = lane + (hold ? 2 : 0);
            if (pools[key].Count > 0) o = pools[key].Pop();
            else
            {
                o = new Obstacle { root = new GameObject(lane == 0 ? "Crate" : "Bar").transform, hold = hold };
                o.root.SetParent(transform, false);
                if (lane == 0)
                {
                    // 낮은 상자 — 점프로 넘는다
                    o.rim = Child(o.root, ProceduralAssets.Square, 60, new Vector2(0.86f, 0.86f), new Vector2(0f, 0.4f));
                    o.body = Child(o.root, ProceduralAssets.Square, 61, new Vector2(0.74f, 0.74f), new Vector2(0f, 0.4f));
                    o.mark = Child(o.root, ProceduralAssets.Triangle, 62, new Vector2(0.36f, 0.3f), new Vector2(0f, 0.4f)); // ↑ 표시
                }
                else
                {
                    // 위에 매달린 바 — 슬라이드로 지나간다
                    float cy = BarBottom + 0.3f;
                    o.rope = Child(o.root, ProceduralAssets.Square, 59, new Vector2(0.06f, 8f), new Vector2(0f, cy + 4f));
                    o.rim = Child(o.root, ProceduralAssets.Square, 60, new Vector2(1.12f, 0.72f), new Vector2(0f, cy));
                    o.body = Child(o.root, ProceduralAssets.Square, 61, new Vector2(1f, 0.6f), new Vector2(0f, cy));
                    o.mark = Child(o.root, ProceduralAssets.Triangle, 62, new Vector2(0.36f, 0.3f), new Vector2(0f, cy));
                    o.mark.transform.localRotation = Quaternion.Euler(0f, 0f, 180f); // ↓ 표시
                }
            }
            o.root.gameObject.SetActive(true);
            return o;
        }

        SpriteRenderer Child(Transform parent, Sprite sprite, int order, Vector2 size, Vector2 pos)
        {
            var sr = Sprite(sprite.name, parent, sprite, Color.white, order, 1f);
            sr.transform.localScale = new Vector3(size.x, size.y, 1f);
            sr.transform.localPosition = pos;
            return sr;
        }

        void Return(RhythmGameController.NoteState n)
        {
            var o = active[n];
            active.Remove(n);
            Park(o, n.lane);
        }
    }
}
