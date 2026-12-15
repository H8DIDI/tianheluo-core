using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace THL.Egg
{
    public struct V3
    {
        public float X, Y, Z;
        public V3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator -(V3 a) => new V3(-a.X, -a.Y, -a.Z);
        public static V3 operator *(V3 a, float s) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static V3 operator *(float s, V3 a) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static float Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public float Len => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public V3 Norm() { var l = Len; return l > 1e-9f ? this * (1f / l) : new V3(0, 0, 1); }
        public static V3 Lerp(V3 a, V3 b, float t) => a + (b - a) * t;
        public static readonly V3 Zero = new V3(0, 0, 0), UnitZ = new V3(0, 0, 1);
    }

    /// <summary>3x3 旋转（行主序）：p' = M·p</summary>
    public struct M3
    {
        public float A, B, C, D, E, F, G, H, I;
        public static readonly M3 Identity = new M3 { A = 1, E = 1, I = 1 };
        public V3 Mul(V3 p) => new V3(A * p.X + B * p.Y + C * p.Z, D * p.X + E * p.Y + F * p.Z, G * p.X + H * p.Y + I * p.Z);
        public static M3 FromAxes(V3 x, V3 y, V3 z) => new M3 { A = x.X, B = y.X, C = z.X, D = x.Y, E = y.Y, F = z.Y, G = x.Z, H = y.Z, I = z.Z };
        public static M3 AxisAngle(V3 axis, float ang)
        {
            axis = axis.Norm(); float c = (float)Math.Cos(ang), s = (float)Math.Sin(ang), t = 1 - c;
            float x = axis.X, y = axis.Y, z = axis.Z;
            return new M3 { A = t * x * x + c, B = t * x * y - s * z, C = t * x * z + s * y, D = t * x * y + s * z, E = t * y * y + c, F = t * y * z - s * x, G = t * x * z - s * y, H = t * y * z + s * x, I = t * z * z + c };
        }
        public static M3 operator *(M3 m, M3 n) => new M3
        {
            A = m.A * n.A + m.B * n.D + m.C * n.G, B = m.A * n.B + m.B * n.E + m.C * n.H, C = m.A * n.C + m.B * n.F + m.C * n.I,
            D = m.D * n.A + m.E * n.D + m.F * n.G, E = m.D * n.B + m.E * n.E + m.F * n.H, F = m.D * n.C + m.E * n.F + m.F * n.I,
            G = m.G * n.A + m.H * n.D + m.I * n.G, H = m.G * n.B + m.H * n.E + m.I * n.H, I = m.G * n.C + m.H * n.F + m.I * n.I,
        };
    }

    public enum ElemState : byte { Alive, Falling, Rubble, Gone }

    public sealed class Elem
    {
        public long Id;
        public int VStart, VCount, TStart, TCount;
        public V3 Min, Max, Center;
        public float Radius;
        public ElemState State;
        public bool Static = true;        // 地面 / 飞机这类不参与打击
        public bool Carved;               // 大构件被炸出洞
        public bool Ground;               // 大片地形/道路（宿主标的透视地面且很大）：只炸洞，不整块飞
        public bool Bounced;              // 落地弹过一次
        public byte Gen;                  // 第几代被打掉：1=导弹直接炸的，2=被连锁/塌落带下来的（2 代不再往外传，防止一发清场）
        public float RestT, LandZ;        // 落地后计时（几秒后变粉末堆）、下面接住它的高度
        // 掉落：p' = Rot·(p − Center) + Center + Offset
        public M3 Rot = M3.Identity;
        public V3 Offset, Vel, AngAxis;
        public float AngVel, Delay;
    }

    public sealed class BitLine { public byte Status; public string Name, Detail; }

    /// <summary>场景：Revit 送来的三角面（米，水平中心在原点、最低点 z=0），或者演示场景。</summary>
    public sealed class Scene
    {
        public int RevitYear; public string Build = "", HostVer = "", DocTitle = "", ViewName = "";
        public readonly List<BitLine> Bits = new List<BitLine>();
        public int[] Rect = new int[4];
        public bool HasCam; public V3 CamEye, CamFwd, CamUp;

        public float[] VX, VY, VZ;
        public int[] Tri;          // 3 * 三角形数
        public uint[] TriColor;    // 已经烘好明暗的颜色
        public bool[] TriDead;
        public List<Elem> Elems = new List<Elem>();
        public int ModelElemCount;      // Revit 构件数（不含后加的地面/靶子）
        public V3 Min, Max;
        public long LoadMs;
        public bool Demo;

        public static Scene Load(string mmfName)
        {
            using (var mmf = MemoryMappedFile.OpenExisting(mmfName, MemoryMappedFileRights.Read))
            using (var vs = mmf.CreateViewStream(0, 0, MemoryMappedFileAccess.Read))
            using (var r = new BinaryReader(new BufferedStream(vs, 1 << 20), Encoding.UTF8))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "THL1") throw new InvalidDataException("共享内存格式不对");
                r.ReadInt32();
                var s = new Scene { RevitYear = r.ReadInt32(), Build = r.ReadString(), HostVer = r.ReadString(), DocTitle = r.ReadString(), ViewName = r.ReadString() };
                int nb = r.ReadInt32();
                for (int i = 0; i < nb; i++) s.Bits.Add(new BitLine { Status = r.ReadByte(), Name = r.ReadString(), Detail = r.ReadString() });
                for (int i = 0; i < 4; i++) s.Rect[i] = r.ReadInt32();
                r.ReadInt64();   // Revit 主窗口句柄（协议保留位，游戏不用）
                s.HasCam = r.ReadBoolean();
                s.CamEye = RV(r); s.CamFwd = RV(r); s.CamUp = RV(r);
                int ne = r.ReadInt32(), nv = r.ReadInt32(), nt = r.ReadInt32();
                for (int i = 0; i < ne; i++)
                    s.Elems.Add(new Elem { Id = r.ReadInt64(), VStart = r.ReadInt32(), VCount = r.ReadInt32(), TStart = r.ReadInt32(), TCount = r.ReadInt32(), Static = false });
                s.VX = new float[nv]; s.VY = new float[nv]; s.VZ = new float[nv];
                for (int i = 0; i < nv; i++) { s.VX[i] = r.ReadSingle(); s.VY[i] = r.ReadSingle(); s.VZ[i] = r.ReadSingle(); }
                s.Tri = new int[nt * 3];
                for (int i = 0; i < nt * 3; i++) s.Tri[i] = r.ReadInt32();
                s.TriColor = new uint[nt];
                for (int i = 0; i < nt; i++) s.TriColor[i] = r.ReadUInt32();
                s.ModelElemCount = ne;
                s.Finish();
                return s;
            }
        }

        static V3 RV(BinaryReader r) => new V3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

        /// <summary>压力测试：一大片随机盒子（≈ n×12 个三角形），模拟大模型。</summary>
        public static Scene MakeHeavy(int n)
        {
            var s = new Scene { Demo = true, DocTitle = "压力测试", VX = new float[0], VY = new float[0], VZ = new float[0], Tri = new int[0], TriColor = new uint[0] };
            var rnd = new Random(1);
            for (int i = 0; i < n; i++)
            {
                var c = new V3((float)rnd.NextDouble() * 400 - 200, (float)rnd.NextDouble() * 400 - 200, (float)rnd.NextDouble() * 40);
                int vs = s.XV.Count / 3, ts = s.XT.Count / 3;
                s.Box(c, new V3(0.3f + (float)rnd.NextDouble() * 2, 0.3f + (float)rnd.NextDouble() * 2, 0.3f + (float)rnd.NextDouble() * 2), 0x8899AAu + (uint)rnd.Next(0x333333));
                s.Elems.Add(new Elem { Id = i + 1, VStart = vs, VCount = 8, TStart = ts, TCount = 12, Static = false });
            }
            s.MergeExtra();
            s.ModelElemCount = n;
            s.Finish();
            return s;
        }

        /// <summary>演示场景：Revit 外直接运行，或模型是空的时候补一座像素小城当靶子。</summary>
        public static Scene MakeDemo()
        {
            var s = new Scene { Demo = true, RevitYear = 0, Build = "standalone", DocTitle = "演示场景", VX = new float[0], VY = new float[0], VZ = new float[0], Tri = new int[0], TriColor = new uint[0] };
            s.Bits.Add(new BitLine { Status = 1, Name = "REVIT LINK", Detail = "独立运行（未连接 Revit）：演示场景" });
            s.Finish();
            return s;
        }

        void Finish()
        {
            // 每个构件的包围盒
            foreach (var e in Elems) Bound(e);
            ComputeBounds();
            if (Elems.Count == 0) AddTargetCity();
            Bake();
            TriDead = new bool[TriColor.Length];
        }

        void Bound(Elem e)
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
            for (int v = e.VStart; v < e.VStart + e.VCount; v++)
            {
                float x = VX[v], y = VY[v], z = VZ[v];
                if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; if (z < z0) z0 = z; if (z > z1) z1 = z;
            }
            e.Min = new V3(x0, y0, z0); e.Max = new V3(x1, y1, z1);
            e.Center = (e.Min + e.Max) * 0.5f;
            e.Radius = Math.Max(0.05f, (e.Max - e.Min).Len * 0.5f);
        }

        void ComputeBounds()
        {
            if (Elems.Count == 0) { Min = new V3(-60, -60, 0); Max = new V3(60, 60, 30); return; }
            Min = new V3(float.MaxValue, float.MaxValue, float.MaxValue); Max = new V3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var e in Elems)
            {
                Min = new V3(Math.Min(Min.X, e.Min.X), Math.Min(Min.Y, e.Min.Y), Math.Min(Min.Z, e.Min.Z));
                Max = new V3(Math.Max(Max.X, e.Max.X), Math.Max(Max.Y, e.Max.Y), Math.Max(Max.Z, e.Max.Z));
            }
        }

        // ---------------------------------------------------------------- 往场景里加盒子（靶子城、飞机都用）
        public readonly List<float> XV = new List<float>();
        public readonly List<int> XT = new List<int>();
        public readonly List<uint> XC = new List<uint>();

        /// <summary>空模型：随机生成一片像素楼当靶子（id = 0，不回传 Revit）。</summary>
        void AddTargetCity()
        {
            var rnd = new Random(2026);
            uint[] pal = { 0xE8D5B5, 0xC9C2B6, 0x9FB8C8, 0xD98C6A, 0xB0C99A, 0xE0E0E0 };
            var cells = new List<(int, int)>();
            for (int i = -3; i <= 3; i++) for (int j = -3; j <= 3; j++) if (!(i == 0 && j == 0) && rnd.NextDouble() < 0.55) cells.Add((i, j));
            var start = Elems.Count;
            foreach (var (i, j) in cells)
            {
                float w = 6 + (float)rnd.NextDouble() * 8, d = 6 + (float)rnd.NextDouble() * 8, h = 6 + (float)Math.Pow(rnd.NextDouble(), 2) * 45;
                var c = new V3(i * 22 + (float)rnd.NextDouble() * 4, j * 22 + (float)rnd.NextDouble() * 4, 0);
                int vs = VX.Length + XV.Count / 3, ts = Tri.Length / 3 + XT.Count / 3;
                Box(c + new V3(0, 0, h / 2), new V3(w / 2, d / 2, h / 2), pal[rnd.Next(pal.Length)]);
                if (h > 18) Box(c + new V3(0, 0, h + 1.5f), new V3(w / 4, d / 4, 1.5f), 0x7A8088);
                Elems.Add(new Elem { Id = 0, VStart = vs, VCount = VX.Length + XV.Count / 3 - vs, TStart = ts, TCount = Tri.Length / 3 + XT.Count / 3 - ts, Static = false });
            }
            MergeExtra();
            for (int k = start; k < Elems.Count; k++) Bound(Elems[k]);
            ComputeBounds();
        }

        public void Box(V3 c, V3 h, uint color)
        {
            int b = VX.Length + XV.Count / 3;
            for (int k = 0; k < 8; k++)
            {
                XV.Add(c.X + ((k & 1) != 0 ? h.X : -h.X)); XV.Add(c.Y + ((k & 2) != 0 ? h.Y : -h.Y)); XV.Add(c.Z + ((k & 4) != 0 ? h.Z : -h.Z));
            }
            int[] f = { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 };
            for (int k = 0; k < f.Length; k += 3) { XT.Add(b + f[k]); XT.Add(b + f[k + 1]); XT.Add(b + f[k + 2]); XC.Add(color); }
        }

        /// <summary>把 XV/XT/XC 并进主数组。</summary>
        public void MergeExtra()
        {
            if (XV.Count == 0 && XT.Count == 0) return;
            int nv = VX.Length, add = XV.Count / 3;
            Array.Resize(ref VX, nv + add); Array.Resize(ref VY, nv + add); Array.Resize(ref VZ, nv + add);
            for (int i = 0; i < add; i++) { VX[nv + i] = XV[i * 3]; VY[nv + i] = XV[i * 3 + 1]; VZ[nv + i] = XV[i * 3 + 2]; }
            int nt = Tri.Length;
            Array.Resize(ref Tri, nt + XT.Count);
            for (int i = 0; i < XT.Count; i++) Tri[nt + i] = XT[i];
            int nc = TriColor.Length;
            Array.Resize(ref TriColor, nc + XC.Count);
            for (int i = 0; i < XC.Count; i++) TriColor[nc + i] = XC[i];
            if (TriDead != null) Array.Resize(ref TriDead, TriColor.Length);
            XV.Clear(); XT.Clear(); XC.Clear();
        }

        /// <summary>烘明暗：固定太阳光，双面兰伯特，量化成 5 档 —— 像素风的「硬边」明暗。</summary>
        public void Bake(int from = 0)
        {
            var L = new V3(0.45f, 0.3f, 0.84f).Norm();
            for (int t = from; t < TriColor.Length; t++)
            {
                int a = Tri[t * 3], b = Tri[t * 3 + 1], c = Tri[t * 3 + 2];
                var pa = new V3(VX[a], VY[a], VZ[a]);
                var n = V3.Cross(new V3(VX[b], VY[b], VZ[b]) - pa, new V3(VX[c], VY[c], VZ[c]) - pa).Norm();
                float l = Math.Abs(V3.Dot(n, L));
                l = 0.42f + 0.58f * (float)Math.Round(l * 4) / 4f;
                uint flag = TriColor[t] & 0xFF000000;   // 宿主打的「透视地面」标记，烘明暗时保留
                TriColor[t] = Shade(Vivid(TriColor[t] & 0xFFFFFF), l) | flag;
            }
        }

        /// <summary>Revit 材质色偏灰，拉一点饱和度，更像街机。</summary>
        static uint Vivid(uint c)
        {
            float r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255, m = (r + g + b) / 3;
            const float k = 1.35f;
            return Pack(m + (r - m) * k, m + (g - m) * k, m + (b - m) * k);
        }
        public static uint Shade(uint c, float l) => Pack(((c >> 16) & 255) * l, ((c >> 8) & 255) * l, (c & 255) * l) | (c & 0xFF000000);
        public static uint Pack(float r, float g, float b)
        {
            int R = (int)Math.Max(0, Math.Min(255, r)), G = (int)Math.Max(0, Math.Min(255, g)), B = (int)Math.Max(0, Math.Min(255, b));
            return (uint)((R << 16) | (G << 8) | B);
        }
    }
}
