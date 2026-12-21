using System;
using System.Collections.Generic;
using System.Linq;

namespace RoadBuilder
{
    /// <summary>道路生成参数（对应 road-builder 的 default_params）。</summary>
    public class RoadParams
    {
        public int Preset = 2;          // 旧版预设（已从界面移除；仅用于兼容旧存档与半径迁移）
        public double Width = 8.0;      // 车行道总宽（米）：双向=2×每向车道数×车道宽；单向=车道数×车道宽
        public bool LockSame = true;
        // ── 车道方式（新版界面） ──
        public bool OneWay = false;     // true=单向（整幅同向行车）；false=双向
        public bool OneWayReverse = false; // 单向行驶方向：false=沿中心线绘制方向（起点→终点）；true=反向
        public double LaneW = 3.5;      // 每车道宽（米）
        public int Lanes = 1;           // 手动车道数：双向=每向车道数；单向=总车道数
        public bool LaneMode = false;   // true=使用新版「方向+车道数」参数（旧存档无此字段=false，打开窗口时自动迁移）
        public bool Curb = true;
        public bool Walk = true;
        public double WalkW = 2.0;
        public int Corner = 0;
        public double Radius = 3.0;      // 默认转角半径（所有路口/折弯的初始值）
        /// <summary>逐个路口/折弯单独设置的转角半径（米）：key = 路网节点索引（字符串），缺省则跟随默认 Radius。</summary>
        public Dictionary<string, double> NodeRadius = new Dictionary<string, double>();
        public bool Base = true;
        public double BaseT = 0.25;
        public double PaveT = 0.20;
        public double CurbH = 0.15;
        public bool Marks = true;
        public bool MCenter = true;
        public bool MEdge = true;
        public bool MLane = true;
        public bool MStop = true;
        public bool MZebra = true;
        public bool MArrow = true;
        public double ArrowGap = 19.1;
        public double ArrowRange = 100.0; // 导向箭头布置范围（米，距路口）；默认 100 = 只在路口附近布置（现实常规做法）；0 = 整条路全程
        public bool Lights = false;
        public double LightGap = 20.0;
        public double LightOff = 0.75;
        public int LightSide = 0;
        public bool Trees = false;
        public double TreeGap = 6.0;
        public double TreeOff = 0.75;
        public int TreeSide = 0;
        public bool DeleteLines = true;
        public double Elev = 0.0;

        public RoadParams Clone()
        {
            return (RoadParams)MemberwiseClone();
        }

        public void CopyFrom(RoadParams o)
        {
            if (o == null) return;
            Preset = o.Preset; Width = o.Width; LockSame = o.LockSame;
            OneWay = o.OneWay; OneWayReverse = o.OneWayReverse; LaneW = o.LaneW; Lanes = o.Lanes; LaneMode = o.LaneMode;
            Curb = o.Curb; Walk = o.Walk; WalkW = o.WalkW;
            Corner = o.Corner; Radius = o.Radius;
            NodeRadius = o.NodeRadius != null ? new Dictionary<string, double>(o.NodeRadius) : new Dictionary<string, double>();
            Base = o.Base; BaseT = o.BaseT; PaveT = o.PaveT; CurbH = o.CurbH;
            Marks = o.Marks; MCenter = o.MCenter; MEdge = o.MEdge; MLane = o.MLane;
            MStop = o.MStop; MZebra = o.MZebra; MArrow = o.MArrow; ArrowGap = o.ArrowGap; ArrowRange = o.ArrowRange;
            Lights = o.Lights; LightGap = o.LightGap; LightOff = o.LightOff; LightSide = o.LightSide;
            Trees = o.Trees; TreeGap = o.TreeGap; TreeOff = o.TreeOff; TreeSide = o.TreeSide;
            DeleteLines = o.DeleteLines; Elev = o.Elev;
        }
    }

    public class PresetDef
    {
        public string Name;
        public double Width, WalkW, Radius;
        public PresetDef(string name, double w, double walk, double r) { Name = name; Width = w; WalkW = walk; Radius = r; }
    }

    public static class RoadConst
    {
        public static readonly PresetDef[] Presets =
        {
            new PresetDef("建筑内部道路", 4.0, 0.0, 3.0),
            new PresetDef("小区道路", 6.0, 1.5, 6.0),
            new PresetDef("园区道路", 8.0, 2.0, 9.0),
            new PresetDef("双向四车道", 14.0, 2.5, 12.0),
            new PresetDef("双向六车道", 21.0, 3.0, 15.0)
        };

        /// <summary>转角半径预设（给不确定填多少的用户直接选）：按场景给常用值。</summary>
        public class RadiusPresetDef
        {
            public string Name;
            public string Short;
            public double Radius;
            public string Note;
            public RadiusPresetDef(string name, double r, string note, string shortName = null)
            {
                Name = name; Radius = r; Note = note;
                Short = string.IsNullOrEmpty(shortName) ? name : shortName;
            }
        }

        public static readonly RadiusPresetDef[] RadiusPresets =
        {
            new RadiusPresetDef("建筑内部 / 小区道路", 6.0, "小型车为主，缘石转弯半径最小约 6 m；要通行消防车建议 9~12 m。", "小区/建筑内部"),
            new RadiusPresetDef("园区 / 厂区道路", 9.0, "货车、消防车需转弯，常用 9~12 m。", "园区/厂区"),
            new RadiusPresetDef("城市支路", 12.0, "支路 / 次干路常用 9~12 m。", "城市支路"),
            new RadiusPresetDef("城市次干路", 15.0, "次干路常用 12~15 m。", "城市次干路"),
            new RadiusPresetDef("城市主干路", 20.0, "主干路大型车多，常用 15~25 m。", "城市主干路")
        };

        public static int FindRadiusPreset(double r)
        {
            for (int i = 0; i < RadiusPresets.Length; i++)
                if (Math.Abs(RadiusPresets[i].Radius - r) < 0.01) return i;
            return -1;
        }

        public static readonly string[] CornerNames = { "常规", "紧凑", "舒展", "自定义" };
        // null = 自定义（用参数里的数值）
        public static readonly double?[] CornerK = { 1.0, 0.6, 1.5, (double?)null };

        public const double ZebraLen = 5.0;

        public static RoadParams DefaultParams()
        {
            // 默认：双向 2 车道（每向 1 车道 × 3.5m = 车行道宽 7m）、人行道 2m、转角半径 9m
            var p = new RoadParams();
            p.Preset = 2;
            p.OneWay = false; p.LaneW = 3.5; p.Lanes = 1; p.LaneMode = true;
            p.Width = p.LaneW * p.Lanes * 2.0;
            p.Walk = true; p.WalkW = 2.0; p.Curb = true;
            p.Corner = 0; p.Radius = 9.0;
            return p;
        }

        public static double CornerRadius(RoadParams p)
        {
            double? k = (p.Corner >= 0 && p.Corner < CornerK.Length) ? CornerK[p.Corner] : 1.0;
            if (p.LaneMode) return Math.Max(0.3, p.Radius * (k ?? 1.0));   // 新版：界面里直接填半径
            double presetR = (p.Preset >= 0 && p.Preset < Presets.Length) ? Presets[p.Preset].Radius : 6.0;
            return k.HasValue ? presetR * k.Value : p.Radius;              // 旧存档（按旧预设效果换算）
        }

        /// <summary>某节点（路口/折弯）的转角半径：单独设置了用单独值，否则用默认值。</summary>
        public static double RadiusAt(RoadParams p, int node)
        {
            double v;
            if (p != null && p.LaneMode && p.NodeRadius != null && p.NodeRadius.TryGetValue(node.ToString(), out v))
                return Math.Max(0.3, v);
            return CornerRadius(p);
        }

        public static double TotalWidth(RoadParams p, double? w = null)
        {
            double ww = w.HasValue ? w.Value : p.Width;
            double curb = p.Curb ? Geo.CURB_W : 0.0;
            double walk = p.Walk ? p.WalkW : 0.0;
            return ww + 2 * curb + 2 * walk;
        }
    }

    public class MarkPoly
    {
        public string Color;
        /// <summary>yellow=黄色标线；grid=禁停网格；whiteEdge=白色边线/分道线；zebra=斑马线；stop=停止线；arrow=导向箭头。</summary>
        public string Kind;
        public List<V2> Poly;
        /// <summary>中心线（米），仅线状标线有。</summary>
        public List<V2> Line;
        /// <summary>线宽（米），仅线状标线有。</summary>
        public double Width;
        public MarkPoly(string color, List<V2> poly)
        {
            Color = color;
            Poly = poly;
            Kind = color == "yellow" ? "yellow" : "whiteOther";
        }
    }

    public struct Placed
    {
        public V2 Pt, Face;
        public Placed(V2 pt, V2 face) { Pt = pt; Face = face; }
    }

    public class RoadRowInfo
    {
        public int Net, Index;
        public double Len;
    }

    /// <summary>有转角（需要半径）的路网节点：路口（交汇）/ 折弯（中心线拐弯）。</summary>
    public class CornerNodeInfo
    {
        public int Index;
        public string Kind;
        public int Degree;
        public double X, Y;
        /// <summary>交汇/折弯所在道路名（与左侧道路表一致，如「道路3 × 道路4」）。</summary>
        public string Roads;
    }

    public class RoadProfileLine
    {
        public int Net, Index;
        public double Len, Width;
    }

    public class RoadPlan
    {
        public List<V2> Nodes = new List<V2>();
        public List<Edge> Edges = new List<Edge>();
        public List<List<int>> Chains = new List<List<int>>();
        public Dictionary<string, List<LoopPair>> Layers = new Dictionary<string, List<LoopPair>>();
        /// <summary>环带（路缘石/人行道）的平齐端头 CAD 多边形，直接用于楼板轮廓。</summary>
        public Dictionary<string, List<LoopPair>> Bands = new Dictionary<string, List<LoopPair>>();
        public List<MarkPoly> Marks = new List<MarkPoly>();
        public List<Placed> Lights = new List<Placed>();
        public List<Placed> Trees = new List<Placed>();
        public int StatRoads, StatJunctions, StatNodes, StatNetworks;
    }

    public static class RoadGeo
    {
        /// <summary>对话框里的道路列表：[(路网序号, 道路序号, 长度)]，顺序与 PlanRoad 的 widths 一致。</summary>
        public static List<RoadRowInfo> RoadList(List<List<V2>> polylines, double tol = 0.05)
        {
            List<V2> nodes; List<Edge> edges;
            Geo.BuildNetwork(polylines, tol, out nodes, out edges);
            var outp = new List<RoadRowInfo>();
            if (edges.Count == 0) return outp;
            var chains = Geo.RoadChains(nodes, edges);
            var parent = new int[nodes.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            Func<int, int> find = delegate(int x)
            {
                while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
                return x;
            };
            foreach (var e in edges) parent[find(e.I)] = find(e.J);
            var netIds = new Dictionary<int, int>();
            var out0 = new List<KeyValuePair<int, double>>();
            foreach (var ch in chains)
            {
                int r = find(ch[0]);
                if (!netIds.ContainsKey(r)) netIds[r] = netIds.Count + 1;
                var pts = ch.Select(i => nodes[i]).ToList();
                out0.Add(new KeyValuePair<int, double>(netIds[r], Geo.PolylineLength(pts)));
            }
            var counter = new Dictionary<int, int>();
            foreach (var kv in out0)
            {
                int c = 0;
                counter.TryGetValue(kv.Key, out c);
                c++;
                counter[kv.Key] = c;
                outp.Add(new RoadRowInfo { Net = kv.Key, Index = c, Len = kv.Value });
            }
            return outp;
        }

        /// <summary>列出需要转角的节点（路口 degree>=3、折弯 degree==2 且非直线）；端点/直线节点不列。
        /// Roads 为该节点相邻各边所属道路名（与道路列表一致）。</summary>
        public static List<CornerNodeInfo> CornerNodes(List<List<V2>> polylines, double tol = 0.05)
        {
            var outp = new List<CornerNodeInfo>();
            List<V2> nodes; List<Edge> edges;
            Geo.BuildNetwork(polylines, tol, out nodes, out edges);
            if (edges.Count == 0) return outp;
            var adj = Geo.Adjacency(nodes, edges);
            var chains = Geo.RoadChains(nodes, edges);
            var chainOf = ChainIndexOf(edges, chains);
            // 道路标签：与 RoadList 相同的「路网 → 道路」编号
            var labels = new string[chains.Count];
            if (nodes.Count > 0 && chains.Count > 0)
            {
                var parent = new int[nodes.Count];
                for (int i = 0; i < parent.Length; i++) parent[i] = i;
                Func<int, int> find = delegate(int x)
                {
                    while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
                    return x;
                };
                foreach (var e in edges) parent[find(e.I)] = find(e.J);
                var netIds = new Dictionary<int, int>();
                var netOfChain = new int[chains.Count];
                foreach (var ch in chains)
                {
                    int r = find(ch[0]);
                    if (!netIds.ContainsKey(r)) netIds[r] = netIds.Count + 1;
                }
                var counter = new Dictionary<int, int>();
                for (int ci = 0; ci < chains.Count; ci++)
                {
                    int r = find(chains[ci][0]);
                    int net = netIds[r];
                    int c = 0;
                    counter.TryGetValue(net, out c);
                    c++;
                    counter[net] = c;
                    labels[ci] = (netIds.Count > 1 ? "网" + net + "-路" : "路") + c;
                }
            }
            for (int i = 0; i < nodes.Count; i++)
            {
                var nb = adj[i];
                if (nb.Count < 2) continue;
                if (nb.Count == 2)
                {
                    // 两条邻边共线（方向相反）→ 直线节点，无转角
                    V2 d1 = Geo.Unit(nodes[nb[0].J] - nodes[i]);
                    V2 d2 = Geo.Unit(nodes[nb[1].J] - nodes[i]);
                    if (d1.X * d2.X + d1.Y * d2.Y < -0.9995) continue;
                }
                var roads = new List<string>();
                foreach (var a in nb)
                {
                    if (a.EdgeIdx < 0 || a.EdgeIdx >= chainOf.Count) continue;
                    int ci = chainOf[a.EdgeIdx];
                    if (ci < 0 || ci >= labels.Length || labels[ci] == null) continue;
                    if (!roads.Contains(labels[ci])) roads.Add(labels[ci]);
                }
                outp.Add(new CornerNodeInfo
                {
                    Index = i, Degree = nb.Count, Kind = nb.Count >= 3 ? "路口" : "折弯",
                    X = nodes[i].X, Y = nodes[i].Y, Roads = string.Join("×", roads.ToArray())
                });
            }
            return outp;
        }

        private static List<int> ChainIndexOf(List<Edge> edges, List<List<int>> chains)
        {
            var key = new Dictionary<long, int>();
            for (int ci = 0; ci < chains.Count; ci++)
            {
                var ch = chains[ci];
                for (int k = 0; k < ch.Count - 1; k++)
                {
                    int a = Math.Min(ch[k], ch[k + 1]), b = Math.Max(ch[k], ch[k + 1]);
                    long kk = ((long)a << 32) | (uint)b;
                    if (!key.ContainsKey(kk)) key[kk] = ci;
                }
            }
            var res = new List<int>();
            foreach (var e in edges)
            {
                int a = Math.Min(e.I, e.J), b = Math.Max(e.I, e.J);
                long kk = ((long)a << 32) | (uint)b;
                int ci;
                res.Add(key.TryGetValue(kk, out ci) ? ci : 0);
            }
            return res;
        }

        private static int CountComponents(int n, List<Edge> edges)
        {
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            Func<int, int> find = delegate(int x)
            {
                while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
                return x;
            };
            foreach (var e in edges) parent[find(e.I)] = find(e.J);
            var used = new HashSet<int>();
            foreach (var e in edges) used.Add(find(e.I));
            return used.Count;
        }

        /// <summary>中心线 + 每条道路的车行道宽 → 各层轮廓、标线、路灯/行道树。</summary>
        public static RoadPlan PlanRoad(List<List<V2>> polylines, List<double> widths, RoadParams p, double tol = 0.05)
        {
            List<V2> nodes; List<Edge> edges;
            Geo.BuildNetwork(polylines, tol, out nodes, out edges);
            if (edges.Count == 0) return null;

            var adj = Geo.Adjacency(nodes, edges);
            var chains = Geo.RoadChains(nodes, edges);
            var chainOf = ChainIndexOf(edges, chains);
            Func<int, double> roadW = delegate(int k)
            {
                int ci = chainOf[k];
                return (ci < widths.Count) ? widths[ci] : p.Width;
            };
            double curb = p.Curb ? Geo.CURB_W : 0.0;
            double walk = p.Walk ? p.WalkW : 0.0;
            Func<int, double> nodeR = delegate(int n) { return RoadConst.RadiusAt(p, n); };
            Func<int, double> rad = delegate(int n) { return nodeR(n); };

            var plan = new RoadPlan { Nodes = nodes, Edges = edges, Chains = chains };
            // 三层端头全部平齐（capExt=0）：环带改用 BandLoops 在端点处切断，端面与车行道齐平
            plan.Layers["carriage"] = Geo.OutlineLoops(nodes, edges, k => roadW(k) / 2.0, rad, 0.01, 0.0);
            if (curb > 0)
                plan.Layers["curb"] = Geo.OutlineLoops(nodes, edges, k => roadW(k) / 2.0 + curb,
                    n => Math.Max(nodeR(n) - curb, 0.3), 0.01, 0.0);
            if (walk > 0)
                plan.Layers["walk"] = Geo.OutlineLoops(nodes, edges, k => roadW(k) / 2.0 + curb + walk,
                    n => Math.Max(nodeR(n) - curb - walk, 0.3), 0.01, 0.0);
            if (curb > 0)
                plan.Bands["curb"] = Geo.BandLoops(nodes, edges,
                    k => roadW(k) / 2.0 + curb, n => Math.Max(nodeR(n) - curb, 0.3),
                    k => roadW(k) / 2.0, n => nodeR(n));
            if (walk > 0)
                plan.Bands["walk"] = Geo.BandLoops(nodes, edges,
                    k => roadW(k) / 2.0 + curb + walk, n => Math.Max(nodeR(n) - curb - walk, 0.3),
                    k => roadW(k) / 2.0 + curb, n => Math.Max(nodeR(n) - curb, 0.3));

            int junctions = 0;
            foreach (var a in adj) if (a.Count >= 3) junctions++;
            double zebraLen = RoadConst.ZebraLen;

            Action<string, string, List<V2>, double, double> addLineMark = delegate(string color, string kind, List<V2> pts, double wdt, double off)
            {
                var mk = new MarkPoly(color, Geo.StripPolygon(pts, wdt, off));
                mk.Kind = kind;
                mk.Line = Geo.OffsetPolyline(pts, off);
                mk.Width = wdt;
                plan.Marks.Add(mk);
            };
            Action<string, Geo.Strip> addStrip = delegate(string kind, Geo.Strip st)
            {
                var mk = new MarkPoly("white", Geo.StripPolygon(st.Line, st.Width, 0.0));
                mk.Kind = kind;
                mk.Line = st.Line;
                mk.Width = st.Width;
                plan.Marks.Add(mk);
            };
            Action<string, List<V2>, double> addPoly = delegate(string kind, List<V2> poly, double width)
            {
                var mk = new MarkPoly("white", poly);
                mk.Kind = kind;
                mk.Width = width;
                plan.Marks.Add(mk);
            };

            foreach (var ch in chains)
            {
                var pts = ch.Select(i => nodes[i]).ToList();
                double L = Geo.PolylineLength(pts);
                if (L < 1.0) continue;
                int kFirst = 0;
                foreach (var t in adj[ch[0]]) if (t.J == ch[1]) { kFirst = t.EdgeIdx; break; }
                double w = roadW(kFirst);
                double laneW = p.LaneW > 0.5 ? p.LaneW : 3.5;
                bool oneWay = p.OneWay;
                // 该链走向是否与原始中心线绘制方向一致（Edge.I→Edge.J 沿绘制顺序）
                bool chainForward = edges[kFirst].I == ch[0];
                bool flowInc = p.OneWayReverse ? !chainForward : chainForward;   // 单向车流是否沿链索引增大方向
                // 双向：nSide = 每向车道数；单向：nSide = 整幅车道数
                int nSide = Geo.LanesPerSide(w, laneW, oneWay);

                Func<int, double> clearAt = delegate(int node)
                {
                    if (adj[node].Count >= 3)
                    {
                        double other = adj[node].Max(t => roadW(t.EdgeIdx));
                        return other / 2.0 + curb + 0.0 + nodeR(node) + 0.5;
                    }
                    if (adj[node].Count == 1) return 0.5;
                    return 0.0;
                };
                double c0 = clearAt(ch[0]);
                double c1 = clearAt(ch[ch.Count - 1]);
                bool j0 = adj[ch[0]].Count >= 3;
                bool j1 = adj[ch[ch.Count - 1]].Count >= 3;
                double z0 = (p.MZebra && j0) ? zebraLen + 1.0 : 0.0;
                double z1 = (p.MZebra && j1) ? zebraLen + 1.0 : 0.0;
                double sA = c0 + z0, sB = L - c1 - z1;
                if (p.Marks && sB - sA > 1.0)
                {
                    var seg = Geo.SubPolyline(pts, sA, sB);
                    double sl = Geo.PolylineLength(seg);
                    if (p.MCenter && !oneWay)
                    {
                        // 中心黄线只在双向道路生成；单向道路不画中心线（用同向分道虚线区分车道）
                        if (nSide == 1)
                        {
                            foreach (var dr in Geo.DashRanges(sl, 4.0, 6.0))
                                addLineMark("yellow", "yellow", Geo.SubPolyline(seg, dr.S0, dr.S1), 0.15, 0.0);
                        }
                        else
                        {
                            addLineMark("yellow", "yellow", seg, 0.15, 0.15);
                            addLineMark("yellow", "yellow", seg, 0.15, -0.15);
                        }
                    }
                    if (p.MEdge && w >= 5.0)
                    {
                        foreach (int sgn in new[] { 1, -1 })
                            addLineMark("white", "whiteEdge", seg, 0.15, sgn * (w / 2.0 - 0.25));
                    }
                    if (p.MLane && nSide >= 2)
                    {
                        if (oneWay)
                        {
                            // 单向：整幅 nSide 个同向车道 → nSide-1 条白色分道虚线
                            double lw = w / nSide;
                            for (int k = 1; k < nSide; k++)
                                foreach (var dr in Geo.DashRanges(sl, 4.0, 6.0))
                                    addLineMark("white", "whiteEdge", Geo.SubPolyline(seg, dr.S0, dr.S1), 0.15, -w / 2.0 + k * lw);
                        }
                        else
                        {
                            // 双向：每向 nSide 个车道 → 每侧 nSide-1 条白色分道虚线
                            double lw = w / 2.0 / nSide;
                            foreach (int sgn in new[] { 1, -1 })
                                for (int k = 1; k < nSide; k++)
                                    foreach (var dr in Geo.DashRanges(sl, 4.0, 6.0))
                                        addLineMark("white", "whiteEdge", Geo.SubPolyline(seg, dr.S0, dr.S1), 0.15, sgn * k * lw);
                        }
                    }
                }

                // 路口端：人行横道、停止线、导向箭头
                for (int endIdx = 0; endIdx < 2; endIdx++)
                {
                    bool atStart = endIdx == 0;
                    bool jn = atStart ? j0 : j1;
                    double cl = atStart ? c0 : c1;
                    if (!(p.Marks && jn)) continue;
                    double avail = (j0 && j1) ? (L - c0 - c1) / 2.0 : (L - c0 - c1);   // 两端都接路口→各占一半；另一端是断头/开放端→可布置到对面端部
                    if (avail < zebraLen + 1.5) continue;
                    V2 dz;
                    V2 pz = Geo.PointAt(pts, atStart ? cl + zebraLen / 2.0 : L - cl - zebraLen / 2.0, out dz);
                    V2 din = atStart ? -dz : dz;   // 从路内指向该端路口的方向（停车线/斑马线向内偏移用）
                    // 单向：车辆驶入端（上游）箭头朝路内、不画停止线；驶出端（下游/接近路口）箭头朝路口并画停止线
                    // 双向：两端都按「箭头朝路口 + 停止线」
                    bool towardJunction = !oneWay || (atStart ? !flowInc : flowInc);
                    if (p.MZebra)
                    {
                        foreach (var st in Geo.ZebraStrips(pz, dz, w, zebraLen))
                            addStrip("zebra", st);
                    }
                    V2 right = -Geo.Left(din);
                    V2 stopC = pz - din * (zebraLen / 2.0 + 1.0 + 0.15);
                    if (p.MStop && towardJunction)
                    {
                        // 双向：只画驶向路口的那半幅（黄色中心线外缘 ~ 白色边线内缘）；
                        // 单向：整幅一条（两侧白边线内缘之间）；端头都留 4cm 净距
                        double yIn = oneWay ? -w / 2.0 + 0.325 : (nSide >= 2 ? 0.225 : 0.075);
                        double yOut = w / 2.0 - 0.325;
                        double slen = yOut - yIn - 0.08;
                        if (slen > 0.3)
                        {
                            V2 sc = stopC + right * ((yIn + yOut) / 2.0);
                            addStrip("stop", new Geo.Strip(new List<V2> { sc - right * (slen / 2.0), sc + right * (slen / 2.0) }, 0.3));
                        }
                    }
                    if (p.MArrow)
                    {
                        V2 din2 = towardJunction ? din : -din;   // 箭头指向行驶方向：下游朝路口，上游朝路内
                        double lw = oneWay ? w / nSide : w / 2.0 / nSide;
                        double gap = Math.Max(p.ArrowGap, 8.0);
                        double d0 = zebraLen / 2.0 + 1.0 + 3.0;
                        // 默认（ArrowRange=0）沿整条路段布置到路中分界；否则只布置在距该路口 ArrowRange 米内
                        double lim = p.ArrowRange > 1.0 ? Math.Min(p.ArrowRange, avail) : avail;
                        int k = 0;
                        while (zebraLen / 2.0 + d0 + k * gap + 6.0 <= lim)
                        {
                            double tipS = d0 + k * gap;
                            V2 td;
                            V2 tp = Geo.PointAt(pts, atStart ? cl + zebraLen / 2.0 + tipS : L - cl - zebraLen / 2.0 - tipS, out td);
                            V2 rr = -Geo.Left(din2);
                            for (int ln = 0; ln < nSide; ln++)
                            {
                                // 双向：驶向路口的半幅 nSide 个车道；单向：整幅 nSide 个同向车道
                                double ofs = oneWay ? -w / 2.0 + lw * (ln + 0.5) : lw * (ln + 0.5);
                                V2 c = tp + rr * ofs;
                                // 最右侧车道 = 直行 + 右转组合箭头（多车道时）；其余车道 = 直行箭头
                                if (nSide >= 2 && ln == nSide - 1)
                                    addPoly("arrow", Geo.ArrowPolygonStraightRight(c, din2), 0.15);
                                else
                                    addPoly("arrow", Geo.ArrowPolygon(c, din2), 0.15);
                            }
                            k++;
                        }
                    }
                }

                // 路灯 / 行道树：在人行道里，距路缘石外缘 off
                for (int kind = 0; kind < 2; kind++)
                {
                    bool on = kind == 0 ? p.Lights : p.Trees;
                    if (!on) continue;
                    double gap = Math.Max(kind == 0 ? p.LightGap : p.TreeGap, 2.0);
                    double off = w / 2.0 + curb + (kind == 0 ? p.LightOff : p.TreeOff);
                    int side = kind == 0 ? p.LightSide : p.TreeSide;
                    var outList = kind == 0 ? plan.Lights : plan.Trees;
                    double s = c0 + gap / 2.0;
                    while (s < L - c1)
                    {
                        V2 d;
                        V2 pt = Geo.PointAt(pts, s, out d);
                        V2 nrm = Geo.Left(d);
                        if (side == 0)
                        {
                            outList.Add(new Placed(pt + nrm * off, -nrm));
                            outList.Add(new Placed(pt - nrm * off, nrm));
                        }
                        else if (side == 1)
                        {
                            outList.Add(new Placed(pt + nrm * off, -nrm));
                        }
                        else
                        {
                            outList.Add(new Placed(pt - nrm * off, nrm));
                        }
                        s += gap;
                    }
                }
            }

            plan.StatRoads = chains.Count;
            plan.StatJunctions = junctions;
            plan.StatNodes = nodes.Count;
            plan.StatNetworks = CountComponents(nodes.Count, edges);
            return plan;
        }
    }
}
