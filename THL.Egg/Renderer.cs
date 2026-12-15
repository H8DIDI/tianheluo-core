using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace THL.Egg
{
    /// <summary>小网格（飞机、地面）：自己的顶点和三角形。</summary>
    public sealed class Mesh
    {
        public float[] VX, VY, VZ; public int[] Tri; public uint[] Col;
        public static Mesh FromScene(Scene s) => new Mesh { VX = s.VX, VY = s.VY, VZ = s.VZ, Tri = s.Tri, Col = s.TriColor };
    }

    public struct Cam
    {
        public V3 Pos, R, U, F;        // 右、上、前
        public static Cam LookDir(V3 pos, V3 fwd, V3 worldUp, float roll = 0)
        {
            var f = fwd.Norm();
            var r = V3.Cross(f, worldUp);
            if (r.Len < 1e-4f) r = V3.Cross(f, new V3(0, 1, 0));
            r = r.Norm();
            var u = V3.Cross(r, f).Norm();
            if (roll != 0)
            {
                float c = (float)Math.Cos(roll), s = (float)Math.Sin(roll);
                var r2 = r * c + u * s; var u2 = u * c - r * s; r = r2; u = u2;
            }
            return new Cam { Pos = pos, R = r, U = u, F = f };
        }
    }

    /// <summary>
    /// 纯软件光栅化：低分辨率（480×270）+ 深度缓冲 + 平面着色 + Bayer 抖动雾 —— 像素风是分辨率低出来的，不靠贴图。
    /// 三角形先投影进列表，再按水平条带多线程光栅（每个线程只写自己那几行，不用锁）。
    /// </summary>
    public sealed unsafe class Renderer
    {
        // 最多 4 个线程、不超过一半核心：彩蛋不该抢 Revit 的 CPU
        static readonly ParallelOptions Po = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)) };
        public const int W = 480, H = 270;
        public readonly int[] Color = new int[W * H];
        public readonly float[] Depth = new float[W * H];     // 1/z，大的近
        public Cam Cam;
        public float Fx, Near = 0.3f, Far = 3000, FogStart = 1500;
        public int FogColor = 0x9CC8F0;
        float _tanX, _tanY, _cosX, _sinX, _cosY, _sinY;

        // 投影后的三角形
        struct PTri { public float X0, Y0, W0, X1, Y1, W1, X2, Y2, W2; public int Color; public short YMin, YMax; }
        PTri[] _tris = new PTri[1 << 16];
        int _nTris;
        float[] _cx = new float[1024], _cy = new float[1024], _cz = new float[1024];
        public int DrawnTris => _nTris;

        public static readonly float[] Bayer =
        {
            0/16f, 8/16f, 2/16f, 10/16f,
            12/16f, 4/16f, 14/16f, 6/16f,
            3/16f, 11/16f, 1/16f, 9/16f,
            15/16f, 7/16f, 13/16f, 5/16f,
        };

        public void Begin(Cam cam, float fovDeg, float far)
        {
            Cam = cam; Far = far; FogStart = far * 0.45f;
            _tanX = (float)Math.Tan(fovDeg * Math.PI / 360);
            Fx = (W / 2f) / _tanX;
            _tanY = (H / 2f) / Fx;
            float ax = (float)Math.Atan(_tanX), ay = (float)Math.Atan(_tanY);
            _cosX = (float)Math.Cos(ax); _sinX = (float)Math.Sin(ax); _cosY = (float)Math.Cos(ay); _sinY = (float)Math.Sin(ay);
            _nTris = 0;
            Array.Clear(Depth, 0, Depth.Length);
            Sky();
        }

        /// <summary>天空：按每个像素的视线高度角分色带，带抖动；视线朝下 = 远处地面色。</summary>
        void Sky()
        {
            var c = Cam;
            Parallel.For(0, H, Po, y =>
            {
                float vy = -(y - H / 2f + 0.5f) / Fx;
                for (int x = 0; x < W; x++)
                {
                    float vx = (x - W / 2f + 0.5f) / Fx;
                    var d = c.F + c.R * vx + c.U * vy;
                    float dz = d.Z / d.Len;
                    float th = Bayer[(y & 3) * 4 + (x & 3)];
                    int col;
                    if (dz < -0.002f) { float k = -dz * 5 + th * 0.5f; col = k < 0.45f ? FogColor : k < 1.0f ? 0x7FB08A : 0x4E8A41; }
                    else
                    {
                        float t = dz * 4.5f + th * 0.5f;
                        col = t < 0.35f ? 0xC6E2F7 : t < 0.9f ? 0x9CC8F0 : t < 1.7f ? 0x6FA8E6 : t < 2.6f ? 0x4F87D4 : 0x3A69B8;
                    }
                    Color[y * W + x] = col;
                }
            });
        }

        /// <summary>包围球是否在视锥里，在的话返回屏幕半径（像素）。</summary>
        public bool Visible(V3 center, float radius, out float pixRadius)
        {
            var d = center - Cam.Pos;
            float x = V3.Dot(d, Cam.R), y = V3.Dot(d, Cam.U), z = V3.Dot(d, Cam.F);
            pixRadius = 0;
            if (z + radius < Near || z - radius > Far) return false;
            if (x * _cosX - z * _sinX > radius || -x * _cosX - z * _sinX > radius) return false;
            if (y * _cosY - z * _sinY > radius || -y * _cosY - z * _sinY > radius) return false;
            pixRadius = z > radius ? radius / z * Fx : 9999;
            return true;
        }

        /// <summary>
        /// 投影一段三角形。xf：p' = rot·(p − pivot) + pivot + offset（掉落中的构件 / 飞机）；hasXf=false 时原样。
        /// </summary>
        public void AddTris(float[] vx, float[] vy, float[] vz, int[] tri, uint[] col, bool[] dead,
                            int vStart, int vCount, int tStart, int tCount, bool hasXf, M3 rot, V3 pivot, V3 offset, float darken = 1f)
        {
            if (_cx.Length < vCount) { int n = Math.Max(vCount, _cx.Length * 2); _cx = new float[n]; _cy = new float[n]; _cz = new float[n]; }
            var c = Cam;
            for (int i = 0; i < vCount; i++)
            {
                int v = vStart + i;
                var p = new V3(vx[v], vy[v], vz[v]);
                if (hasXf) p = rot.Mul(p - pivot) + pivot + offset;
                var d = p - c.Pos;
                _cx[i] = V3.Dot(d, c.R); _cy[i] = V3.Dot(d, c.U); _cz[i] = V3.Dot(d, c.F);
            }
            for (int t = tStart; t < tStart + tCount; t++)
            {
                if (dead != null && dead[t]) continue;
                int a = tri[t * 3] - vStart, b = tri[t * 3 + 1] - vStart, cc = tri[t * 3 + 2] - vStart;
                if ((uint)a >= (uint)vCount || (uint)b >= (uint)vCount || (uint)cc >= (uint)vCount) continue;
                uint color = col[t];
                if (darken != 1f) color = Scene.Shade(color, darken);
                Emit(_cx[a], _cy[a], _cz[a], _cx[b], _cy[b], _cz[b], _cx[cc], _cy[cc], _cz[cc], (int)color);
            }
        }

        // 近平面裁剪后投影
        void Emit(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, int color)
        {
            if (az < Near && bz < Near && cz < Near) return;
            if (az > Far && bz > Far && cz > Far) return;
            if (az >= Near && bz >= Near && cz >= Near) { Proj(ax, ay, az, bx, by, bz, cx, cy, cz, color); return; }
            // Sutherland–Hodgman：最多 4 个点
            float* px = stackalloc float[4]; float* py = stackalloc float[4]; float* pz = stackalloc float[4];
            int n = 0;
            float[] X = { ax, bx, cx }, Y = { ay, by, cy }, Z = { az, bz, cz };
            for (int i = 0; i < 3; i++)
            {
                int j = (i + 1) % 3;
                bool ii = Z[i] >= Near, jj = Z[j] >= Near;
                if (ii) { px[n] = X[i]; py[n] = Y[i]; pz[n] = Z[i]; n++; }
                if (ii != jj)
                {
                    float k = (Near - Z[i]) / (Z[j] - Z[i]);
                    px[n] = X[i] + (X[j] - X[i]) * k; py[n] = Y[i] + (Y[j] - Y[i]) * k; pz[n] = Near; n++;
                }
            }
            if (n >= 3) Proj(px[0], py[0], pz[0], px[1], py[1], pz[1], px[2], py[2], pz[2], color);
            if (n == 4) Proj(px[0], py[0], pz[0], px[2], py[2], pz[2], px[3], py[3], pz[3], color);
        }

        void Proj(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, int color)
        {
            float wa = 1 / az, wb = 1 / bz, wc = 1 / cz;
            float x0 = W / 2f + ax * wa * Fx, y0 = H / 2f - ay * wa * Fx;
            float x1 = W / 2f + bx * wb * Fx, y1 = H / 2f - by * wb * Fx;
            float x2 = W / 2f + cx * wc * Fx, y2 = H / 2f - cy * wc * Fx;
            float minx = Math.Min(x0, Math.Min(x1, x2)), maxx = Math.Max(x0, Math.Max(x1, x2));
            float miny = Math.Min(y0, Math.Min(y1, y2)), maxy = Math.Max(y0, Math.Max(y1, y2));
            if (maxx < 0 || minx >= W || maxy < 0 || miny >= H) return;
            // 不覆盖任何像素中心的小三角形直接丢
            if ((int)Math.Ceiling(minx - 0.5f) > (int)Math.Floor(maxx - 0.5f) || (int)Math.Ceiling(miny - 0.5f) > (int)Math.Floor(maxy - 0.5f)) return;
            if (_nTris == _tris.Length) Array.Resize(ref _tris, _tris.Length * 2);
            ref var p = ref _tris[_nTris++];
            p.X0 = x0; p.Y0 = y0; p.W0 = wa; p.X1 = x1; p.Y1 = y1; p.W1 = wb; p.X2 = x2; p.Y2 = y2; p.W2 = wc; p.Color = color;
            p.YMin = (short)Math.Max(0, (int)miny); p.YMax = (short)Math.Min(H - 1, (int)maxy + 1);
        }

        /// <summary>按条带并行光栅化，然后加抖动雾。</summary>
        public void Raster()
        {
            const int Bands = 8;
            int n = _nTris;
            var tris = _tris;
            Parallel.For(0, Bands, Po, band =>
            {
                int by0 = band * H / Bands, by1 = (band + 1) * H / Bands;
                fixed (int* col = Color) fixed (float* dep = Depth)
                    for (int i = 0; i < n; i++)
                    {
                        ref var t = ref tris[i];
                        if (t.YMax < by0 || t.YMin >= by1) continue;
                        RasterTri(ref t, by0, by1, col, dep);
                    }
            });
            // 雾：远处的像素按 Bayer 阈值换成雾色，像素风的「抖动渐隐」
            float fs = 1 / FogStart, fe = 1 / Far;
            Parallel.For(0, H, Po, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x; float w = Depth[i];
                    if (w <= 0 || w >= fs) continue;
                    float f = (fs - w) / (fs - fe);
                    if (f > Bayer[(y & 3) * 4 + (x & 3)]) Color[i] = FogColor;
                }
            });
        }

        static void RasterTri(ref PTri t, int by0, int by1, int* col, float* dep)
        {
            // 只读 t：同一个三角形会被多个条带线程同时用到
            float x0 = t.X0, y0 = t.Y0, x1 = t.X1, y1 = t.Y1, x2 = t.X2, y2 = t.Y2;
            float w0 = t.W0, w1 = t.W1, w2 = t.W2; int c = t.Color & 0xFFFFFF;
            int ghost = (t.Color & 0x01000000) != 0 ? 1 : 0;   // 透视地面：棋盘格只画一半像素，下面的东西透出来
            float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
            if (Math.Abs(area) < 1e-6f) return;
            if (area < 0) { var tx = x1; x1 = x2; x2 = tx; var ty = y1; y1 = y2; y2 = ty; area = -area; var tw = w1; w1 = w2; w2 = tw; }
            float inv = 1 / area;
            int minx = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))));
            int maxx = Math.Min(W - 1, (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
            int miny = Math.Max(by0, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))));
            int maxy = Math.Min(by1 - 1, (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
            // 边函数 e = A*x + B*y + C
            float A0 = y1 - y2, B0 = x2 - x1, C0 = x1 * y2 - x2 * y1;
            float A1 = y2 - y0, B1 = x0 - x2, C1 = x2 * y0 - x0 * y2;
            float A2 = y0 - y1, B2 = x1 - x0, C2 = x0 * y1 - x1 * y0;
            for (int y = miny; y <= maxy; y++)
            {
                float py = y + 0.5f;
                float px = minx + 0.5f;
                float e0 = A0 * px + B0 * py + C0, e1 = A1 * px + B1 * py + C1, e2 = A2 * px + B2 * py + C2;
                int row = y * W;
                for (int x = minx; x <= maxx; x++, e0 += A0, e1 += A1, e2 += A2)
                {
                    if (e0 < 0 || e1 < 0 || e2 < 0) continue;
                    if (ghost != 0 && ((x + y) & 1) == 0) continue;
                    float w = (e0 * w0 + e1 * w1 + e2 * w2) * inv;
                    int i = row + x;
                    if (w > dep[i]) { dep[i] = w; col[i] = c; }
                }
            }
        }

        // ---------------------------------------------------------------- 粒子 / 2D
        /// <summary>世界坐标的像素方块（带深度测试）。size = 世界尺寸（米）。</summary>
        public void Particle(V3 p, float size, int color, float minPix = 1)
        {
            color &= 0xFFFFFF;
            var d = p - Cam.Pos;
            float z = V3.Dot(d, Cam.F);
            if (z < Near || z > Far) return;
            if (z < 2.5f) return;          // 贴脸的粒子不画（座舱视角下会糊满屏）
            float w = 1 / z;
            float sx = W / 2f + V3.Dot(d, Cam.R) * w * Fx, sy = H / 2f - V3.Dot(d, Cam.U) * w * Fx;
            int s = Math.Max((int)minPix, (int)(size * w * Fx));
            if (s > 40) s = 40;
            int x0 = (int)(sx - s / 2f), y0 = (int)(sy - s / 2f);
            for (int y = Math.Max(0, y0); y < Math.Min(H, y0 + s); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(W, x0 + s); x++)
                {
                    int i = y * W + x;
                    if (w >= Depth[i]) { Depth[i] = w; Color[i] = color; }
                }
        }

        /// <summary>世界点 → 屏幕（在身后返回 false）。</summary>
        public bool ToScreen(V3 p, out float sx, out float sy)
        {
            var d = p - Cam.Pos; float z = V3.Dot(d, Cam.F);
            sx = sy = 0;
            if (z < Near) return false;
            sx = W / 2f + V3.Dot(d, Cam.R) / z * Fx; sy = H / 2f - V3.Dot(d, Cam.U) / z * Fx;
            return true;
        }

        public void Rect(int x, int y, int w, int h, int color)
        {
            for (int yy = Math.Max(0, y); yy < Math.Min(H, y + h); yy++)
                for (int xx = Math.Max(0, x); xx < Math.Min(W, x + w); xx++) Color[yy * W + xx] = color;
        }

        /// <summary>半透明暗化（按棋盘格隔点涂色 —— 像素游戏的「假透明」）。</summary>
        public void Shade(int x, int y, int w, int h, int color)
        {
            for (int yy = Math.Max(0, y); yy < Math.Min(H, y + h); yy++)
                for (int xx = Math.Max(0, x); xx < Math.Min(W, x + w); xx++) if (((xx + yy) & 1) == 0) Color[yy * W + xx] = color;
        }

        public void Px(int x, int y, int color) { if ((uint)x < W && (uint)y < H) Color[y * W + x] = color; }

        public void Line(int x0, int y0, int x1, int y1, int color)
        {
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, err = dx + dy;
            for (int k = 0; k < 2000; k++)
            {
                Px(x0, y0, color);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        public void Circle(int cx, int cy, int r, int color)
        {
            for (int a = 0; a < 64; a++)
            {
                double t = a * Math.PI / 32;
                Px(cx + (int)Math.Round(Math.Cos(t) * r), cy + (int)Math.Round(Math.Sin(t) * r), color);
            }
        }

        // ---------------------------------------------------------------- 像素字（宋体 12px 点阵 → 真·像素字）
        static readonly Dictionary<char, (bool[] m, int w)> Glyphs = new Dictionary<char, (bool[], int)>();
        static Font _font;
        public const int GlyphH = 12;

        /// <summary>ASCII 用经典 5×7 点阵（列字节，bit0 在上），比系统字体在 12px 下干净得多。</summary>
        static readonly byte[] Font5x7 = {
            0x00,0x00,0x00,0x00,0x00, 0x00,0x00,0x5F,0x00,0x00, 0x00,0x07,0x00,0x07,0x00, 0x14,0x7F,0x14,0x7F,0x14,
            0x24,0x2A,0x7F,0x2A,0x12, 0x23,0x13,0x08,0x64,0x62, 0x36,0x49,0x55,0x22,0x50, 0x00,0x05,0x03,0x00,0x00,
            0x00,0x1C,0x22,0x41,0x00, 0x00,0x41,0x22,0x1C,0x00, 0x08,0x2A,0x1C,0x2A,0x08, 0x08,0x08,0x3E,0x08,0x08,
            0x00,0x50,0x30,0x00,0x00, 0x08,0x08,0x08,0x08,0x08, 0x00,0x60,0x60,0x00,0x00, 0x20,0x10,0x08,0x04,0x02,
            0x3E,0x51,0x49,0x45,0x3E, 0x00,0x42,0x7F,0x40,0x00, 0x42,0x61,0x51,0x49,0x46, 0x21,0x41,0x45,0x4B,0x31,
            0x18,0x14,0x12,0x7F,0x10, 0x27,0x45,0x45,0x45,0x39, 0x3C,0x4A,0x49,0x49,0x30, 0x01,0x71,0x09,0x05,0x03,
            0x36,0x49,0x49,0x49,0x36, 0x06,0x49,0x49,0x29,0x1E, 0x00,0x36,0x36,0x00,0x00, 0x00,0x56,0x36,0x00,0x00,
            0x00,0x08,0x14,0x22,0x41, 0x14,0x14,0x14,0x14,0x14, 0x41,0x22,0x14,0x08,0x00, 0x02,0x01,0x51,0x09,0x06,
            0x32,0x49,0x79,0x41,0x3E, 0x7E,0x11,0x11,0x11,0x7E, 0x7F,0x49,0x49,0x49,0x36, 0x3E,0x41,0x41,0x41,0x22,
            0x7F,0x41,0x41,0x22,0x1C, 0x7F,0x49,0x49,0x49,0x41, 0x7F,0x09,0x09,0x01,0x01, 0x3E,0x41,0x41,0x51,0x32,
            0x7F,0x08,0x08,0x08,0x7F, 0x00,0x41,0x7F,0x41,0x00, 0x20,0x40,0x41,0x3F,0x01, 0x7F,0x08,0x14,0x22,0x41,
            0x7F,0x40,0x40,0x40,0x40, 0x7F,0x02,0x04,0x02,0x7F, 0x7F,0x04,0x08,0x10,0x7F, 0x3E,0x41,0x41,0x41,0x3E,
            0x7F,0x09,0x09,0x09,0x06, 0x3E,0x41,0x51,0x21,0x5E, 0x7F,0x09,0x19,0x29,0x46, 0x46,0x49,0x49,0x49,0x31,
            0x01,0x01,0x7F,0x01,0x01, 0x3F,0x40,0x40,0x40,0x3F, 0x1F,0x20,0x40,0x20,0x1F, 0x7F,0x20,0x18,0x20,0x7F,
            0x63,0x14,0x08,0x14,0x63, 0x03,0x04,0x78,0x04,0x03, 0x61,0x51,0x49,0x45,0x43, 0x00,0x00,0x7F,0x41,0x41,
            0x02,0x04,0x08,0x10,0x20, 0x41,0x41,0x7F,0x00,0x00, 0x04,0x02,0x01,0x02,0x04, 0x40,0x40,0x40,0x40,0x40,
            0x00,0x01,0x02,0x04,0x00, 0x20,0x54,0x54,0x54,0x78, 0x7F,0x48,0x44,0x44,0x38, 0x38,0x44,0x44,0x44,0x20,
            0x38,0x44,0x44,0x48,0x7F, 0x38,0x54,0x54,0x54,0x18, 0x08,0x7E,0x09,0x01,0x02, 0x08,0x14,0x54,0x54,0x3C,
            0x7F,0x08,0x04,0x04,0x78, 0x00,0x44,0x7D,0x40,0x00, 0x20,0x40,0x44,0x3D,0x00, 0x00,0x7F,0x10,0x28,0x44,
            0x00,0x41,0x7F,0x40,0x00, 0x7C,0x04,0x18,0x04,0x78, 0x7C,0x08,0x04,0x04,0x78, 0x38,0x44,0x44,0x44,0x38,
            0x7C,0x14,0x14,0x14,0x08, 0x08,0x14,0x14,0x18,0x7C, 0x7C,0x08,0x04,0x04,0x08, 0x48,0x54,0x54,0x54,0x20,
            0x04,0x3F,0x44,0x40,0x20, 0x3C,0x40,0x40,0x20,0x7C, 0x1C,0x20,0x40,0x20,0x1C, 0x3C,0x40,0x30,0x40,0x3C,
            0x44,0x28,0x10,0x28,0x44, 0x0C,0x50,0x50,0x50,0x3C, 0x44,0x64,0x54,0x4C,0x44, 0x00,0x08,0x36,0x41,0x00,
            0x00,0x00,0x7F,0x00,0x00, 0x00,0x41,0x36,0x08,0x00, 0x02,0x01,0x02,0x04,0x02
        };

        static (bool[] m, int w) Glyph(char ch)
        {
            if (Glyphs.TryGetValue(ch, out var g)) return g;
            if (ch >= 32 && ch < 127)
            {
                var am = new bool[16 * GlyphH];
                for (int cx = 0; cx < 5; cx++)
                {
                    byte col = Font5x7[(ch - 32) * 5 + cx];
                    for (int cy = 0; cy < 7; cy++) if ((col >> cy & 1) != 0) am[(cy + 3) * 16 + cx] = true;
                }
                return Glyphs[ch] = (am, 6);
            }
            if (_font == null)
            {
                foreach (var name in new[] { "SimSun", "NSimSun", "Microsoft YaHei" })
                {
                    try { var f = new Font(name, 12f, FontStyle.Regular, GraphicsUnit.Pixel); if (f.Name == name) { _font = f; break; } f.Dispose(); } catch { }
                }
                if (_font == null) _font = new Font(FontFamily.GenericSansSerif, 12f, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            int w = ch < 128 ? 6 : 12;
            using (var bmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb))
            using (var gr = Graphics.FromImage(bmp))
            {
                gr.Clear(System.Drawing.Color.Black);
                gr.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                // 宋体 12px 有内置点阵（按像素定字号，和系统缩放无关）；GenericTypographic 去掉左边距
                using (var sf = StringFormat.GenericTypographic)
                    gr.DrawString(ch.ToString(), _font, Brushes.White, 0, 0, sf);
                var m = new bool[16 * GlyphH];
                for (int y = 0; y < GlyphH; y++) for (int x = 0; x < 16; x++) m[y * 16 + x] = bmp.GetPixel(x, y).R > 100;
                g = (m, w);
            }
            Glyphs[ch] = g;
            return g;
        }

        public int TextWidth(string s, int scale = 1) { int w = 0; foreach (var ch in s) w += Glyph(ch).w * scale; return w; }

        public void Text(int x, int y, string s, int color, int scale = 1, int shadow = -1)
        {
            if (shadow >= 0) Text(x + scale, y + scale, s, shadow, scale);
            foreach (var ch in s)
            {
                var (m, w) = Glyph(ch);
                for (int gy = 0; gy < GlyphH; gy++)
                    for (int gx = 0; gx < 16; gx++)
                        if (m[gy * 16 + gx])
                        {
                            if (scale == 1) Px(x + gx, y + gy, color);
                            else Rect(x + gx * scale, y + gy * scale, scale, scale, color);
                        }
                x += w * scale;
            }
        }

        // ---------------------------------------------------------------- 上屏（StretchDIBits，最近邻放大）
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
        [DllImport("gdi32.dll")] static extern int StretchDIBits(IntPtr hdc, int xd, int yd, int wd, int hd, int xs, int ys, int ws, int hs, int[] bits, ref BITMAPINFOHEADER bmi, uint usage, uint rop);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr hdc, int mode);

        public void Present(Graphics g, int cw, int ch)
        {
            // 保持 16:9，多出来的地方涂黑
            float s = Math.Min(cw / (float)W, ch / (float)H);
            int dw = (int)(W * s), dh = (int)(H * s), dx = (cw - dw) / 2, dy = (ch - dh) / 2;
            if (dx > 0) { g.FillRectangle(Brushes.Black, 0, 0, dx, ch); g.FillRectangle(Brushes.Black, dx + dw, 0, cw - dx - dw, ch); }
            if (dy > 0) { g.FillRectangle(Brushes.Black, 0, 0, cw, dy); g.FillRectangle(Brushes.Black, 0, dy + dh, cw, ch - dy - dh); }
            var hdc = g.GetHdc();
            try
            {
                var bmi = new BITMAPINFOHEADER { biSize = 40, biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 };
                SetStretchBltMode(hdc, 3); // COLORONCOLOR = 最近邻
                StretchDIBits(hdc, dx, dy, dw, dh, 0, 0, W, H, Color, ref bmi, 0, 0x00CC0020);
            }
            finally { g.ReleaseHdc(hdc); }
        }
    }
}
