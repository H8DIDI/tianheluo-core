using System;
using System.Collections.Generic;
using System.Linq;

namespace RoadBuilder
{
    /// <summary>二维点/向量（单位：米）。</summary>
    public struct V2
    {
        public double X, Y;
        public V2(double x, double y) { X = x; Y = y; }
        public static V2 operator +(V2 a, V2 b) { return new V2(a.X + b.X, a.Y + b.Y); }
        public static V2 operator -(V2 a, V2 b) { return new V2(a.X - b.X, a.Y - b.Y); }
        public static V2 operator *(V2 a, double k) { return new V2(a.X * k, a.Y * k); }
        public static V2 operator -(V2 a) { return new V2(-a.X, -a.Y); }
    }

    /// <summary>轮廓片段：直线或圆弧（三点圆弧）。</summary>
    public class LoopSeg
    {
        public bool IsArc;
        public V2 A, M, B;
    }

    public class OutlineLoop
    {
        public List<LoopSeg> Segs = new List<LoopSeg>();
    }

    public class LoopPair
    {
        public OutlineLoop Outer;
        public List<OutlineLoop> Holes = new List<OutlineLoop>();
    }

    public struct Edge
    {
        public int I, J, Road;
        public Edge(int i, int j, int r) { I = i; J = j; Road = r; }
    }

    public struct Adj
    {
        public int J, EdgeIdx;
        public double Angle;
    }

    /// <summary>转角构造片段（点或圆弧）。</summary>
    public class Piece
    {
        public bool IsArc;
        public V2 A, M, B;
        public V2 Entry { get { return A; } }
        public V2 Exit { get { return IsArc ? B : A; } }
    }

    public struct CurveUse
    {
        public int Index;
        public bool Reversed;
    }

    /// <summary>纯二维几何（不碰 Revit，可离线测试）。长度单位：米。</summary>
    public static class Geo
    {
        public const double EPS = 1e-9;
        public const double CURB_W = 0.15;
        public const double LANE_W = 3.5;

        public static double Len(V2 a) { return Math.Sqrt(a.X * a.X + a.Y * a.Y); }
        public static V2 Unit(V2 a) { double n = Len(a); return n < EPS ? new V2(0, 0) : new V2(a.X / n, a.Y / n); }
        public static V2 Left(V2 d) { return new V2(-d.Y, d.X); }
        public static double Cross(V2 a, V2 b) { return a.X * b.Y - a.Y * b.X; }
        public static double Dot(V2 a, V2 b) { return a.X * b.X + a.Y * b.Y; }
        public static double Dist(V2 a, V2 b) { double dx = a.X - b.X, dy = a.Y - b.Y; return Math.Sqrt(dx * dx + dy * dy); }

        public static bool LineIntersect(V2 p, V2 d, V2 q, V2 e, out V2 res)
        {
            double den = Cross(d, e);
            if (Math.Abs(den) < 1e-12) { res = default(V2); return false; }
            double t = Cross(q - p, e) / den;
            res = p + d * t;
            return true;
        }

        public static bool SegIntersect(V2 a, V2 b, V2 c, V2 d, double tol, out double t, out double u)
        {
            t = u = 0;
            V2 r = b - a, s = d - c;
            double den = Cross(r, s);
            if (Math.Abs(den) < 1e-12) return false;
            V2 qp = c - a;
            double tt = Cross(qp, s) / den;
            double uu = Cross(qp, r) / den;
            if (tt >= -tol && tt <= 1 + tol && uu >= -tol && uu <= 1 + tol)
            {
                t = Math.Min(Math.Max(tt, 0.0), 1.0);
                u = Math.Min(Math.Max(uu, 0.0), 1.0);
                return true;
            }
            return false;
        }

        public static double PolygonArea(List<V2> pts)
        {
            double s = 0.0; int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                V2 a = pts[i], b = pts[(i + 1) % n];
                s += a.X * b.Y - b.X * a.Y;
            }
            return s / 2.0;
        }

        public static bool PointInPolygon(V2 p, List<V2> poly)
        {
            bool inside = false;
            int n = poly.Count, j = n - 1;
            for (int i = 0; i < n; i++)
            {
                V2 pi = poly[i], pj = poly[j];
                if ((pi.Y > p.Y) != (pj.Y > p.Y))
                {
                    double xx = (pj.X - pi.X) * (p.Y - pi.Y) / (pj.Y - pi.Y) + pi.X;
                    if (p.X < xx) inside = !inside;
                }
                j = i;
            }
            return inside;
        }

        /// <summary>三点圆弧离散成点（含两端）。</summary>
        public static List<V2> ArcPoints(V2 p0, V2 pm, V2 p1, int n = 8)
        {
            double ax = p0.X, ay = p0.Y, bx = pm.X, by = pm.Y, cx = p1.X, cy = p1.Y;
            double d = 2.0 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            var outp = new List<V2>();
            if (Math.Abs(d) < 1e-12)
            {
                outp.Add(p0); outp.Add(pm); outp.Add(p1);
                return outp;
            }
            double ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) + (cx * cx + cy * cy) * (ay - by)) / d;
            double uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) + (cx * cx + cy * cy) * (bx - ax)) / d;
            double r = Math.Sqrt((ax - ux) * (ax - ux) + (ay - uy) * (ay - uy));
            double a0 = Math.Atan2(ay - uy, ax - ux);
            double am = Math.Atan2(by - uy, bx - ux);
            double a1 = Math.Atan2(cy - uy, cx - ux);

            Func<double, double> norm = delegate(double a)
            {
                while (a < 0) a += 2 * Math.PI;
                while (a >= 2 * Math.PI) a -= 2 * Math.PI;
                return a;
            };
            double sm = norm(am - a0);
            double s1 = norm(a1 - a0);
            double sweep = sm <= s1 ? s1 : s1 - 2 * Math.PI;
            for (int i = 0; i <= n; i++)
            {
                double ang = a0 + sweep * i / (double)n;
                outp.Add(new V2(ux + r * Math.Cos(ang), uy + r * Math.Sin(ang)));
            }
            return outp;
        }

        // ---------------- 路网：中心线 → 节点 + 边 ----------------
        private class NetSeg
        {
            public V2 A, B;
            public int Road;
            public List<double> Cuts = new List<double> { 0.0, 1.0 };
        }

        public static void BuildNetwork(List<List<V2>> polylines, double tol, out List<V2> nodes, out List<Edge> edges)
        {
            var segs = new List<NetSeg>();
            for (int ri = 0; ri < polylines.Count; ri++)
            {
                var pl = polylines[ri];
                for (int k = 0; k < pl.Count - 1; k++)
                {
                    if (Dist(pl[k], pl[k + 1]) > tol)
                        segs.Add(new NetSeg { A = pl[k], B = pl[k + 1], Road = ri });
                }
            }
            for (int i = 0; i < segs.Count; i++)
            {
                V2 a = segs[i].A, b = segs[i].B;
                double la = Dist(a, b);
                for (int j = i + 1; j < segs.Count; j++)
                {
                    V2 c = segs[j].A, d = segs[j].B;
                    double lc = Dist(c, d);
                    double t, u;
                    double ttol = tol / Math.Max(Math.Min(la, lc), tol);
                    if (!SegIntersect(a, b, c, d, ttol, out t, out u)) continue;
                    segs[i].Cuts.Add(t);
                    segs[j].Cuts.Add(u);
                }
            }

            var nds = new List<V2>();
            Func<V2, int> nodeOf = delegate(V2 p)
            {
                for (int k = 0; k < nds.Count; k++)
                    if (Dist(p, nds[k]) < tol) return k;
                nds.Add(p);
                return nds.Count - 1;
            };
            nodes = nds;

            edges = new List<Edge>();
            var seen = new HashSet<long>();
            foreach (var seg in segs)
            {
                var ts = seg.Cuts.OrderBy(x => x).ToList();
                V2 ab = seg.B - seg.A;
                var ids = new List<int>();
                foreach (double t in ts) ids.Add(nodeOf(seg.A + ab * t));
                for (int k = 0; k < ids.Count - 1; k++)
                {
                    int i = ids[k], j = ids[k + 1];
                    if (i == j) continue;
                    long key = ((long)Math.Min(i, j) << 32) | (uint)Math.Max(i, j);
                    if (seen.Contains(key)) continue;
                    seen.Add(key);
                    edges.Add(new Edge(i, j, seg.Road));
                }
            }
        }

        public static List<List<Adj>> Adjacency(List<V2> nodes, List<Edge> edges)
        {
            var adj = new List<List<Adj>>();
            for (int i = 0; i < nodes.Count; i++) adj.Add(new List<Adj>());
            for (int k = 0; k < edges.Count; k++)
            {
                int i = edges[k].I, j = edges[k].J;
                V2 di = nodes[j] - nodes[i];
                adj[i].Add(new Adj { J = j, Angle = Math.Atan2(di.Y, di.X), EdgeIdx = k });
                adj[j].Add(new Adj { J = i, Angle = Math.Atan2(-di.Y, -di.X), EdgeIdx = k });
            }
            for (int i = 0; i < adj.Count; i++)
                adj[i] = adj[i].OrderBy(t => t.Angle).ToList();
            return adj;
        }

        public static List<List<int>> RoadChains(List<V2> nodes, List<Edge> edges)
        {
            var adj = Adjacency(nodes, edges);
            var deg = new int[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) deg[i] = adj[i].Count;
            var used = new bool[edges.Count];
            var chains = new List<List<int>>();

            Func<int, int, int, List<int>> walk = delegate(int start, int firstNb, int firstEk)
            {
                var chain = new List<int> { start, firstNb };
                used[firstEk] = true;
                int prevEk = firstEk;
                int cur = firstNb;
                while (true)
                {
                    if (deg[cur] != 2) break;
                    int nxtJ = -1, nxtEk = -1;
                    foreach (var t in adj[cur])
                    {
                        if (t.EdgeIdx != prevEk) { nxtJ = t.J; nxtEk = t.EdgeIdx; break; }
                    }
                    if (nxtJ < 0) break;
                    if (used[nxtEk]) break;
                    used[nxtEk] = true;
                    chain.Add(nxtJ);
                    prevEk = nxtEk;
                    cur = nxtJ;
                }
                return chain;
            };

            for (int s = 0; s < adj.Count; s++)
            {
                if (deg[s] == 2) continue;
                foreach (var t in adj[s])
                    if (!used[t.EdgeIdx]) chains.Add(walk(s, t.J, t.EdgeIdx));
            }
            for (int k = 0; k < edges.Count; k++)
                if (!used[k]) chains.Add(walk(edges[k].I, edges[k].J, k));
            return chains;
        }

        // ---------------- 外轮廓：带圆角的路网边界 ----------------
        private static Piece Pt(V2 p) { return new Piece { IsArc = false, A = p }; }

        private static List<Piece> Corner(V2 v, V2 aDir, double ha, V2 bDir, double hb, double radius, double maxT, bool cap, double capExt)
        {
            var res = new List<Piece>();
            V2 la = v + Left(aDir) * ha;
            V2 lb = v + Left(bDir) * hb;
            // 端帽：平直封口（沿路端方向按 capExt 延伸）。各层用不同 capExt 错开，避免同块环带楼板的外环/洞环在端头共线重叠
            if (cap)
            {
                V2 shift = aDir * capExt;
                res.Add(Pt(la + shift));
                res.Add(Pt(lb + shift));
                return res;
            }
            double cr = Cross(aDir, bDir);
            double dt = Dot(aDir, bDir);
            if (Math.Abs(cr) < 1e-6 && dt > 0)
            {
                if (Math.Abs(ha - hb) < 1e-6) { res.Add(Pt(la)); return res; }
                res.Add(Pt(la)); res.Add(Pt(lb)); return res;
            }
            V2 p;
            bool ok = LineIntersect(la, aDir, lb, bDir, out p);
            if (!ok || Dist(p, v) > 4.0 * Math.Max(Math.Max(ha, hb), 0.01) + radius)
            {
                res.Add(Pt(la)); res.Add(Pt(lb)); return res;
            }
            if (cr > 0)
            {
                // 左转：凹角，倒圆角
                double phi = Math.Atan2(cr, dt);
                double t = radius * Math.Tan(phi / 2.0);
                if (t > maxT)
                {
                    t = maxT;
                    radius = phi > 1e-6 ? t / Math.Tan(phi / 2.0) : radius;
                }
                if (t < 0.02 || radius < 0.05) { res.Add(Pt(p)); return res; }
                V2 t1 = p - aDir * t;
                V2 t2 = p + bDir * t;
                V2 c = t1 + Left(aDir) * radius;
                V2 bis = Unit(p - c);
                V2 m = c + bis * radius;
                if (Dist(t1, t2) < 0.02) { res.Add(Pt(p)); return res; }
                res.Add(new Piece { IsArc = true, A = t1, M = m, B = t2 });
                return res;
            }
            // 右转：凸角
            double h = Math.Max(ha, hb);
            if (Dist(p, v) > 4.0 * Math.Max(h, 0.01)) { res.Add(Pt(la)); res.Add(Pt(lb)); return res; }
            res.Add(Pt(p));
            return res;
        }

        private class WalkStep
        {
            public int U, V, W, K, KB;
            public bool Cap;
        }

        /// <summary>沿路网边界走查：每步 = 到达节点 V（经边 K）并从边 KB 离开；度为 1 的端点为 cap。</summary>
        private static List<List<WalkStep>> WalkSteps(List<V2> nodes, List<Edge> edges)
        {
            var adj = Adjacency(nodes, edges);
            var used = new HashSet<long>();
            var walks = new List<List<WalkStep>>();
            Func<int, int, long> key = delegate(int u, int v) { return ((long)u << 32) | (uint)v; };

            for (int k0 = 0; k0 < edges.Count; k0++)
            {
                int i0 = edges[k0].I, j0 = edges[k0].J;
                int[][] dirs = { new[] { i0, j0 }, new[] { j0, i0 } };
                foreach (int[] st in dirs)
                {
                    int u0 = st[0], v0 = st[1];
                    if (used.Contains(key(u0, v0))) continue;
                    var steps = new List<WalkStep>();
                    int u = u0, v = v0, k = k0, guard = 0;
                    while (!used.Contains(key(u, v)) && guard < 100000)
                    {
                        guard++;
                        used.Add(key(u, v));
                        var nb = adj[v];
                        int idx = nb.FindIndex(t => t.J == u && t.EdgeIdx == k);
                        int w, kb; bool cap;
                        if (nb.Count == 1)
                        {
                            w = nb[0].J; kb = nb[0].EdgeIdx; cap = true;
                        }
                        else
                        {
                            if (idx < 0) idx = 0;
                            Adj t = nb[((idx - 1) % nb.Count + nb.Count) % nb.Count];
                            w = t.J; kb = t.EdgeIdx; cap = false;
                        }
                        steps.Add(new WalkStep { U = u, V = v, W = w, K = k, KB = kb, Cap = cap });
                        u = v; v = w; k = kb;
                    }
                    if (steps.Count > 0) walks.Add(steps);
                }
            }
            return walks;
        }

        public static List<LoopPair> OutlineLoops(List<V2> nodes, List<Edge> edges,
            Func<int, double> halfOfEdge, Func<int, double> radiusAt, double minSeg = 0.01, double capExt = 0.0)
        {
            var lens = edges.Select(e => Dist(nodes[e.I], nodes[e.J])).ToList();
            var loops = new List<OutlineLoop>();
            foreach (var steps in WalkSteps(nodes, edges))
            {
                var pieces = new List<Piece>();
                foreach (var st in steps)
                {
                    V2 aDir = Unit(nodes[st.V] - nodes[st.U]);
                    V2 bDir = Unit(nodes[st.W] - nodes[st.V]);
                    double maxT = 0.45 * Math.Min(lens[st.K], lens[st.KB]);
                    pieces.AddRange(Corner(nodes[st.V], aDir, halfOfEdge(st.K), bDir, halfOfEdge(st.KB),
                        radiusAt(st.V), maxT, st.Cap, capExt));
                }
                loops.Add(PiecesToSegments(pieces, minSeg));
            }
            return NestLoops(loops.Where(l => l.Segs.Count >= 2).ToList());
        }

        // ---------------- 环带（路缘石/人行道）：平齐端头的简单多边形带 ----------------
        private class SideStep
        {
            public V2 Entry, Exit;
            public LoopSeg Seg;
            public bool IsCap;
        }

        private static List<SideStep> MakeSide(List<WalkStep> steps, List<V2> nodes, List<double> lens,
            Func<int, double> half, Func<int, double> rad)
        {
            var outp = new List<SideStep>();
            foreach (var st in steps)
            {
                V2 aDir = Unit(nodes[st.V] - nodes[st.U]);
                V2 bDir = Unit(nodes[st.W] - nodes[st.V]);
                double maxT = 0.45 * Math.Min(lens[st.K], lens[st.KB]);
                var pieces = Corner(nodes[st.V], aDir, half(st.K), bDir, half(st.KB), rad(st.V), maxT, st.Cap, 0.0);
                if (pieces.Count == 0)
                {
                    V2 v = nodes[st.V];
                    outp.Add(new SideStep { Entry = v, Exit = v, IsCap = st.Cap });
                    continue;
                }
                if (pieces.Count == 1)
                {
                    Piece pc = pieces[0];
                    if (pc.IsArc)
                        outp.Add(new SideStep
                        {
                            Entry = pc.A,
                            Exit = pc.B,
                            IsCap = false,
                            Seg = new LoopSeg { IsArc = true, A = pc.A, M = pc.M, B = pc.B }
                        });
                    else
                        outp.Add(new SideStep { Entry = pc.A, Exit = pc.A, IsCap = st.Cap });
                }
                else
                {
                    V2 p0 = pieces[0].A, p1 = pieces[pieces.Count - 1].A;
                    if (st.Cap)
                        outp.Add(new SideStep { Entry = p0, Exit = p1, IsCap = true });
                    else
                        outp.Add(new SideStep
                        {
                            Entry = p0,
                            Exit = p1,
                            IsCap = false,
                            Seg = new LoopSeg { IsArc = false, A = p0, B = p1 }
                        });
                }
            }
            return outp;
        }

        private static void AddPathSeg(List<LoopSeg> segs, ref V2 cur, ref bool hasCur, LoopSeg s, double minSeg)
        {
            if (!s.IsArc && Dist(s.A, s.B) <= 1e-7) return;
            if (hasCur)
            {
                double d = Dist(cur, s.A);
                if (d > 1e-7)
                {
                    if (d >= minSeg) segs.Add(new LoopSeg { IsArc = false, A = cur, B = s.A });
                    else
                    {
                        s = new LoopSeg { IsArc = s.IsArc, A = cur, M = s.M, B = s.B };
                        if (!s.IsArc && Dist(s.A, s.B) <= 1e-7) { cur = s.B; return; }
                    }
                }
            }
            segs.Add(s);
            cur = s.B;
            hasCur = true;
        }

        private static void AppendStep(List<LoopSeg> segs, ref V2 cur, ref bool hasCur, SideStep s, double minSeg)
        {
            if (s.Seg != null)
            {
                AddPathSeg(segs, ref cur, ref hasCur, s.Seg, minSeg);
                return;
            }
            if (hasCur && Dist(cur, s.Entry) > 1e-7)
                AddPathSeg(segs, ref cur, ref hasCur, new LoopSeg { IsArc = false, A = cur, B = s.Entry }, minSeg);
            cur = s.Exit;
        }

        private static OutlineLoop CloseLoop(List<LoopSeg> segs, double minSeg)
        {
            var list = segs.Where(s => s != null && (s.IsArc || Dist(s.A, s.B) > 1e-7)).ToList();
            if (list.Count == 0) return new OutlineLoop();
            var last = list[list.Count - 1];
            V2 firstA = list[0].A;
            if (Dist(last.B, firstA) > 1e-7)
            {
                if (Dist(last.B, firstA) >= minSeg)
                    list.Add(new LoopSeg { IsArc = false, A = last.B, B = firstA });
                else
                {
                    var f = list[0];
                    list[0] = new LoopSeg { IsArc = f.IsArc, A = last.B, M = f.M, B = f.B };
                }
            }
            return new OutlineLoop { Segs = list };
        }

        private class OpenPath
        {
            public List<LoopSeg> Segs = new List<LoopSeg>();
            public V2 Start, End;
        }

        /// <summary>从端点 a 的 cap 之后出发，沿边界走到端点 b 的 cap 之前（不包含端帽横线）。</summary>
        private static OpenPath BuildOpen(List<SideStep> side, int a, int b, double minSeg)
        {
            int n = side.Count;
            var p = new OpenPath();
            p.Start = side[a].Exit;
            V2 cur = p.Start;
            bool has = true;
            int j = (a + 1) % n, guard = 0;
            while (j != b && guard <= n)
            {
                guard++;
                SideStep s = side[j];
                AppendStep(p.Segs, ref cur, ref has, s, minSeg);
                cur = s.Exit;
                j = (j + 1) % n;
            }
            if (Dist(cur, side[b].Entry) > 1e-7 && Dist(cur, side[b].Entry) >= minSeg)
            {
                p.Segs.Add(new LoopSeg { IsArc = false, A = cur, B = side[b].Entry });
                cur = side[b].Entry;
            }
            p.End = cur;
            return p;
        }

        private static OutlineLoop BuildClosed(List<SideStep> side, double minSeg)
        {
            var segs = new List<LoopSeg>();
            V2 cur = side[0].Entry;
            bool has = true;
            foreach (var s in side)
            {
                AppendStep(segs, ref cur, ref has, s, minSeg);
                cur = s.Exit;
            }
            return CloseLoop(segs, minSeg);
        }

        /// <summary>
        /// 环带多边形（无洞口、端头平齐）：outer 区域 − inner 区域，其中 outer 为内层多偏移 band 宽度的轮廓。
        /// 在道路端点（cap）处切断成简单多边形带（端面与车行道平齐、不外凸、无横跨端面的封口条）；
        /// 无端点的封闭边界（如环路包围的地块）生成带洞的真环。返回的 LoopPair 可直接做楼板轮廓。
        /// </summary>
        public static List<LoopPair> BandLoops(List<V2> nodes, List<Edge> edges,
            Func<int, double> halfOuter, Func<int, double> radOuter,
            Func<int, double> halfInner, Func<int, double> radInner, double minSeg = 0.01)
        {
            var outp = new List<LoopPair>();
            var lens = edges.Select(e => Dist(nodes[e.I], nodes[e.J])).ToList();
            foreach (var steps in WalkSteps(nodes, edges))
            {
                var o = MakeSide(steps, nodes, lens, halfOuter, radOuter);
                var inn = MakeSide(steps, nodes, lens, halfInner, radInner);
                if (o.Count != steps.Count || inn.Count != steps.Count) continue;
                var caps = new List<int>();
                for (int i = 0; i < o.Count; i++) if (o[i].IsCap) caps.Add(i);
                if (caps.Count == 0)
                {
                    var O = BuildClosed(o, minSeg);
                    var I = BuildClosed(inn, minSeg);
                    if (O.Segs.Count < 2 || I.Segs.Count < 2) continue;
                    double aO = Math.Abs(PolygonArea(LoopPoints(O)));
                    double aI = Math.Abs(PolygonArea(LoopPoints(I)));
                    if (Math.Abs(aO - aI) < 1e-6) continue;
                    if (aO >= aI) outp.Add(new LoopPair { Outer = O, Holes = new List<OutlineLoop> { I } });
                    else outp.Add(new LoopPair { Outer = I, Holes = new List<OutlineLoop> { O } });
                    continue;
                }
                for (int ci = 0; ci < caps.Count; ci++)
                {
                    int a = caps[ci];
                    int b = caps[(ci + 1) % caps.Count];
                    var po = BuildOpen(o, a, b, minSeg);
                    var pi = BuildOpen(inn, a, b, minSeg);
                    var segs = new List<LoopSeg>();
                    segs.AddRange(po.Segs);
                    // 端头切边：外边界 → 内边界（与车行道端面平齐）
                    if (Dist(po.End, pi.End) > 1e-7)
                        segs.Add(new LoopSeg { IsArc = false, A = po.End, B = pi.End });
                    // 内边界反向走回
                    for (int k = pi.Segs.Count - 1; k >= 0; k--)
                    {
                        var s = pi.Segs[k];
                        if (!s.IsArc) segs.Add(new LoopSeg { IsArc = false, A = s.B, B = s.A });
                        else segs.Add(new LoopSeg { IsArc = true, A = s.B, M = s.M, B = s.A });
                    }
                    if (Dist(pi.Start, po.Start) > 1e-7)
                        segs.Add(new LoopSeg { IsArc = false, A = pi.Start, B = po.Start });
                    var loop = CloseLoop(segs, minSeg);
                    if (loop.Segs.Count >= 3 && Math.Abs(PolygonArea(LoopPoints(loop))) > 1e-6)
                        outp.Add(new LoopPair { Outer = loop, Holes = new List<OutlineLoop>() });
                }
            }
            return outp;
        }

        private static OutlineLoop PiecesToSegments(List<Piece> pieces, double minSeg)
        {
            var segs = new List<LoopSeg>();
            var loop = new OutlineLoop { Segs = segs };
            if (pieces.Count == 0) return loop;
            int n = pieces.Count;
            V2 cur = pieces[0].Exit;
            for (int oi = 0; oi < n; oi++)
            {
                Piece pc = pieces[(oi + 1) % n];
                V2 e = pc.Entry;
                V2 start;
                if (Dist(cur, e) >= minSeg)
                {
                    segs.Add(new LoopSeg { IsArc = false, A = cur, B = e });
                    start = e;
                }
                else start = cur;
                if (pc.IsArc)
                {
                    segs.Add(new LoopSeg { IsArc = true, A = start, M = pc.M, B = pc.B });
                    cur = pc.B;
                }
                else
                {
                    cur = start;
                }
            }
            if (segs.Count > 0)
            {
                V2 first = segs[0].A;
                LoopSeg last = segs[segs.Count - 1];
                V2 end = last.B;
                if (Dist(end, first) > 1e-9)
                {
                    if (Dist(end, first) >= minSeg)
                        segs.Add(new LoopSeg { IsArc = false, A = end, B = first });
                    else
                        last.B = first;
                }
            }
            loop.Segs = segs.Where(s => !(!s.IsArc && Dist(s.A, s.B) < minSeg)).ToList();
            return loop;
        }

        public static List<V2> LoopPoints(OutlineLoop loop, int arcN = 8)
        {
            var pts = new List<V2>();
            foreach (var s in loop.Segs)
            {
                if (!s.IsArc) pts.Add(s.A);
                else
                {
                    var ap = ArcPoints(s.A, s.M, s.B, arcN);
                    for (int i = 0; i < ap.Count - 1; i++) pts.Add(ap[i]);
                }
            }
            return pts;
        }

        public static OutlineLoop ReverseLoop(OutlineLoop loop)
        {
            var outp = new OutlineLoop();
            for (int i = loop.Segs.Count - 1; i >= 0; i--)
            {
                var s = loop.Segs[i];
                if (!s.IsArc) outp.Segs.Add(new LoopSeg { IsArc = false, A = s.B, B = s.A });
                else outp.Segs.Add(new LoopSeg { IsArc = true, A = s.B, M = s.M, B = s.A });
            }
            return outp;
        }

        private class Outer
        {
            public OutlineLoop Loop;
            public List<V2> Pts;
            public List<OutlineLoop> Holes = new List<OutlineLoop>();
            public double Area;
        }

        private static List<LoopPair> NestLoops(List<OutlineLoop> loops)
        {
            var outers = new List<Outer>();
            var holes = new List<KeyValuePair<OutlineLoop, List<V2>>>();
            foreach (var lp in loops)
            {
                var pts = LoopPoints(lp);
                double a = PolygonArea(pts);
                if (Math.Abs(a) < 1e-6) continue;
                if (a < 0)
                {
                    var rp = new List<V2>(pts); rp.Reverse();
                    outers.Add(new Outer { Loop = ReverseLoop(lp), Pts = rp, Area = -a });
                }
                else
                {
                    holes.Add(new KeyValuePair<OutlineLoop, List<V2>>(ReverseLoop(lp), pts));
                }
            }
            foreach (var h in holes)
            {
                V2 probe = h.Value[0];
                Outer best = null;
                foreach (var o in outers)
                {
                    if (PointInPolygon(probe, o.Pts) && (best == null || o.Area < best.Area)) best = o;
                }
                if (best != null) best.Holes.Add(h.Key);
            }
            return outers.Select(o => new LoopPair { Outer = o.Loop, Holes = o.Holes }).ToList();
        }

        // ---------------- 折线工具 ----------------
        public static double PolylineLength(List<V2> pts)
        {
            double s = 0;
            for (int i = 0; i < pts.Count - 1; i++) s += Dist(pts[i], pts[i + 1]);
            return s;
        }

        public static V2 PointAt(List<V2> pts, double s, out V2 dir)
        {
            if (pts == null || pts.Count == 0) { dir = new V2(1, 0); return default(V2); }
            if (pts.Count == 1) { dir = new V2(1, 0); return pts[0]; }
            double acc = 0.0;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                double l = Dist(pts[i], pts[i + 1]);
                if (acc + l >= s || i == pts.Count - 2)
                {
                    double t = l < EPS ? 0.0 : Math.Min(Math.Max((s - acc) / l, 0.0), 1.0);
                    dir = Unit(pts[i + 1] - pts[i]);
                    return pts[i] + (pts[i + 1] - pts[i]) * t;
                }
                acc += l;
            }
            dir = new V2(1, 0);
            return pts[pts.Count - 1];
        }

        public static List<V2> SubPolyline(List<V2> pts, double s0, double s1)
        {
            var outp = new List<V2>();
            if (s1 <= s0) return outp;
            V2 dir;
            outp.Add(PointAt(pts, s0, out dir));
            double acc = 0.0;
            for (int i = 0; i < pts.Count - 1; i++)
            {
                acc += Dist(pts[i], pts[i + 1]);
                if (s0 < acc && acc < s1) outp.Add(pts[i + 1]);
            }
            outp.Add(PointAt(pts, s1, out dir));
            return outp;
        }

        public static List<V2> OffsetPolyline(List<V2> pts, double d)
        {
            int n = pts.Count;
            if (n < 2) return new List<V2>(pts);
            // 闭合折线：按环处理（首尾点按相邻边计算斜接，不产生切口）
            if (n >= 4 && Dist(pts[0], pts[n - 1]) < 1e-6)
            {
                int m = n - 1;
                var ring = new List<V2>();
                for (int i = 0; i < m; i++)
                {
                    V2 prev = pts[(i - 1 + m) % m], cur = pts[i], next = pts[i + 1];
                    V2 d0 = Unit(cur - prev), d1 = Unit(next - cur);
                    V2 s = Left(d0) + Left(d1);
                    V2 nb = Len(s) < 1e-9 ? Left(d0) : Unit(s);
                    double c = Dot(nb, Left(d0));
                    double k = Math.Abs(c) > 0.2 ? d / c : d;
                    ring.Add(cur + nb * k);
                }
                ring.Add(ring[0]);
                return ring;
            }
            var outp = new List<V2>();
            for (int i = 0; i < n; i++)
            {
                if (i == 0)
                {
                    V2 dd = Unit(pts[1] - pts[0]);
                    outp.Add(pts[0] + Left(dd) * d);
                }
                else if (i == n - 1)
                {
                    V2 dd = Unit(pts[n - 1] - pts[n - 2]);
                    outp.Add(pts[n - 1] + Left(dd) * d);
                }
                else
                {
                    V2 d0 = Unit(pts[i] - pts[i - 1]);
                    V2 d1 = Unit(pts[i + 1] - pts[i]);
                    V2 nb = Unit(Left(d0) + Left(d1));
                    double c = Dot(nb, Left(d0));
                    double k = Math.Abs(c) > 0.2 ? d / c : d;
                    outp.Add(pts[i] + nb * k);
                }
            }
            return outp;
        }

        public static List<V2> StripPolygon(List<V2> pts, double w, double off = 0.0)
        {
            int n = pts.Count;
            bool closed = n >= 4 && Dist(pts[0], pts[n - 1]) < 1e-6;
            if (closed)
            {
                var left = OffsetPolyline(pts, off + w / 2.0);
                var right = OffsetPolyline(pts, off - w / 2.0);
                var polyC = new List<V2>();
                for (int i = 0; i < right.Count - 1; i++) polyC.Add(right[i]);
                for (int i = left.Count - 2; i >= 0; i--) polyC.Add(left[i]);
                if (PolygonArea(polyC) < 0) polyC.Reverse();
                return polyC;
            }
            var leftO = OffsetPolyline(pts, off + w / 2.0);
            var rightO = OffsetPolyline(pts, off - w / 2.0);
            leftO.Reverse();
            var poly = new List<V2>(rightO);
            poly.AddRange(leftO);
            if (PolygonArea(poly) < 0) poly.Reverse();
            return poly;
        }

        /// <summary>线状标线/墙体几何：中心线 + 宽度（米）。</summary>
        public struct Strip
        {
            public List<V2> Line;
            public double Width;
            public Strip(List<V2> line, double width) { Line = line; Width = width; }
        }

        /// <summary>把四边形（矩形/平行四边形）还原成中心线 + 宽度。</summary>
        public static Strip? PolyToStrip(List<V2> poly)
        {
            if (poly == null || poly.Count != 4) return null;
            var len = new double[4];
            for (int i = 0; i < 4; i++) len[i] = Dist(poly[i], poly[(i + 1) % 4]);
            int e0 = 0;
            for (int i = 1; i < 4; i++) if (len[i] < len[e0]) e0 = i;
            int e1 = -1;
            for (int i = 0; i < 4; i++)
            {
                if (i == e0) continue;
                if ((i + 1) % 4 == e0 || (e0 + 1) % 4 == i) continue;
                if (e1 < 0 || len[i] < len[e1]) e1 = i;
            }
            if (e1 < 0) return null;
            V2 m0 = (poly[e0] + poly[(e0 + 1) % 4]) * 0.5;
            V2 m1 = (poly[e1] + poly[(e1 + 1) % 4]) * 0.5;
            double w = (len[e0] + len[e1]) * 0.5;
            if (Dist(m0, m1) < 1e-6 || w < 1e-6) return null;
            return new Strip(new List<V2> { m0, m1 }, w);
        }

        /// <summary>人行横道：每条斑马线 = 中心线（长 5m）+ 宽度。</summary>
        public static List<Strip> ZebraStrips(V2 center, V2 d, double roadW, double length = 5.0, double stripe = 0.45, double gap = 0.6, double margin = 0.3)
        {
            var outp = new List<Strip>();
            V2 n = Left(d);
            double usable = roadW - 2 * margin;
            int k = (int)((usable + gap) / (stripe + gap));
            if (k < 1) return outp;
            double total = k * stripe + (k - 1) * gap;
            for (int i = 0; i < k; i++)
            {
                double off = -total / 2.0 + stripe / 2.0 + i * (stripe + gap);
                V2 c = center + n * off;
                V2 a = c - d * (length / 2.0), b = c + d * (length / 2.0);
                outp.Add(new Strip(new List<V2> { a, b }, stripe));
            }
            return outp;
        }

        public struct Range
        {
            public double S0, S1;
        }

        public static List<Range> DashRanges(double length, double dash, double gap, double start = 0.0)
        {
            var outp = new List<Range>();
            double s = start;
            while (s < length - 1e-6)
            {
                double e = Math.Min(s + dash, length);
                if (e - s > 0.3) outp.Add(new Range { S0 = s, S1 = e });
                s += dash + gap;
            }
            return outp;
        }

        public static List<V2> Rect(V2 center, V2 d, double along, double across)
        {
            V2 n = Left(d);
            V2 a = d * (along / 2.0);
            V2 b = n * (across / 2.0);
            return new List<V2>
            {
                center - a - b, center + a - b, center + a + b, center - a + b
            };
        }

        /// <summary>
        /// GB 5768.3 导向箭头（直行）：按 6m 标准箭头比例缩放。
        /// 标准尺寸（600cm）：箭杆宽 30、箭杆长 360；箭头三角形宽 90、长 240；总面积 2.16m²。
        /// </summary>
        public static List<V2> ArrowPolygon(V2 tip, V2 d, double length = 6.0, double headLen = -1, double headW = -1, double shaftW = -1)
        {
            double s = length / 6.0;
            if (headLen <= 0) headLen = 2.40 * s;
            if (headW <= 0) headW = 0.90 * s;
            if (shaftW <= 0) shaftW = 0.30 * s;
            V2 n = Left(d);
            V2 baseP = tip - d * length;       // 箭尾
            V2 neck = tip - d * headLen;       // 箭头三角形底边（与箭杆相接处）
            var pts = new List<V2>
            {
                tip,
                neck + n * (headW / 2.0),
                neck + n * (shaftW / 2.0),
                baseP + n * (shaftW / 2.0),
                baseP - n * (shaftW / 2.0),
                neck - n * (shaftW / 2.0),
                neck - n * (headW / 2.0)
            };
            if (PolygonArea(pts) < 0) pts.Reverse();
            return pts;
        }

        /// <summary>
        /// 直行 + 右转组合导向箭头（GB 5768.3-2009 图44 线35「前方直行或右转」，600cm 标准尺寸，单一连体多边形）：
        /// 直行箭杆宽 30、长 360，直行箭头 90×240；右转分支自箭杆右侧（距箭尾 40~160）以 45° 斜出宽 120 斜带，
        /// 右端为竖向细长三角箭头（底高 310：上翼 100 + 60 + 60 + 下翼 90，尖端外伸 40，尖高 180）。
        /// 整图 600 × 180（含左翼 -45 ~ 右尖 +135，按包围盒居中偏移 -45）。总面积 3.74m²。
        /// </summary>
        public static List<V2> ArrowPolygonStraightRight(V2 tip, V2 d, double length = 6.0)
        {
            double s = length / 6.0;
            V2 r = -Left(d);   // 行驶方向右侧（Right(d) = -Left(d)）
            // a：自箭尖沿箭尾方向的距离；b：横向（右为正）。箭头图形整体按包围盒居中（b 偏移 -45cm）
            Func<double, double, V2> W = delegate(double a, double b) { return tip + d * (-a * s) + r * (b * s); };
            var pts = new List<V2>
            {
                W(6.00, -0.60),   // 箭杆尾端 左
                W(6.00, -0.30),   // 箭杆尾端 右
                W(5.60, -0.30),   // 右转分支下缘接箭杆（距尾 40cm）
                W(4.80,  0.50),   // 下缘 45° 至右转箭头底边（距底 120cm）
                W(5.70,  0.50),   // 右转箭头 下翼
                W(4.20,  0.90),   // 右转箭头 尖端（距底边 40cm，尖高 180cm）
                W(2.60,  0.50),   // 右转箭头 上翼
                W(3.60,  0.50),   // 右转箭头底边 转回上缘（距底 240cm）
                W(4.40, -0.30),   // 上缘 45° 回接箭杆（距尾 160cm）
                W(2.40, -0.30),   // 直行箭头底边 右
                W(2.40,  0.00),   // 直行箭头 右翼（宽 90）
                W(0.00, -0.45),   // 直行箭尖
                W(2.40, -0.90),   // 直行箭头 左翼
                W(2.40, -0.60)    // 直行箭头底边 左（收至箭杆边）
            };
            if (PolygonArea(pts) < 0) pts.Reverse();
            return pts;
        }

        /// <summary>
        /// 车道数：双向=每向车道数 round(半宽/车道宽)；单向(oneWay=true)=整幅车道数 round(全宽/车道宽)。
        /// </summary>
        public static int LanesPerSide(double w, double laneW = LANE_W, bool oneWay = false)
        {
            if (laneW < 0.5) laneW = LANE_W;
            // 四舍五入远离零（避免 17.5m 这类临界值被银行家舍入少吃一条车道）
            if (oneWay) return Math.Max(1, (int)Math.Round(w / laneW, MidpointRounding.AwayFromZero));
            return Math.Max(1, (int)Math.Round(w / 2.0 / laneW, MidpointRounding.AwayFromZero));
        }

        public static List<List<V2>> Zebra(V2 center, V2 d, double roadW, double length = 5.0, double stripe = 0.45, double gap = 0.6, double margin = 0.3)
        {
            var outp = new List<List<V2>>();
            V2 n = Left(d);
            double usable = roadW - 2 * margin;
            int k = (int)((usable + gap) / (stripe + gap));
            if (k < 1) return outp;
            double total = k * stripe + (k - 1) * gap;
            for (int i = 0; i < k; i++)
            {
                double off = -total / 2.0 + stripe / 2.0 + i * (stripe + gap);
                outp.Add(Rect(center + n * off, d, length, stripe));
            }
            return outp;
        }

        public static List<List<V2>> BoxJunction(V2 p0, V2 p1, double lineW = 0.15, double step = 1.5)
        {
            double x0 = Math.Min(p0.X, p1.X), x1 = Math.Max(p0.X, p1.X);
            double y0 = Math.Min(p0.Y, p1.Y), y1 = Math.Max(p0.Y, p1.Y);
            var polys = new List<List<V2>>();
            V2[] corners = { new V2(x0, y0), new V2(x1, y0), new V2(x1, y1), new V2(x0, y1) };
            for (int i = 0; i < 4; i++)
            {
                V2 a = corners[i], b = corners[(i + 1) % 4];
                V2 d = Unit(b - a);
                polys.Add(Rect((a + b) * 0.5, d, Dist(a, b) + lineW, lineW));
            }
            double wdt = x1 - x0, hgt = y1 - y0;
            double[][] edges = {
                new double[] { x0, y0, x1, y0 },
                new double[] { x1, y0, x1, y1 },
                new double[] { x1, y1, x0, y1 },
                new double[] { x0, y1, x0, y0 }
            };
            foreach (int sgn in new[] { 1, -1 })
            {
                double c = -hgt;
                while (c < wdt)
                {
                    var pts = new List<V2>();
                    foreach (var e in edges)
                    {
                        double xa = e[0], ya = e[1], xb = e[2], yb = e[3];
                        double fa, fb;
                        if (sgn > 0)
                        {
                            fa = (xa - x0) - (ya - y0) - c;
                            fb = (xb - x0) - (yb - y0) - c;
                        }
                        else
                        {
                            fa = (xa - x0) + (ya - y1) - c;
                            fb = (xb - x0) + (yb - y1) - c;
                        }
                        if ((fa <= 0 && 0 <= fb) || (fb <= 0 && 0 <= fa))
                        {
                            if (Math.Abs(fb - fa) > 1e-12)
                            {
                                double t = fa / (fa - fb);
                                V2 r = new V2(xa + (xb - xa) * t, ya + (yb - ya) * t);
                                bool dup = false;
                                foreach (var q in pts) if (Dist(r, q) <= 1e-6) { dup = true; break; }
                                if (!dup) pts.Add(r);
                            }
                        }
                    }
                    if (pts.Count >= 2 && Dist(pts[0], pts[1]) > 0.3)
                    {
                        V2 a = pts[0], b = pts[1];
                        polys.Add(Rect((a + b) * 0.5, Unit(b - a), Dist(a, b), lineW));
                    }
                    c += step;
                }
            }
            return polys;
        }

        public static double[] LoopsBbox(List<LoopPair> loopsList)
        {
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            bool any = false;
            foreach (var lp in loopsList)
            {
                foreach (var p in LoopPoints(lp.Outer, 4))
                {
                    any = true;
                    if (p.X < minX) minX = p.X;
                    if (p.Y < minY) minY = p.Y;
                    if (p.X > maxX) maxX = p.X;
                    if (p.Y > maxY) maxY = p.Y;
                }
            }
            if (!any) return null;
            return new[] { minX, minY, maxX, maxY };
        }

        /// <summary>闭合轮廓：把若干曲线（起点, 终点）首尾相接排序。</summary>
        public static void OrderCurves(List<KeyValuePair<V2, V2>> ends, double tol,
            out List<List<CurveUse>> closed, out List<List<CurveUse>> opened)
        {
            closed = new List<List<CurveUse>>();
            opened = new List<List<CurveUse>>();
            var left = new HashSet<int>(Enumerable.Range(0, ends.Count));
            while (left.Count > 0)
            {
                int i = left.Min();
                left.Remove(i);
                var grp = new List<CurveUse> { new CurveUse { Index = i, Reversed = false } };
                V2 head = ends[i].Key, tail = ends[i].Value;
                bool grew = true;
                while (grew && Dist(head, tail) > tol)
                {
                    grew = false;
                    foreach (int j in left.OrderBy(x => x).ToList())
                    {
                        V2 a = ends[j].Key, b = ends[j].Value;
                        if (Dist(tail, a) <= tol) { grp.Add(new CurveUse { Index = j, Reversed = false }); tail = b; }
                        else if (Dist(tail, b) <= tol) { grp.Add(new CurveUse { Index = j, Reversed = true }); tail = a; }
                        else if (Dist(head, b) <= tol) { grp.Insert(0, new CurveUse { Index = j, Reversed = false }); head = a; }
                        else if (Dist(head, a) <= tol) { grp.Insert(0, new CurveUse { Index = j, Reversed = true }); head = b; }
                        else continue;
                        left.Remove(j);
                        grew = true;
                        break;
                    }
                }
                if (Dist(head, tail) <= tol && (grp.Count > 1 || Dist(ends[i].Key, ends[i].Value) <= tol))
                    closed.Add(grp);
                else
                    opened.Add(grp);
            }
        }

        /// <summary>曲线离散点抽稀：相邻点间距至少 step（保留首尾）。</summary>
        public static List<V2> ThinPolyline(List<V2> pts, double step = 1.0)
        {
            if (pts.Count <= 2) return new List<V2>(pts);
            var outp = new List<V2> { pts[0] };
            for (int i = 1; i < pts.Count - 1; i++)
            {
                if (Dist(outp[outp.Count - 1], pts[i]) >= step) outp.Add(pts[i]);
            }
            if (Dist(outp[outp.Count - 1], pts[pts.Count - 1]) < step * 0.3 && outp.Count > 1)
                outp[outp.Count - 1] = pts[pts.Count - 1];
            else
                outp.Add(pts[pts.Count - 1]);
            return outp;
        }
    }
}
