using Autodesk.Revit.DB;

namespace KaifaTools.Kit;

/// <summary>一张按连接关系排成树的管网：从起点管往末端走，能把末端的量逐段累加到每根管上。</summary>
internal sealed class NetTree
{
    public sealed class Node { public Element E = null!; public Node? Up; public readonly List<Node> Down = new List<Node>(); }
    public readonly List<Node> Nodes = new List<Node>();      // 从起点往外的顺序
    public Node Root => Nodes[0];
    /// <summary>发现的环路数。环状管网按先走到的方向断开计算，要提醒用户。</summary>
    public int Loops;

    /// <summary>root 是离源头最近的那根管；end 判断哪些构件是末端。末端多的一侧算下游，另一侧不算。</summary>
    public static NetTree Build(MEPCurve root, Func<Element, bool> end)
    {
        var sides = Mep.Cons(root).Select(k => (K: k, P: Mep.Partner(k))).Where(x => x.P != null).ToList();
        var byEnd = sides.GroupBy(x => x.K.ConnectorType == ConnectorType.End ? x.K.Id : -1).ToList();
        NetTree? best = null; int bn = -1;
        if (byEnd.Count(g => g.Key >= 0) < 2) return Walk(root, sides.Select(x => x.P!.Owner));
        var tapped = byEnd.Where(g => g.Key < 0).SelectMany(g => g).Select(x => x.P!.Owner).ToList();
        foreach (var g in byEnd.Where(g => g.Key >= 0))
        {
            var t = Walk(root, g.Select(x => x.P!.Owner).Concat(tapped)); int n = t.Nodes.Count(x => end(x.E)) * 1000 + Math.Min(999, t.Nodes.Count);
            if (n > bn) { bn = n; best = t; }
        }
        return best!;
    }

    private static NetTree Walk(Element root, IEnumerable<Element> first)
    {
        var t = new NetTree(); var r = new Node { E = root }; t.Nodes.Add(r);
        var seen = new HashSet<ElementId> { root.Id }; var q = new Queue<Node>();
        foreach (var e in first) if (seen.Add(e.Id)) { var n = new Node { E = e, Up = r }; r.Down.Add(n); q.Enqueue(n); }
        while (q.Count > 0)
        {
            var n = q.Dequeue(); t.Nodes.Add(n);
            foreach (var e in Mep.Next(n.E).GroupBy(x => x.Id).Select(g => g.First()))
            {
                if (e.Id == n.Up!.E.Id) continue;
                if (!seen.Add(e.Id)) { t.Loops++; continue; }
                var d = new Node { E = e, Up = n }; n.Down.Add(d); q.Enqueue(d);
            }
        }
        t.Loops /= 2;      // 一个环从两头各碰一次
        return t;
    }

    /// <summary>每个节点往末端方向（含自己）的合计。</summary>
    public Dictionary<Node, double> Sum(Func<Element, double> f)
    {
        var r = new Dictionary<Node, double>();
        foreach (var n in Enumerable.Reverse(Nodes)) r[n] = f(n.E) + n.Down.Sum(d => r[d]);
        return r;
    }

    /// <summary>从起点到这个节点依次经过的节点。</summary>
    public static List<Node> Path(Node n) { var l = new List<Node>(); for (Node? x = n; x != null; x = x.Up) l.Add(x); l.Reverse(); return l; }

    /// <summary>逐个构件的损失累加后，损失最大的末端（最不利点）。</summary>
    public (Node End, double Loss)? Worst(Func<Node, double> loss, Func<Element, bool> end)
    {
        var acc = new Dictionary<Node, double>(); (Node, double)? w = null;
        foreach (var n in Nodes) { acc[n] = loss(n) + (n.Up is null ? 0 : acc[n.Up]); if (end(n.E) && (w is null || acc[n] > w.Value.Item2)) w = (n, acc[n]); }
        return w;
    }
}

/// <summary>Revit 内部单位和工程单位换算。</summary>
internal static class U
{
    public const double FlowLs = 28.316846592;                 // 内部 ft³/s → L/s
    public const double FlowM3h = FlowLs * 3.6;
    public const double M = 0.3048, M2 = 0.09290304, M3 = 0.028316846592;
    public const double Watt = 1 / 10.763910416709722;        // 内部 → W、VA、V
    public const double Pa = 1 / 0.3048;                       // 内部 → Pa
}
