using KaifaTools.Kit;

namespace KaifaTools.StrataModel;

/// <summary>一个钻孔：孔口标高和各层层底标高（米）。</summary>
internal sealed class Hole { public string Id = ""; public double X, Y, Top; public List<(string Layer, double Bottom)> Layers = new List<(string, double)>(); }

/// <summary>地层的纯计算，不碰 Revit。</summary>
internal static class StrataMath
{
    /// <summary>
    /// 读钻孔表。每行一层：孔号, X, Y, 孔口标高, 层名, 层底深度（或层底标高）。
    /// 同一孔后面的行，X、Y、孔口标高可以空着。
    /// </summary>
    public static List<Hole> Read(IList<string[]> rows, bool depth, List<string> bad)
    {
        var res = new Dictionary<string, Hole>(); var order = new List<Hole>(); Hole? last = null;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; if (r.Length < 6) { bad.Add($"第 {i + 1} 行不够 6 列"); continue; }
            if (!Csv.Num(r[5], out double b)) { if (i > 0) bad.Add($"第 {i + 1} 行的层底不是数字"); continue; }      // 第一行多半是表头
            string id = r[0].Length > 0 ? r[0] : last?.Id ?? "";
            if (!res.TryGetValue(id, out var h))
            {
                if (id.Length == 0 || !Csv.Num(r[1], out double x) || !Csv.Num(r[2], out double y) || !Csv.Num(r[3], out double z)) { bad.Add($"第 {i + 1} 行：孔 {id} 缺坐标或孔口标高"); continue; }
                res[id] = h = new Hole { Id = id, X = x, Y = y, Top = z }; order.Add(h);
            }
            last = h; double bot = depth ? h.Top - b : b, prev = h.Layers.Count > 0 ? h.Layers[h.Layers.Count - 1].Bottom : h.Top;
            if (r[4].Length == 0) { bad.Add($"第 {i + 1} 行没有层名"); continue; }
            if (h.Layers.Any(l => l.Layer == r[4])) { bad.Add($"第 {i + 1} 行：孔 {id} 的「{r[4]}」出现两次，请改成不同的层名（例如加 -1、-2）"); continue; }
            if (bot > prev + 1e-6) { bad.Add($"第 {i + 1} 行：孔 {id} 的「{r[4]}」层底比上一层还高"); continue; }
            h.Layers.Add((r[4], bot));
        }
        return order.Where(h => h.Layers.Count > 0).ToList();
    }

    /// <summary>综合各孔排出从上到下的层序。前后矛盾时抛出提示。</summary>
    public static List<string> Order(IList<Hole> holes)
    {
        var all = holes.SelectMany(h => h.Layers.Select(l => l.Layer)).Distinct().ToList(); var above = all.ToDictionary(l => l, _ => new HashSet<string>());
        foreach (var h in holes) for (int i = 1; i < h.Layers.Count; i++) above[h.Layers[i].Layer].Add(h.Layers[i - 1].Layer);
        var rank = all.ToDictionary(l => l, l => holes.SelectMany(h => h.Layers.Where(x => x.Layer == l).Select(x => h.Top - x.Bottom)).Average()); var res = new List<string>(); var done = new HashSet<string>();
        while (res.Count < all.Count)
        {
            var next = all.Where(l => !done.Contains(l) && above[l].All(done.Contains)).OrderBy(l => rank[l]).FirstOrDefault();
            if (next is null) throw new KitException("各孔的层序互相矛盾，这几层排不出上下：" + string.Join("、", all.Where(l => !done.Contains(l)).Take(8)) + "。\n请给夹层、透镜体单独起名字。");
            res.Add(next); done.Add(next);
        }
        return res;
    }

    /// <summary>每孔每层的顶面和底面标高。[0] 是孔口，[k+1] 是第 k 层底；某孔缺这一层时厚度为 0。</summary>
    public static double[] Levels(Hole h, IList<string> order)
    {
        var r = new double[order.Count + 1]; r[0] = h.Top; var d = h.Layers.ToDictionary(l => l.Layer, l => l.Bottom);
        for (int k = 0; k < order.Count; k++) r[k + 1] = d.TryGetValue(order[k], out double b) ? Math.Min(b, r[k]) : r[k];
        return r;
    }

    /// <summary>往外扩一圈点，标高照抄最近的孔。</summary>
    public static List<(P2 P, int Hole)> Points(IList<Hole> holes, double grow)
    {
        var r = holes.Select((h, i) => (P: new P2(h.X, h.Y), Hole: i)).ToList(); if (grow <= 0) return r;
        var hull = Geo.Hull(r.Select(q => q.P)); if (hull.Count < 3) return r;
        foreach (var p in Geo.Offset(hull, grow)) r.Add((p, Enumerable.Range(0, holes.Count).OrderBy(i => (new P2(holes[i].X, holes[i].Y) - p).Len).First()));
        return r;
    }

    /// <summary>三角网外圈的边（按三角形方向）。</summary>
    public static List<(int A, int B)> Border(IList<(int A, int B, int C)> tris)
    {
        var e = new HashSet<(int, int)>(); foreach (var (a, b, c) in tris) { e.Add((a, b)); e.Add((b, c)); e.Add((c, a)); }
        return e.Where(x => !e.Contains((x.Item2, x.Item1))).ToList();
    }

    public static double Volume(IList<P2> p, IList<(int A, int B, int C)> tris, Func<int, double> thick) => tris.Sum(t => Math.Abs((p[t.B] - p[t.A]).Cross(p[t.C] - p[t.A])) / 2 * (thick(t.A) + thick(t.B) + thick(t.C)) / 3);
}
