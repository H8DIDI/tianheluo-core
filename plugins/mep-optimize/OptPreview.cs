using KaifaTools.Kit;

namespace KaifaTools.MepOptimize;

internal static class OptPreview
{
    private static readonly int[] Col = { Scene.Wood, Scene.Rebar2, Scene.Steel, Scene.Pipe, Scene.Glass };
    private const int Red = 0xD23B3B;

    /// <summary>before 为真画现状（撞上的标红），否则画调整后（翻弯的标橙，还没解决的标红）。</summary>
    public static Scene Make(Solver sv, Plan p, bool before)
    {
        var s = new Scene(); var rs = sv.Runs; var zero = rs.Select(_ => new List<Hop>()).ToArray(); var st = before ? zero : p.Hops; var bad = sv.Clashes(st, true); var was = sv.Clashes(zero, true); if (rs.Count == 0) return s;
        var red = new HashSet<int>(bad.Select(c => c.R).Concat(bad.Where(c => !c.Stat).Select(c => c.S))); var hot = new HashSet<int>(was.Select(c => c.R).Concat(was.Where(c => !c.Stat).Select(c => c.S)));
        var show = Enumerable.Range(0, rs.Count).OrderBy(i => hot.Contains(i) || p.Hops[i].Count > 0 ? 0 : rs[i].Locked ? 2 : 1).Take(300).ToList(); double ox = show.Min(i => rs[i].A.X), oy = show.Min(i => rs[i].A.Y), oz = show.Min(i => Math.Min(rs[i].Z0, rs[i].Z1));
        foreach (int i in show)
        {
            var r = rs[i]; var pt = Solver.Points(r, st[i]).Select(q => new V3(r.A.X + r.U.X * q.X - ox, r.A.Y + r.U.Y * q.X - oy, q.Z - oz)).ToList(); int c = red.Contains(i) ? Red : st[i].Count > 0 ? Scene.Accent : Col[r.Kind];
            for (int k = 0; k + 1 < pt.Count; k++) if (r.Round) s.Cyl(c, pt[k], pt[k + 1], r.W, 0, 10); else s.Bar(c, pt[k], pt[k + 1], r.W, r.H);
        }
        // 楼板会把下面的管线全挡住，只画梁、柱和管件设备
        double x0 = show.Min(i => Math.Min(rs[i].A.X, rs[i].A.X + rs[i].U.X * rs[i].L)) - 500, x1 = show.Max(i => Math.Max(rs[i].A.X, rs[i].A.X + rs[i].U.X * rs[i].L)) + 500, y0 = show.Min(i => Math.Min(rs[i].A.Y, rs[i].A.Y + rs[i].U.Y * rs[i].L)) - 500, y1 = show.Max(i => Math.Max(rs[i].A.Y, rs[i].A.Y + rs[i].U.Y * rs[i].L)) + 500;
        var hs = new HashSet<int>(was.Where(c => c.Stat).Select(c => c.S)); int more = 0;
        foreach (int k in Enumerable.Range(0, sv.Stats.Count).Where(k => !sv.Stats[k].Slab).OrderBy(k => hs.Contains(k) ? 0 : 1))
        {
            var t = sv.Stats[k]; if (t.Hull.Length < 3 || t.Hull.All(q => q.X < x0) || t.Hull.All(q => q.X > x1) || t.Hull.All(q => q.Y < y0) || t.Hull.All(q => q.Y > y1)) continue; if (++more > 200) break;
            // 只画管线范围附近的一段，长梁、高柱不至于把画面撑得很大
            s.Slab(t.Structure ? Scene.Concrete : Scene.Steel, t.Hull.Select(q => new P2(Math.Min(Math.Max(q.X, x0), x1) - ox, Math.Min(Math.Max(q.Y, y0), y1) - oy)).ToList(), Math.Max(t.Z0 - oz, -1500), Math.Min(t.Z1 - oz, 4000));
        }
        s.View = "iso-high"; int fail = p.Fail.Count(f => f.Length > 0);
        s.Note = $"相碰 {p.HardBefore} 处，调整后 {p.HardAfter} 处；净距不够 {p.GapBefore} 处，调整后 {p.GapAfter} 处。{p.Hops.Count(h => h.Count > 0)} 根翻弯，加 {p.Bends} 个弯头" + (fail > 0 ? $"，{fail} 根没法自动避开" : "") + "。" + (before ? "红色是现在碰着的。" : "橙色是翻弯的，红色是还没解决的。") + (rs.Count > 300 ? "只画了 300 根。" : ""); return s;
    }
}
