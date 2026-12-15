using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace THL.Egg
{
    /// <summary>游戏逻辑：BIT 自检屏 → 3 秒「天河落」标题 → 选座机（滑翔机慢 / 歼击机快）→ 飞行打构件 → 坠毁结算。</summary>
    public sealed class Game
    {
        enum Phase { Bit, Title, Select, Fly, Dead }

        sealed class Craft
        {
            public string Name, Tag, Desc;
            public float Speed, Turn, Climb;   // 巡航速度（米/秒）、转向 / 俯仰角速度（弧度/秒）
            public float FireCd, MissileSpeed;
            public Mesh Mesh;
        }
        Craft[] _crafts;
        Craft C;
        int _pick;

        readonly Scene S;
        readonly Link L;
        readonly Renderer Rd = new Renderer();
        readonly Random Rnd = new Random();
        Mesh _model, _ground;

        // 世界尺度（按模型大小自适应；空模型用默认）
        float Rb, Ceiling, PlaneLen, Cruise, Blast;
        // 碰撞网格
        int GX, GY, GZ; V3 GMin, GCell; List<int>[] Grid; int[] Stamp; int StampNo;

        Phase _phase = Phase.Bit;
        float _t, _phaseT;
        V3 _pos; float _yaw, _pitch, _roll, _speed; bool _cockpit; V3 _chasePos; bool _chaseInit;
        float _outT, _fireCd, _flyTime; int _side, _shots, _kills; bool _boosting;
        int _total, _cleared; bool _allClear; int _chainLeft; int _chainKills; float _chainFeedT;   // 清场进度、连锁爆炸
        string _deathReason = "";
        readonly HashSet<long> _destroyed = new HashSet<long>();
        readonly List<Elem> _moving = new List<Elem>();
        readonly List<Elem> _resting = new List<Elem>();                 // 落地的碎块，几秒后变粉末堆
        readonly Queue<Elem> _unsupported = new Queue<Elem>();           // 支撑没了、要检查上面有没有东西跟着塌的
        struct Pile { public V3 Pos; public float R, H; public uint[] Col; }
        readonly List<Pile> _piles = new List<Pile>();
        static readonly float[] PX = { -1, 1, 1, -1, -0.45f, 0.45f, 0.45f, -0.45f, 0 }, PY = { -1, -1, 1, 1, -0.45f, -0.45f, 0.45f, 0.45f, 0 }, PZ = { 0, 0, 0, 0, 0.55f, 0.55f, 0.55f, 0.55f, 1 };
        static readonly int[] PT = { 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7, 4, 5, 8, 5, 6, 8, 6, 7, 8, 7, 4, 8 };   // 两层台阶的像素土堆

        struct Missile { public V3 Pos, Vel; public float Life, Age; }
        readonly List<Missile> _missiles = new List<Missile>();
        struct Part { public V3 Pos, Vel; public float Life, Max, Size; public int Color; public byte Kind; }   // 0 火 1 碎块 2 烟
        readonly Part[] _parts = new Part[3000]; int _partNext;

        readonly List<(string text, int color, float t)> _feed = new List<(string, int, float)>();
        // Revit 往返
        float _pingSentT = -1, _nextPing; double _pingMs = -1; int _pongs; string _pongInfo = "";
        bool _bitFail;

        public readonly HashSet<Keys> Down = new HashSet<Keys>();
        readonly HashSet<Keys> _pressed = new HashSet<Keys>();
        public bool Quit;
        public int[] Frame => Rd.Color;
        public int DrawnTris => Rd.DrawnTris;
        public string PhaseName => _phase + (C != null ? "/" + C.Tag : "");
        // ---- 给 --autotest / --selftest 用
        public double PingMs => _pingMs;
        public int Pongs => _pongs;
        public int Kills => _kills;
        public bool Dead => _phase == Phase.Dead;
        public int Destroyed => _destroyed.Count;
        public string Stats => $"{C?.Name} · 击毁 {_kills} · 导弹 {_shots} · 清场 {Pct}%（{_cleared}/{_total}）";
        /// <summary>把机头对准模型中心（自动测试用，保证导弹能打到构件）。</summary>
        public void AimAtCenter()
        {
            var c = new V3((S.Min.X + S.Max.X) / 2, (S.Min.Y + S.Max.Y) / 2, (S.Min.Z + S.Max.Z) * 0.4f);
            var d = c - _pos;
            _yaw = (float)Math.Atan2(d.Y, d.X);
            _pitch = Clamp((float)Math.Atan2(d.Z, Math.Sqrt(d.X * d.X + d.Y * d.Y)), -1.2f, 1.2f);
        }
        public void ForceCrash(string why) { if (_phase == Phase.Fly) Crash(why); }
        /// <summary>用 Revit 三维视图的相机画一帧纯模型（无 HUD），自动测试拿来和 Revit 导出的图对比还原度。</summary>
        public bool SnapRevitView()
        {
            if (!S.HasCam) return false;
            // Revit 视图多是正交轴测：沿视图方向退到能装下整个模型的距离，用窄视角近似正交
            var c0 = (S.Min + S.Max) * 0.5f; float diag = Math.Max((S.Max - S.Min).Len, 50);
            var cam = Cam.LookDir(c0 - S.CamFwd.Norm() * (diag * 1.6f), S.CamFwd, V3.UnitZ);
            Rd.Begin(cam, 34, diag * 4);
            for (int i = 0; i < S.Elems.Count; i++)
            {
                var e = S.Elems[i];
                if (!Rd.Visible(e.Center, e.Radius, out float pr) || pr < 0.3f) continue;
                Rd.AddTris(_model.VX, _model.VY, _model.VZ, _model.Tri, _model.Col, null, e.VStart, e.VCount, e.TStart, e.TCount, false, M3.Identity, V3.Zero, V3.Zero);
            }
            Rd.Raster();
            return true;
        }

        public Game(Scene s, Link link)
        {
            S = s; L = link;
            _bitFail = s.Bits.Any(b => b.Status == 2);
            _model = Mesh.FromScene(s);
            SetupWorld();
            BuildGround();
            BuildCrafts();
            BuildGrid();
            // 透视地面里只有大片的（地形、道路）才是「只挖洞」的地；小块的照样能整块炸飞
            foreach (var e in s.Elems) e.Ground = e.TCount > 0 && (s.TriColor[e.TStart] & 0x01000000) != 0 && e.Radius > Blast * 6;
            _total = s.Elems.Count(e => !e.Ground && !e.Static);
            C = _crafts[0];
            ResetFlight();
            Sfx.Play(Sfx.Boot);
        }

        public void KeyDown(Keys k) { if (Down.Add(k)) _pressed.Add(k); }
        public void KeyUp(Keys k) { Down.Remove(k); }
        bool Pressed(Keys k) => _pressed.Contains(k);
        bool Held(Keys k) => Down.Contains(k);

        // ================================================================ 世界
        void SetupWorld()
        {
            var size = S.Max - S.Min;
            float half = Math.Max(size.X, size.Y) / 2;
            Rb = half + Math.Max(half * 0.5f, 80);
            Ceiling = Math.Max(S.Max.Z * 2.2f + 40, 160);
            PlaneLen = Clamp(Rb / 30, 3.5f, 12);
            Cruise = Clamp(Rb / 9, 16, 55);
            Blast = Clamp(Rb / 32, 3, 11);
        }

        void BuildGround()
        {
            const int N = 24;
            float ext = Rb * 2.4f, step = 2 * ext / N;
            var vx = new List<float>(); var vy = new List<float>(); var vz = new List<float>(); var tri = new List<int>(); var col = new List<uint>();
            for (int i = 0; i < N; i++)
                for (int j = 0; j < N; j++)
                {
                    float x0 = -ext + i * step, y0 = -ext + j * step;
                    bool inside = Math.Abs(x0 + step / 2) < Rb && Math.Abs(y0 + step / 2) < Rb;
                    uint c = ((i + j) & 1) == 0 ? (inside ? 0x6CB35Au : 0x4E8A41u) : (inside ? 0x5EA04Eu : 0x447A39u);
                    int b = vx.Count;
                    vx.AddRange(new[] { x0, x0 + step, x0 + step, x0 }); vy.AddRange(new[] { y0, y0, y0 + step, y0 + step }); vz.AddRange(new[] { -0.05f, -0.05f, -0.05f, -0.05f });
                    tri.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 }); col.Add(c); col.Add(c);
                }
            _ground = new Mesh { VX = vx.ToArray(), VY = vy.ToArray(), VZ = vz.ToArray(), Tri = tri.ToArray(), Col = col.ToArray() };
        }

        static Mesh BoxMesh(Action<Scene> build)
        {
            var s = new Scene { VX = new float[0], VY = new float[0], VZ = new float[0], Tri = new int[0], TriColor = new uint[0] };
            build(s);
            s.MergeExtra();
            s.Bake();
            return new Mesh { VX = s.VX, VY = s.VY, VZ = s.VZ, Tri = s.Tri, Col = s.TriColor };
        }

        void BuildCrafts()
        {
            // 单位长度：+X 机头、+Y 左、+Z 上
            var glider = BoxMesh(s =>
            {
                s.Box(new V3(0.05f, 0, 0), new V3(0.45f, 0.045f, 0.05f), 0xF4F1E6);       // 细长机身
                s.Box(new V3(0.52f, 0, -0.005f), new V3(0.05f, 0.035f, 0.04f), 0xF2C230);  // 黄机头
                s.Box(new V3(0.27f, 0, 0.055f), new V3(0.12f, 0.035f, 0.03f), 0x3E8ED8);   // 座舱盖
                s.Box(new V3(0.12f, 0, 0.03f), new V3(0.09f, 0.95f, 0.01f), 0xF4F1E6);     // 长直主翼
                s.Box(new V3(0.1f, 0.92f, 0.05f), new V3(0.07f, 0.03f, 0.03f), 0xF2C230);  // 翼梢
                s.Box(new V3(0.1f, -0.92f, 0.05f), new V3(0.07f, 0.03f, 0.03f), 0xF2C230);
                s.Box(new V3(-0.4f, 0, 0.14f), new V3(0.06f, 0.012f, 0.12f), 0xF4F1E6);    // 垂尾
                s.Box(new V3(-0.42f, 0, 0.26f), new V3(0.06f, 0.2f, 0.01f), 0xF2C230);     // T 型平尾
            });
            var fighter = BoxMesh(s =>
            {
                s.Box(new V3(0, 0, 0), new V3(0.5f, 0.075f, 0.075f), 0xDDE1E6);
                s.Box(new V3(0.56f, 0, 0), new V3(0.07f, 0.05f, 0.05f), 0xE8453C);
                s.Box(new V3(0.2f, 0, 0.09f), new V3(0.13f, 0.05f, 0.045f), 0x46B6FF);
                s.Box(new V3(-0.02f, 0, -0.01f), new V3(0.17f, 0.5f, 0.016f), 0xB9C0C9);
                s.Box(new V3(-0.05f, 0.47f, 0), new V3(0.1f, 0.035f, 0.025f), 0xE8453C);
                s.Box(new V3(-0.05f, -0.47f, 0), new V3(0.1f, 0.035f, 0.025f), 0xE8453C);
                s.Box(new V3(-0.43f, 0, 0.02f), new V3(0.07f, 0.21f, 0.013f), 0xB9C0C9);
                s.Box(new V3(-0.43f, 0.09f, 0.15f), new V3(0.075f, 0.013f, 0.13f), 0xE8453C);   // 双垂尾
                s.Box(new V3(-0.43f, -0.09f, 0.15f), new V3(0.075f, 0.013f, 0.13f), 0xE8453C);
                s.Box(new V3(-0.53f, 0, 0), new V3(0.025f, 0.055f, 0.055f), 0xFFB13B);
                s.Box(new V3(0.05f, 0.25f, -0.06f), new V3(0.12f, 0.025f, 0.025f), 0x5C636E);
                s.Box(new V3(0.05f, -0.25f, -0.06f), new V3(0.12f, 0.025f, 0.025f), 0x5C636E);
            });
            _crafts = new[]
            {
                new Craft { Name = "滑翔机", Tag = "glider", Mesh = glider, Desc = "慢速、转弯灵活，适合在模型里慢慢逛",
                            Speed = Math.Max(9, Cruise * 0.55f), Turn = 1.4f, Climb = 1.0f, FireCd = 0.3f, MissileSpeed = Math.Max(60, Cruise * 2.6f) },
                new Craft { Name = "歼击机", Tag = "fighter", Mesh = fighter, Desc = "速度快、火力猛，转弯半径大",
                            Speed = Cruise, Turn = 1.05f, Climb = 0.9f, FireCd = 0.22f, MissileSpeed = Math.Max(80, Cruise * 3.2f) },
            };
        }

        void BuildGrid()
        {
            GMin = S.Min - new V3(1, 1, 1);
            var size = (S.Max + new V3(1, 1, 1)) - GMin;
            GX = Math.Max(1, Math.Min(48, (int)(size.X / Math.Max(4, Blast)))); GY = Math.Max(1, Math.Min(48, (int)(size.Y / Math.Max(4, Blast)))); GZ = Math.Max(1, Math.Min(16, (int)(size.Z / Math.Max(3, Blast))));
            GCell = new V3(size.X / GX, size.Y / GY, size.Z / GZ);
            Grid = new List<int>[GX * GY * GZ];
            Stamp = new int[S.Elems.Count];
            for (int i = 0; i < S.Elems.Count; i++)
            {
                var e = S.Elems[i];
                Cells(e.Min, e.Max, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
                for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                        (Grid[(z * GY + y) * GX + x] ??= new List<int>()).Add(i);
            }
        }

        void Cells(V3 a, V3 b, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)
        {
            x0 = CI(a.X - GMin.X, GCell.X, GX); x1 = CI(b.X - GMin.X, GCell.X, GX);
            y0 = CI(a.Y - GMin.Y, GCell.Y, GY); y1 = CI(b.Y - GMin.Y, GCell.Y, GY);
            z0 = CI(a.Z - GMin.Z, GCell.Z, GZ); z1 = CI(b.Z - GMin.Z, GCell.Z, GZ);
        }
        static int CI(float v, float cell, int n) => Math.Max(0, Math.Min(n - 1, (int)(v / cell)));

        /// <summary>和 [a,b] 盒子相交的存活构件（每个只出一次）。</summary>
        IEnumerable<int> Query(V3 a, V3 b)
        {
            if (b.X < S.Min.X || a.X > S.Max.X || b.Y < S.Min.Y || a.Y > S.Max.Y || b.Z < S.Min.Z || a.Z > S.Max.Z || S.Elems.Count == 0) yield break;
            StampNo++;
            Cells(a, b, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
            for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) for (int z = z0; z <= z1; z++)
                    {
                        var list = Grid[(z * GY + y) * GX + x];
                        if (list == null) continue;
                        foreach (var i in list)
                        {
                            if (Stamp[i] == StampNo) continue;
                            Stamp[i] = StampNo;
                            var e = S.Elems[i];
                            if (e.State != ElemState.Alive) continue;
                            if (e.Max.X < a.X || e.Min.X > b.X || e.Max.Y < a.Y || e.Min.Y > b.Y || e.Max.Z < a.Z || e.Min.Z > b.Z) continue;
                            yield return i;
                        }
                    }
        }

        /// <summary>线段 p→q 打到哪个构件的哪个三角形（最近的）。</summary>
        bool RayHit(V3 p, V3 q, float pad, out float tHit, out int elem, Func<Elem, bool> only = null)
        {
            tHit = 1; elem = -1;
            var mn = new V3(Math.Min(p.X, q.X) - pad, Math.Min(p.Y, q.Y) - pad, Math.Min(p.Z, q.Z) - pad);
            var mx = new V3(Math.Max(p.X, q.X) + pad, Math.Max(p.Y, q.Y) + pad, Math.Max(p.Z, q.Z) + pad);
            var d = q - p;
            foreach (var i in Query(mn, mx).ToList())
            {
                var e = S.Elems[i];
                if (only != null && !only(e)) continue;
                for (int t = e.TStart; t < e.TStart + e.TCount; t++)
                {
                    if (S.TriDead[t]) continue;
                    int a = S.Tri[t * 3], b = S.Tri[t * 3 + 1], c = S.Tri[t * 3 + 2];
                    var v0 = new V3(S.VX[a], S.VY[a], S.VZ[a]);
                    var e1 = new V3(S.VX[b], S.VY[b], S.VZ[b]) - v0; var e2 = new V3(S.VX[c], S.VY[c], S.VZ[c]) - v0;
                    var h = V3.Cross(d, e2); float det = V3.Dot(e1, h);
                    if (Math.Abs(det) < 1e-9f) continue;
                    float f = 1 / det; var sv = p - v0; float u = f * V3.Dot(sv, h);
                    if (u < 0 || u > 1) continue;
                    var qv = V3.Cross(sv, e1); float v = f * V3.Dot(d, qv);
                    if (v < 0 || u + v > 1) continue;
                    float tt = f * V3.Dot(e2, qv);
                    if (tt >= 0 && tt < tHit) { tHit = tt; elem = i; }
                }
            }
            return elem >= 0;
        }

        // ================================================================ 开局
        void ResetFlight()
        {
            foreach (var e in S.Elems) { e.State = ElemState.Alive; e.Rot = M3.Identity; e.Offset = V3.Zero; e.Carved = false; e.Bounced = false; e.Gen = 0; e.RestT = 0; }
            Array.Clear(S.TriDead, 0, S.TriDead.Length);
            _moving.Clear(); _destroyed.Clear(); _missiles.Clear(); _resting.Clear(); _unsupported.Clear(); _piles.Clear();
            for (int i = 0; i < _parts.Length; i++) _parts[i].Life = 0;
            // 从用户三维视图的朝向飞进模型
            var dir = S.HasCam ? new V3(S.CamFwd.X, S.CamFwd.Y, 0) : new V3(1, 0.35f, 0);
            if (dir.Len < 0.1f) dir = new V3(1, 0, 0);
            dir = dir.Norm();
            _pos = dir * (-Rb * 0.85f) + new V3(0, 0, Math.Max(S.Max.Z * 1.25f + PlaneLen * 3, 35));
            _yaw = (float)Math.Atan2(dir.Y, dir.X); _pitch = -0.04f; _roll = 0; _speed = C.Speed;
            _cleared = 0; _allClear = false; _chainKills = 0;
            _outT = 0; _flyTime = 0; _shots = 0; _kills = 0; _chaseInit = false; _deathReason = "";
        }

        V3 Fwd => new V3((float)(Math.Cos(_pitch) * Math.Cos(_yaw)), (float)(Math.Cos(_pitch) * Math.Sin(_yaw)), (float)Math.Sin(_pitch));
        void Basis(out V3 f, out V3 left, out V3 up)
        {
            f = Fwd;
            var l0 = new V3(-(float)Math.Sin(_yaw), (float)Math.Cos(_yaw), 0);
            var u0 = V3.Cross(f, l0).Norm();
            float c = (float)Math.Cos(_roll), s = (float)Math.Sin(_roll);
            left = l0 * c + u0 * s; up = u0 * c - l0 * s;
        }

        // ================================================================ 每帧
        public void Tick(float dt)
        {
            _t += dt; _phaseT += dt;
            Pump();
            if (Pressed(Keys.Escape)) Quit = true;
            switch (_phase)
            {
                case Phase.Bit:
                    if (_pingSentT < 0 && L.Connected) Ping();
                    float bitDone = 0.16f * (S.Bits.Count + 2) + 0.6f;
                    bool pongOk = _pongs > 0 || !L.Connected || _phaseT > bitDone + 2.5f;
                    if (Pressed(Keys.Enter) || Pressed(Keys.Space) || (!_bitFail && pongOk && _phaseT > bitDone + 0.9f)) Go(Phase.Title);
                    break;
                case Phase.Title:
                    if (_phaseT >= 3f || Pressed(Keys.Enter) || Pressed(Keys.J)) Go(Phase.Select);
                    break;
                case Phase.Select:
                    if (Pressed(Keys.A) || Pressed(Keys.Left)) _pick = (_pick + _crafts.Length - 1) % _crafts.Length;
                    if (Pressed(Keys.D) || Pressed(Keys.Right)) _pick = (_pick + 1) % _crafts.Length;
                    if (_phaseT > 0.25f && (Pressed(Keys.Enter) || Pressed(Keys.J) || Pressed(Keys.Space)))
                    {
                        C = _crafts[_pick]; ResetFlight(); Go(Phase.Fly);
                        Feed("WASD 操纵 · J 发射导弹 · 空格 切换座舱", 0xFFE066);
                    }
                    break;
                case Phase.Fly:
                    Fly(dt);
                    break;
                case Phase.Dead:
                    if (Pressed(Keys.R)) { ResetFlight(); Go(Phase.Fly); Sfx.Play(Sfx.Boot); }
                    if (Pressed(Keys.C)) Go(Phase.Select);
                    break;
            }
            _chainLeft = 6;
            if (_phase == Phase.Fly || _phase == Phase.Dead) { UpdateMissiles(dt); UpdateSupport(); UpdateMoving(dt); }
            if (_chainKills > 0 && _t - _chainFeedT > 0.8f) { Feed($"连锁爆炸 +{_chainKills}", 0xFFB13B); _chainKills = 0; _chainFeedT = _t; }
            UpdateParts(dt);
            if (_phase != Phase.Bit && L.Connected && _t >= _nextPing && _pingSentT < 0) Ping();
            Draw();
            _pressed.Clear();
        }

        void Go(Phase p) { _phase = p; _phaseT = 0; if (p == Phase.Title) Sfx.Play(Sfx.Jingle); }

        void Fly(float dt)
        {
            _flyTime += dt;
            float turn = (Held(Keys.A) ? 1 : 0) - (Held(Keys.D) ? 1 : 0);
            float climb = (Held(Keys.W) ? 1 : 0) - (Held(Keys.S) ? 1 : 0);
            _yaw += turn * C.Turn * dt;
            _pitch = Clamp(_pitch + climb * C.Climb * dt, -1.25f, 1.25f);
            _roll += (-turn * 0.62f - _roll) * Math.Min(1, dt * 5);
            _boosting = Held(Keys.ShiftKey) || Held(Keys.LShiftKey) || Held(Keys.RShiftKey);
            float target = C.Speed * (_boosting ? 1.6f : 1);
            _speed += (target - _speed) * Math.Min(1, dt * 2);
            if (Pressed(Keys.Space)) { _cockpit = !_cockpit; Feed(_cockpit ? "座舱视角" : "追尾视角", 0x9FE8FF); }

            _fireCd -= dt;
            if (Held(Keys.J) && _fireCd <= 0)
            {
                Basis(out var f, out var left, out var up);
                _side = _side == 1 ? -1 : 1;
                var start = _pos + f * PlaneLen * 0.3f + left * (PlaneLen * 0.25f * _side) - up * PlaneLen * 0.06f;
                // 射程跟着地图走：大场地也能打到对面
                _missiles.Add(new Missile { Pos = start, Vel = f * (_speed + C.MissileSpeed), Life = Clamp(Rb * 1.2f / (_speed + C.MissileSpeed), 3.2f, 9f) });
                _fireCd = C.FireCd; _shots++;
                Sfx.Play(Sfx.Launch);
            }

            var prev = _pos;
            _pos += Fwd * _speed * dt;
            float r = PlaneLen * 0.3f;
            if (_pos.Z < r * 0.5f) { Crash("撞地坠毁"); return; }
            if (RayHit(prev, _pos + Fwd * r, r * 0.5f, out _, out _)) { Crash("撞上构件坠毁"); Explode(_pos, 1.6f, true); return; }
            bool outside = Math.Abs(_pos.X) > Rb || Math.Abs(_pos.Y) > Rb || _pos.Z > Ceiling;
            if (outside) { _outT += dt; if (_outT > 5) { Crash("脱离战区坠毁"); return; } }
            else _outT = 0;
            if (Rnd.NextDouble() < (_boosting ? 1 : 0.5)) Spawn(_pos - Fwd * PlaneLen * 0.6f, Fwd * (-_speed * 0.05f), 0.18f, PlaneLen * (_boosting ? 0.08f : 0.05f), 0xFFB13B, 0);
        }

        void Crash(string why)
        {
            _deathReason = why;
            Explode(_pos, 2.2f, false);
            for (int i = 0; i < 40; i++) Spawn(_pos, RandDir() * (Cruise * 0.4f), 3f, PlaneLen * 0.1f, i % 3 == 0 ? 0xE8453C : 0xB9C0C9, 1);
            Sfx.Play(Sfx.Crash);
            Go(Phase.Dead);
        }

        void UpdateMissiles(float dt)
        {
            for (int i = _missiles.Count - 1; i >= 0; i--)
            {
                var m = _missiles[i];
                var prev = m.Pos;
                m.Pos += m.Vel * dt; m.Life -= dt; m.Age += dt;
                if (m.Age > 0.2f) Spawn(m.Pos, V3.Zero, 0.6f, PlaneLen * 0.07f, 0xF0F0F0, 2);   // 刚出膛不冒烟，免得糊住座舱
                bool hit = false;
                if (RayHit(prev, m.Pos, 0, out float th, out _)) { m.Pos = prev + (m.Pos - prev) * th; hit = true; }
                else if (m.Age > 0.15f && NearAlive(m.Pos, Blast * 0.45f)) hit = true;   // 近炸引信：擦着细管道也会炸
                else if (m.Pos.Z <= 0) { m.Pos = new V3(m.Pos.X, m.Pos.Y, 0.2f); hit = true; }
                if (hit) { Explode(m.Pos, 1, true); _missiles.RemoveAt(i); continue; }
                if (m.Life <= 0) { _missiles.RemoveAt(i); continue; }
                _missiles[i] = m;
            }
        }

        /// <summary>爆炸：半径内的中小构件整块崩飞掉落，外圈延迟掉落；大构件（墙、楼板、地形）被炸出洞。</summary>
        void Explode(V3 p, float scale, bool sound, int gen = 0)
        {
            bool chain = gen > 0;
            float R = Blast * scale;
            if (sound) Sfx.Play(Sfx.Boom);
            for (int i = 0; i < 60; i++)
            {
                var v = RandDir() * (float)(Rnd.NextDouble() * R * 2.2);
                int c = i % 4 == 0 ? 0xFFFFFF : i % 4 == 1 ? 0xFFE066 : i % 4 == 2 ? 0xFF9A2E : 0xE8453C;
                Spawn(p + RandDir() * (R * 0.2f), v, 0.5f + (float)Rnd.NextDouble() * 0.5f, R * 0.22f, c, 0);
            }
            for (int i = 0; i < 14; i++) Spawn(p, RandDir() * R * 0.6f + new V3(0, 0, R * 0.5f), 2f + (float)Rnd.NextDouble(), R * 0.35f, 0x5A5A5A, 2);
            float outer = R * 1.35f;   // 整块炸飞的范围（原 1.8 太大，一发带走一片）
            int newKills = 0;
            foreach (var i in Query(p - new V3(outer, outer, outer), p + new V3(outer, outer, outer)).ToList())
            {
                var e = S.Elems[i];
                if (e.Static) continue;
                float dist = BoxDist(p, e.Min, e.Max);
                if (dist > outer) continue;
                if (e.Ground)
                {
                    // 大构件：把爆心附近的三角形炸没，碎片继承原色
                    int carved = 0;
                    for (int t = e.TStart; t < e.TStart + e.TCount; t++)
                    {
                        if (S.TriDead[t]) continue;
                        int a = S.Tri[t * 3], b = S.Tri[t * 3 + 1], c = S.Tri[t * 3 + 2];
                        var cen = new V3((S.VX[a] + S.VX[b] + S.VX[c]) / 3, (S.VY[a] + S.VY[b] + S.VY[c]) / 3, (S.VZ[a] + S.VZ[b] + S.VZ[c]) / 3);
                        if ((cen - p).Len > R) continue;
                        S.TriDead[t] = true; carved++;
                        if (carved < 30) Spawn(cen, (cen - p).Norm() * (R * 1.5f) + new V3(0, 0, R), 2.5f, R * 0.12f, (int)S.TriColor[t], 1);
                    }
                    if (carved > 0 && !e.Carved) { e.Carved = true; MarkKill(e, i); }
                    continue;
                }
                var away = (e.Center - p); away = new V3(away.X, away.Y, Math.Max(0, away.Z));
                float k = dist < R ? 1.6f : 0.6f;
                e.Gen = (byte)(gen + 1);
                StartFall(e, i, dist < R ? 0 : (float)Rnd.NextDouble() * 0.45f,
                          away.Norm() * (R * k * (0.6f + (float)Rnd.NextDouble())) + new V3(0, 0, R * k * 0.8f),
                          (float)(1 + Rnd.NextDouble() * 3.5) * (dist < R ? 1 : 0.5f));
                newKills++;
                for (int j = 0; j < Math.Min(10, e.TCount); j++)
                {
                    int t = e.TStart + Rnd.Next(e.TCount);
                    Spawn(e.Center, RandDir() * (R * 1.2f) + new V3(0, 0, R), 2f, Math.Min(e.Radius * 0.3f, R * 0.15f), (int)S.TriColor[t], 1);
                }
            }
            if (newKills > 0 && _phase == Phase.Fly)
            {
                if (chain) _chainKills += newKills; else Feed($"击毁 {newKills} 个构件", 0xFF9A2E);
                if (!_allClear && _total > 0 && _cleared >= _total) { _allClear = true; Feed("全部清场！继续乱飞吧", 0xFFE066); Sfx.Play(Sfx.Jingle); }
            }
        }

        void MarkKill(Elem e, int index)
        {
            // Revit 构件按 ElementId 去重；靶子城（id=0）按序号
            if (_destroyed.Add(e.Id > 0 ? e.Id : -1 - index)) { _kills++; if (!e.Ground && !e.Static) _cleared++; }
        }

        /// <summary>构件开始掉：先往下打一条射线找接住它的东西（下面的构件或地形），落到那儿。</summary>
        void StartFall(Elem e, int index, float delay, V3 vel, float angVel)
        {
            e.State = ElemState.Falling;            // 先改状态，射线就不会打到自己
            e.Delay = delay; e.Vel = vel; e.AngAxis = RandDir(); e.AngVel = angVel; e.Bounced = false;
            float half = Math.Min(e.Radius * 0.5f, (e.Max.Z - e.Min.Z) / 2 + 0.3f);
            var top = new V3(e.Center.X, e.Center.Y, e.Min.Z - 0.05f);
            e.LandZ = RayHit(top, new V3(top.X, top.Y, -1), 0, out float th, out _) ? top.Z + (-1 - top.Z) * th : 0;
            e.LandZ += half;
            _moving.Add(e);
            if (e.Gen <= 1) _unsupported.Enqueue(e);   // 只有导弹直接打掉的才会让上面的东西塌，塌下来的不再往上传
            MarkKill(e, index);
        }

        /// <summary>(x,y) 处地面的高度：只认地形/道路/大片铺装（没炸穿的部分），都没有就是模型底 0。</summary>
        float GroundZ(float x, float y)
        {
            var top = new V3(x, y, Ceiling); var bot = new V3(x, y, -2);
            return RayHit(top, bot, 0, out float th, out _, e => e.Ground) ? top.Z + (bot.Z - top.Z) * th : 0;
        }

        /// <summary>重力：被炸掉的构件上面「坐着」的东西（楼板上的、梁上的）没了支撑，过一会儿跟着塌。每帧限量。</summary>
        void UpdateSupport()
        {
            for (int n = 0; n < 30 && _unsupported.Count > 0; n++)
            {
                var b = _unsupported.Dequeue();
                if (b.Radius > Rb * 0.5f) continue;   // 特别大的（整片场地）不当支撑算
                var lo = new V3(b.Min.X, b.Min.Y, b.Max.Z - 0.4f); var hi = new V3(b.Max.X, b.Max.Y, b.Max.Z + 0.8f);
                foreach (var i in Query(lo, hi).ToList())
                {
                    var e = S.Elems[i];
                    if (e.Static || e.Ground || e.Min.Z < b.Max.Z - 0.4f) continue;   // 只要「坐在上面」的
                    if (e.Center.X < b.Min.X || e.Center.X > b.Max.X || e.Center.Y < b.Min.Y || e.Center.Y > b.Max.Y) continue;
                    e.Gen = 2;
                    StartFall(e, i, 0.3f + (float)Rnd.NextDouble() * 0.6f, new V3(0, 0, -1), (float)Rnd.NextDouble() * 0.8f);
                    if (_phase == Phase.Fly) _chainKills++;
                }
            }
        }

        void UpdateMoving(float dt)
        {
            float g = Math.Max(9.8f, Blast * 3.5f);
            for (int i = _moving.Count - 1; i >= 0; i--)
            {
                var e = _moving[i];
                if (e.State != ElemState.Falling) { _moving.RemoveAt(i); continue; }
                if (e.Delay > 0) { e.Delay -= dt; continue; }
                e.Vel = new V3(e.Vel.X * (1 - dt * 0.3f), e.Vel.Y * (1 - dt * 0.3f), e.Vel.Z - g * dt);
                e.Offset += e.Vel * dt;
                e.Rot = M3.AxisAngle(e.AngAxis, e.AngVel * dt) * e.Rot;
                if (e.Center.Z + e.Offset.Z < e.LandZ && e.Vel.Z < 0)
                {
                    e.Offset = new V3(e.Offset.X, e.Offset.Y, e.LandZ - e.Center.Z);
                    if (!e.Bounced && e.Vel.Z < -4)
                    {
                        // 弹一下、打着滚，再躺平
                        e.Bounced = true;
                        e.Vel = new V3(e.Vel.X * 0.45f, e.Vel.Y * 0.45f, -e.Vel.Z * 0.3f);
                        e.AngVel *= 0.5f;
                        for (int j = 0; j < 3; j++) Spawn(e.Center + e.Offset, RandDir() * 2 + new V3(0, 0, 2), 1.2f, Math.Min(e.Radius * 0.4f, Blast * 0.25f), 0x8A8276, 2);
                        continue;
                    }
                    e.State = ElemState.Rubble; e.RestT = 0;
                    // 连锁：落地有几率再炸一下，管网密的地方能一路炸过去（每帧限量，防止卡顿）
                    if (e.Gen == 1 && _chainLeft > 0 && Rnd.NextDouble() < 0.2) { _chainLeft--; Explode(e.Center + e.Offset, 0.55f, Rnd.NextDouble() < 0.15, 1); }
                    for (int j = 0; j < 5; j++) Spawn(e.Center + e.Offset, RandDir() * 3 + new V3(0, 0, 4), 1.5f, Math.Min(e.Radius * 0.5f, Blast * 0.3f), 0x8A8276, 2);
                    _moving.RemoveAt(i);
                    _resting.Add(e);
                }
            }
            // 躺够 2~3.5 秒：碎块散成粉末，留下一个像素土堆（颜色取构件本身的颜色，偏灰）
            for (int i = _resting.Count - 1; i >= 0; i--)
            {
                var e = _resting[i];
                if (e.State != ElemState.Rubble) { _resting.RemoveAt(i); continue; }
                e.RestT += dt;
                if (e.RestT < 2f + (e.Id & 7) * 0.2f) continue;
                e.State = ElemState.Gone;
                _resting.RemoveAt(i);
                var pos = e.Center + e.Offset;
                uint c = S.TriColor[e.TStart] & 0xFFFFFF;
                uint grey = Scene.Pack((((c >> 16) & 255) + 140) / 2f, (((c >> 8) & 255) + 132) / 2f, ((c & 255) + 120) / 2f);
                float pr = Clamp(e.Radius * 0.45f, 0.4f, Blast * 0.6f);
                var col = new uint[PT.Length / 3];
                for (int t = 0; t < col.Length; t++) col[t] = Scene.Shade(grey, t >= 8 ? 1f : (t / 2) % 2 == 0 ? 0.8f : 0.62f);
                _piles.Add(new Pile { Pos = new V3(pos.X, pos.Y, GroundZ(pos.X, pos.Y)), R = pr, H = pr * 0.55f, Col = col });
                if (_piles.Count > 2500) _piles.RemoveAt(0);
                for (int j = 0; j < 6; j++) Spawn(pos, RandDir() * 1.5f + new V3(0, 0, 1.5f), 1.4f, Math.Min(e.Radius * 0.35f, Blast * 0.25f), (int)grey, 2);
            }
        }

        // ================================================================ 粒子
        void Spawn(V3 p, V3 v, float life, float size, int color, byte kind)
        {
            ref var q = ref _parts[_partNext]; _partNext = (_partNext + 1) % _parts.Length;
            q.Pos = p; q.Vel = v; q.Life = q.Max = life; q.Size = size; q.Color = color; q.Kind = kind;
        }

        void UpdateParts(float dt)
        {
            float g = Math.Max(9.8f, Blast * 3.5f);
            for (int i = 0; i < _parts.Length; i++)
            {
                ref var q = ref _parts[i];
                if (q.Life <= 0) continue;
                q.Life -= dt;
                if (q.Kind == 1) { q.Vel = new V3(q.Vel.X, q.Vel.Y, q.Vel.Z - g * dt); if (q.Pos.Z < 0) { q.Pos = new V3(q.Pos.X, q.Pos.Y, 0); q.Vel = q.Vel * 0.3f; } }
                else if (q.Kind == 2) { q.Vel = q.Vel * (1 - dt); q.Size += dt * Blast * 0.15f; }
                else q.Vel = q.Vel * (1 - dt * 3);
                q.Pos += q.Vel * dt;
            }
        }

        V3 RandDir()
        {
            while (true)
            {
                var v = new V3((float)Rnd.NextDouble() * 2 - 1, (float)Rnd.NextDouble() * 2 - 1, (float)Rnd.NextDouble() * 2 - 1);
                float l = v.Len; if (l > 0.05f && l <= 1) return v * (1 / l);
            }
        }

        static float BoxDist(V3 p, V3 a, V3 b)
        {
            float dx = Math.Max(0, Math.Max(a.X - p.X, p.X - b.X)), dy = Math.Max(0, Math.Max(a.Y - p.Y, p.Y - b.Y)), dz = Math.Max(0, Math.Max(a.Z - p.Z, p.Z - b.Z));
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        static float Clamp(float v, float a, float b) => v < a ? a : v > b ? b : v;

        // ================================================================ Revit 往返
        void Ping()
        {
            _pingSentT = _t;
            L.Send("PING " + DateTime.UtcNow.Ticks);
        }

        void Pump()
        {
            while (L.TryReceive(out var line))
            {
                if (line.StartsWith("PONG "))
                {
                    var parts = line.Split(new[] { ' ' }, 4);
                    if (long.TryParse(parts[1], out var ticks)) _pingMs = (DateTime.UtcNow.Ticks - ticks) / 10000.0;
                    _pongs++; _pingSentT = -1; _nextPing = _t + 4;
                    _pongInfo = $"Revit 主线程 #{(parts.Length > 2 ? parts[2] : "?")} · {(parts.Length > 3 ? parts[3] : "")}";
                }
                else if (line.StartsWith("ERR ")) { Feed("Revit：" + line.Substring(4), 0xFF5555); _pingSentT = -1; _nextPing = _t + 6; }
            }
            if (_pingSentT >= 0 && _t - _pingSentT > 8) { _pingSentT = -1; _nextPing = _t + 4; Feed("Revit 没有应答 PING（忙？）", 0xFFB13B); }
        }

        void Feed(string s, int color) { _feed.Add((s, color, _t)); if (_feed.Count > 4) _feed.RemoveAt(0); }

        // ================================================================ 画
        public void Present(System.Drawing.Graphics g, int w, int h) => Rd.Present(g, w, h);

        void Draw()
        {
            if (_phase == Phase.Bit) { DrawBit(); return; }

            Cam cam; float fov = 72;
            Basis(out var f, out var left, out var up);
            if (_phase == Phase.Title || _phase == Phase.Select)
            {
                // 标题 / 选机：绕模型慢慢转
                float a = _t * 0.25f, rr = Math.Max((S.Max - S.Min).Len * 0.75f, 60);
                var eye = new V3((float)Math.Cos(a) * rr, (float)Math.Sin(a) * rr, Math.Max(S.Max.Z * 1.3f, 25) + rr * 0.25f);
                cam = Cam.LookDir(eye, new V3(0, 0, S.Max.Z * 0.35f) - eye, V3.UnitZ);
            }
            else if (_phase == Phase.Dead)
            {
                float a = _phaseT * 0.35f + _yaw + 2.4f, rr = PlaneLen * 7 + _phaseT * 2;
                var eye = _pos + new V3((float)Math.Cos(a) * rr, (float)Math.Sin(a) * rr, PlaneLen * 3);
                if (eye.Z < 2) eye = new V3(eye.X, eye.Y, 2);
                cam = Cam.LookDir(eye, _pos - eye, V3.UnitZ);
            }
            else if (_cockpit)
            {
                cam = new Cam { Pos = _pos + up * (PlaneLen * 0.12f) + f * (PlaneLen * 0.2f), F = f, R = -left, U = up };
                fov = 82;
            }
            else
            {
                var want = _pos - f * (PlaneLen * 2.6f) + new V3(0, 0, PlaneLen * 0.75f);
                if (!_chaseInit) { _chasePos = want; _chaseInit = true; }
                _chasePos = V3.Lerp(_chasePos, want, 0.18f);
                cam = Cam.LookDir(_chasePos, (_pos + f * PlaneLen * 3) - _chasePos, V3.UnitZ, -_roll * 0.35f);
            }

            float far = Rb * 3.2f + Ceiling;
            if (_phase == Phase.Select) { DrawHangar(cam); return; }
            Rd.Begin(cam, fov, far);
            Rd.AddTris(_ground.VX, _ground.VY, _ground.VZ, _ground.Tri, _ground.Col, null, 0, _ground.VX.Length, 0, _ground.Tri.Length / 3, false, M3.Identity, V3.Zero, V3.Zero);
            // 模型：逐构件视锥剔除，屏幕上小于 1 像素的跳过
            for (int i = 0; i < S.Elems.Count; i++)
            {
                var e = S.Elems[i];
                if (e.State == ElemState.Gone) continue;
                bool xf = e.State != ElemState.Alive;
                var c = xf ? e.Center + e.Offset : e.Center;
                if (!Rd.Visible(c, e.Radius, out float pr) || pr < 0.6f) continue;
                Rd.AddTris(_model.VX, _model.VY, _model.VZ, _model.Tri, _model.Col, S.TriDead, e.VStart, e.VCount, e.TStart, e.TCount,
                    xf, e.Rot, e.Center, e.Offset, e.State == ElemState.Rubble ? 0.55f : 1f);
            }
            foreach (var pl in _piles)
            {
                if (!Rd.Visible(pl.Pos, pl.R * 1.5f, out float ppr) || ppr < 0.6f) continue;
                var prot = M3.FromAxes(new V3(pl.R, 0, 0), new V3(0, pl.R, 0), new V3(0, 0, pl.H));
                Rd.AddTris(PX, PY, PZ, PT, pl.Col, null, 0, 9, 0, PT.Length / 3, true, prot, V3.Zero, pl.Pos);
            }
            if (_phase == Phase.Fly && !_cockpit)
            {
                var rot = M3.FromAxes(f * PlaneLen, left * PlaneLen, up * PlaneLen);
                Rd.AddTris(C.Mesh.VX, C.Mesh.VY, C.Mesh.VZ, C.Mesh.Tri, C.Mesh.Col, null, 0, C.Mesh.VX.Length, 0, C.Mesh.Tri.Length / 3, true, rot, V3.Zero, _pos);
            }
            Rd.Raster();
            foreach (var m in _missiles) Rd.Particle(m.Pos, PlaneLen * 0.09f, 0xFF4040, 2);
            for (int i = 0; i < _parts.Length; i++)
            {
                ref var q = ref _parts[i];
                if (q.Life <= 0) continue;
                float k = q.Life / q.Max; int col = q.Color;
                if (q.Kind == 0) col = k > 0.75f ? 0xFFFFFF : k > 0.5f ? 0xFFE066 : k > 0.28f ? 0xFF9A2E : k > 0.12f ? 0xC8392E : 0x4A4A4A;
                else if (q.Kind == 2) col = k > 0.6f ? q.Color : k > 0.3f ? 0xB8B8B8 : 0x8C8C8C;
                Rd.Particle(q.Pos, q.Size * (q.Kind == 0 ? 0.6f + (1 - k) : 1), col);
            }

            if (_phase == Phase.Title) DrawTitle();
            else if (_phase == Phase.Select) DrawSelect();
            else DrawHud(f);
            if (_phase == Phase.Dead) DrawDead();
        }

        // ---------------------------------------------------------------- BIT 自检屏（绿色 CRT）
        void DrawBit()
        {
            Rd.Rect(0, 0, Renderer.W, Renderer.H, 0x031208);
            int green = 0x3DFF7A, dim = 0x1E8C45, red = 0xFF4D4D, amber = 0xFFC531;
            var head = S.Demo ? "THL.HOST BIT CHECK ... [DEMO | 未连接 REVIT]" : $"THL.HOST BIT CHECK ... [REVIT {S.RevitYear} | {S.Build.ToUpper()}]";
            Rd.Text(8, 6, head, green);
            int y = 24; float per = 0.16f;
            int shown = (int)(_phaseT / per);
            var lines = new List<(string name, string st, int c, string detail)>();
            foreach (var b in S.Bits)
                lines.Add((b.Name, b.Status == 0 ? "PASS" : b.Status == 1 ? "WARN" : "FAIL", b.Status == 0 ? green : b.Status == 1 ? amber : red, b.Detail));
            string ev = !L.Connected ? "N/A" : _pongs > 0 ? "PASS" : _pingSentT >= 0 ? "WAIT" : "....";
            lines.Add(("EXTERNAL EVENT PING", ev, ev == "PASS" ? green : ev == "N/A" ? amber : dim,
                _pongs > 0 ? $"往返 {_pingMs:0} ms · {_pongInfo}" : L.Connected ? "管道已连接，等 Revit 主线程应答…" : "没有连上 Revit 管道"));
            for (int i = 0; i < lines.Count && i < shown; i++)
            {
                var (name, st, c, detail) = lines[i];
                string row = "> " + name + " ";
                while (Rd.TextWidth(row) < 260) row += ".";
                Rd.Text(8, y, row + " " + st, c);
                Rd.Text(20, y + 11, Fit(detail, Renderer.W - 28), dim);
                y += 22;
                if (y > Renderer.H - 30) break;
            }
            if (shown > lines.Count)
            {
                int fails = S.Bits.Count(b => b.Status == 2);
                if (fails > 0) Rd.Text(8, Renderer.H - 18, $">>> {fails} 项失败（详情见上，日志 egg.log）· 回车继续", red);
                else if ((int)(_t * 3) % 2 == 0) Rd.Text(8, Renderer.H - 18, ">>> ALL SYSTEMS GREEN. WEAPONS FREE.", green);
            }
            for (int yy = 0; yy < Renderer.H; yy += 2) for (int x = 0; x < Renderer.W; x++) { int i = yy * Renderer.W + x; Rd.Color[i] = (Rd.Color[i] >> 1) & 0x7F7F7F; }
        }

        string Fit(string s, int width)
        {
            if (Rd.TextWidth(s) <= width) return s;
            while (s.Length > 0 && Rd.TextWidth(s + "…") > width) s = s.Substring(0, s.Length - 1);
            return s + "…";
        }

        void Center(int y, string s, int color, int scale = 1, int shadow = 0x1B1F3A) => Rd.Text((Renderer.W - Rd.TextWidth(s, scale)) / 2, y, s, color, scale, shadow);

        // ---------------------------------------------------------------- 标题
        void DrawTitle()
        {
            const string t = "天河落";
            int sc = 5, tw = Rd.TextWidth(t, sc);
            int x = (Renderer.W - tw) / 2, y = 52;
            float k = Math.Min(1, _phaseT / 0.4f);
            y = (int)(-70 + (y + 70) * (1 - (1 - k) * (1 - k)));
            Rd.Text(x + 4, y + 4, t, 0x1B1F3A, sc);
            Rd.Text(x, y, t, 0xFFD23F, sc);
            for (int yy = y + 6 * sc; yy < y + 12 * sc; yy++) for (int xx = x; xx < x + tw; xx++) if ((uint)yy < Renderer.H && (uint)xx < Renderer.W && Rd.Color[yy * Renderer.W + xx] == 0xFFD23F) Rd.Color[yy * Renderer.W + xx] = 0xFF8A1F;
            Center(y + 66, "PIXEL AIR STRIKE · 像素空战", 0xFFFFFF);
            Center(y + 82, Fit(S.Demo ? "演示场景" : $"{S.DocTitle} · {S.ViewName}", 440), 0xD8E6FF);
            int n = 3 - (int)_phaseT;
            if (n >= 1) Center(190, n.ToString(), 0xFFFFFF, 3);
        }

        // ---------------------------------------------------------------- 选座机
        /// <summary>选机画面：不画模型，像素机库背景（深蓝渐变 + 星点 + 透视地板格 + 聚光圈），飞机居中慢慢转。</summary>
        void DrawHangar(Cam cam)
        {
            int W = Renderer.W, H = Renderer.H, horizon = 150;
            Rd.Begin(cam, 60, 1000);
            var col = Rd.Color;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int c;
                    if (y < horizon)
                    {
                        // 天空：4 档色带，带棋盘抖动过渡
                        float k = y / (float)horizon * 4; int band = (int)k; bool dith = k - band > 0.5f && ((x + y) & 1) == 0;
                        int[] sky = { 0x0B1026, 0x131C3D, 0x1D2A55, 0x2A3B6E, 0x3A4F86 };
                        c = sky[Math.Min(4, band + (dith ? 1 : 0))];
                        int h = (x * 73856093) ^ (y * 19349663);
                        if ((h & 1023) == 7 && y < horizon - 30) c = ((h >> 10) & 1) == 0 ? 0xFFFFFF : 0x9FE8FF;   // 星
                    }
                    else
                    {
                        // 地板：透视网格
                        // 地板深度 z = 1/d；一个像素在地板上的宽度当线宽，太密（近地平线）就不画线，免得出摩尔纹
                        float d = (y - horizon + 1) / (float)(H - horizon), z = 1 / d;
                        float xw = (x - W / 2f) * z / 40f, zw = z * 3 - _t * 2;
                        float px = z / 40f, pz = 3 * z * z / (H - horizon);
                        bool line = (px < 0.35f && Math.Abs(xw - (float)Math.Round(xw)) < px * 0.6f)
                                 || (pz < 0.35f && zw - (float)Math.Floor(zw) < pz);
                        c = line ? (d > 0.3f ? 0x2E7BD6 : 0x1D4E8C) : (d > 0.5f ? 0x0E1530 : 0x0B1026);
                    }
                    col[y * W + x] = c;
                }
            // 聚光圈
            for (int y = horizon + 8; y < horizon + 40; y++)
                for (int x = W / 2 - 110; x < W / 2 + 110; x++)
                {
                    float ex = (x - W / 2) / 110f, ey = (y - (horizon + 24)) / 16f;
                    if (ex * ex + ey * ey < 1 && ((x + y) & 1) == 0) col[y * W + x] = 0x3A4F86;
                }
            var cr = _crafts[_pick];
            float a = _t * 0.9f, s = 1;
            var pos = cam.Pos + cam.F * 2.9f + cam.U * 0.1f;
            var fx = new V3((float)Math.Cos(a), (float)Math.Sin(a), 0); var fy = new V3(-(float)Math.Sin(a), (float)Math.Cos(a), 0);
            var rot = M3.AxisAngle(cam.R, -0.4f) * M3.FromAxes(fx * s, fy * s, V3.UnitZ * s);
            Rd.AddTris(cr.Mesh.VX, cr.Mesh.VY, cr.Mesh.VZ, cr.Mesh.Tri, cr.Mesh.Col, null, 0, cr.Mesh.VX.Length, 0, cr.Mesh.Tri.Length / 3, true, rot, V3.Zero, pos);
            Rd.Raster();
            DrawSelect();
        }

        void DrawSelect()
        {
            int W = Renderer.W, H = Renderer.H;
            Center(10, "选择座机", 0xFFD23F, 2);
            bool blink = ((int)(_t * 3) & 1) == 0;
            Rd.Text(30, 110, "<", blink ? 0xFFFFFF : 0x9FA8B8, 3, 0x1B1F3A);
            Rd.Text(W - 48, 110, ">", blink ? 0xFFFFFF : 0x9FA8B8, 3, 0x1B1F3A);
            var c = _crafts[_pick];
            int py = H - 58;
            Rd.Rect(60, py, W - 120, 48, 0x0E121C);
            Rd.Rect(60, py, W - 120, 2, 0xFFD23F);
            Center(py + 7, c.Name, 0xFFD23F);
            Center(py + 21, c.Desc, 0xE6ECF5);
            Center(py + 35, "A / D 切换 · J 或 回车 起飞", blink ? 0xFFFFFF : 0x9FA8B8);
        }

        // ---------------------------------------------------------------- 飞行 HUD
        void DrawHud(V3 f)
        {
            int W = Renderer.W, H = Renderer.H;
            int hud = 0x7CFF9E, white = 0xFFFFFF, shadow = 0x10141C;
            if (_phase == Phase.Fly)
            {
                if (_cockpit) DrawCockpit();
                if (Rd.ToScreen(_pos + f * (Cruise * 3), out float sx, out float sy))
                {
                    int cx = (int)sx, cy = (int)sy;
                    Rd.Line(cx - 7, cy, cx - 3, cy, hud); Rd.Line(cx + 3, cy, cx + 7, cy, hud);
                    Rd.Line(cx, cy - 7, cx, cy - 3, hud); Rd.Line(cx, cy + 3, cx, cy + 7, hud); Rd.Px(cx, cy, hud);
                }
            }
            Rd.Shade(4, 4, 150, 42, shadow);
            Rd.Text(8, 6, $"ALT {_pos.Z,5:0} m   SPD {_speed,3:0}", hud);
            Rd.Text(8, 19, $"击毁 {_kills,-4} 导弹 {_shots}", white);
            DrawProgress(8, 48, 146);
            Rd.Text(8, 32, L.Connected ? (_pingMs >= 0 ? $"REVIT LINK {_pingMs:0} ms" : "REVIT LINK …") : "REVIT LINK —", L.Connected && _pingMs >= 0 ? hud : 0xFFC531);
            DrawRadar(36, H - 38, 30);
            if (_phase != Phase.Fly) return;
            string[] keys = { "W / S  抬头 / 低头", "A / D  左转 / 右转", "J      发射导弹", "空格   座舱/追尾视角", "Shift  加速", "Esc    退出" };
            int kw = 132, kx = W - kw - 4;
            Rd.Shade(kx, 4, kw, keys.Length * 13 + 6, shadow);
            for (int i = 0; i < keys.Length; i++) Rd.Text(kx + 5, 7 + i * 13, keys[i], i == 3 ? 0x9FE8FF : white);
            Rd.Text(kx + 5, keys.Length * 13 + 12, (_cockpit ? "[座舱视角]" : "[追尾视角]") + " " + C.Name, 0x9FE8FF, 1, shadow);
            int fy = _cockpit ? H - 62 : H - 16;
            for (int i = _feed.Count - 1; i >= 0; i--)
            {
                var (s, c, t0) = _feed[i];
                if (_t - t0 > 4) continue;
                Center(fy, s, c, 1, shadow); fy -= 13;
            }
            if (_outT > 0 && (int)(_t * 4) % 2 == 0) Center(70, $"警告：脱离战区！{5 - _outT:0.0} 秒内返回", 0xFF3B3B, 2, shadow);
        }

        int Pct => _total == 0 ? 100 : (int)(100L * Math.Min(_cleared, _total) / _total);

        /// <summary>清场进度条：像素格子，满了变绿。</summary>
        void DrawProgress(int x, int y, int w)
        {
            Rd.Shade(x - 4, y - 2, w + 8, 26, 0x10141C);
            Rd.Rect(x, y, w, 9, 0x1B1F3A);
            int fill = _total == 0 ? w : (int)((long)w * Math.Min(_cleared, _total) / _total);
            if (_cleared > 0 && fill < 1) fill = 1;
            Rd.Rect(x, y, fill, 9, _allClear ? 0x7CFF9E : 0xFF9A2E);
            for (int i = x + 6; i < x + w; i += 6) Rd.Rect(i, y, 1, 9, 0x10141C);
            Rd.Text(x + w + 6 > Renderer.W - 60 ? x : x + 2, y + 11, _allClear ? "全部清场！" : $"清场 {Pct}%  剩 {Math.Max(0, _total - _cleared)}", _allClear ? 0x7CFF9E : 0xFFE066, 1, 0x10141C);
        }

        /// <summary>附近有没有活着的（可炸的）构件 —— 导弹近炸引信用。</summary>
        bool NearAlive(V3 p, float r)
        {
            foreach (var i in Query(p - new V3(r, r, r), p + new V3(r, r, r)))
            {
                var e = S.Elems[i];
                if (!e.Static && !e.Ground) return true;
            }
            return false;
        }

        void DrawCockpit()
        {
            int W = Renderer.W, H = Renderer.H, frame = 0x2A2F3A, edge = 0x4A5263;
            for (int i = 0; i < 6; i++) { Rd.Line(0, 40 + i, 70, i, frame); Rd.Line(W - 1, 40 + i, W - 71, i, frame); }
            Rd.Rect(0, 0, W, 4, frame);
            int dy = H - 46;
            Rd.Rect(0, dy, W, 46, frame); Rd.Rect(0, dy, W, 2, edge);
            int cx = W / 2, cy = dy + 24;
            Rd.Rect(cx - 30, dy + 6, 60, 36, 0x3A69B8);
            float horizon = cy + _pitch * 40;
            for (int x = -30; x < 30; x++)
            {
                int hy = (int)(horizon + Math.Tan(-_roll) * x);
                for (int y = Math.Max(dy + 6, hy); y < dy + 42; y++) Rd.Px(cx + x, y, 0x7A5A32);
            }
            Rd.Line(cx - 12, cy, cx - 4, cy, 0xFFE066); Rd.Line(cx + 4, cy, cx + 12, cy, 0xFFE066); Rd.Px(cx, cy, 0xFFE066);
            Rd.Text(cx - 100, dy + 10, $"SPD {_speed:0}", 0x7CFF9E); Rd.Text(cx - 100, dy + 25, $"HDG {((450 - _yaw * 180 / Math.PI) % 360 + 360) % 360:000}", 0x7CFF9E);
            Rd.Text(cx + 42, dy + 10, $"ALT {_pos.Z:0}", 0x7CFF9E); Rd.Text(cx + 42, dy + 25, $"MSL {_shots}", 0x7CFF9E);
        }

        void DrawRadar(int cx, int cy, int r)
        {
            Rd.Shade(cx - r - 2, cy - r - 2, 2 * r + 5, 2 * r + 5, 0x0A1A10);
            Rd.Circle(cx, cy, r, 0x2E8C4E); Rd.Circle(cx, cy, r / 2, 0x1E5C34);
            float k = r / (Rb * 1.42f);
            int bx = (int)(Rb * k);
            Rd.Line(cx - bx, cy - bx, cx + bx, cy - bx, 0x3DFF7A); Rd.Line(cx + bx, cy - bx, cx + bx, cy + bx, 0x3DFF7A);
            Rd.Line(cx + bx, cy + bx, cx - bx, cy + bx, 0x3DFF7A); Rd.Line(cx - bx, cy + bx, cx - bx, cy - bx, 0x3DFF7A);
            int mx0 = cx + (int)(S.Min.X * k), mx1 = cx + (int)(S.Max.X * k), my0 = cy - (int)(S.Max.Y * k), my1 = cy - (int)(S.Min.Y * k);
            Rd.Shade(mx0, my0, Math.Max(1, mx1 - mx0), Math.Max(1, my1 - my0), 0x6C8C78);
            int px = cx + (int)(_pos.X * k), py = cy - (int)(_pos.Y * k);
            Rd.Line(px, py, px + (int)(Math.Cos(_yaw) * 6), py - (int)(Math.Sin(_yaw) * 6), 0xFFE066);
            Rd.Rect(px - 1, py - 1, 3, 3, 0xFFFFFF);
            foreach (var m in _missiles) Rd.Px(cx + (int)(m.Pos.X * k), cy - (int)(m.Pos.Y * k), 0xFF4040);
            // 剩得不多（≤200）时把还活着的构件标在雷达上，好找
            if (_total - _cleared <= 200 && !_allClear && ((int)(_t * 3) & 1) == 0)
                foreach (var e in S.Elems)
                    if (e.State == ElemState.Alive && !e.Ground && !e.Static) Rd.Px(cx + (int)(e.Center.X * k), cy - (int)(e.Center.Y * k), 0xFF5555);
        }

        void DrawDead()
        {
            if (_phaseT < 1.0f) return;
            int W = Renderer.W;
            Rd.Rect(60, 52, W - 120, 150, 0x0A0C12);
            Rd.Rect(60, 52, W - 120, 2, 0xFF3B3B); Rd.Rect(60, 200, W - 120, 2, 0xFF3B3B);
            Center(60, "坠  毁", 0xFF3B3B, 3, 0x200000);
            Center(100, "GAME OVER", 0xFFFFFF);
            Center(118, $"{_deathReason} · {C.Name} · 飞行 {_flyTime:0.0} 秒", 0xFFE066);
            Center(132, $"击毁构件 {_kills} 个 · 发射导弹 {_shots} 枚", 0xFFE066);
            Center(150, _allClear ? "全部清场！" : $"清场 {Pct}% · 还剩 {Math.Max(0, _total - _cleared)} 个", _allClear ? 0x7CFF9E : 0x9FE8FF);
            if ((int)(_t * 2) % 2 == 0) Center(178, "R 再来一局    C 换座机    Esc 退出", 0xFFFFFF);
        }
    }
}
