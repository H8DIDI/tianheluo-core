using KaifaTools.Kit;

namespace KaifaTools.ElecCalc;

/// <summary>从模型读出来的一条回路。</summary>
internal sealed class Circuit { public long Id; public string Panel = "", No = "", Load = ""; public double Va, W, Len; public bool Three; }

/// <summary>窗口和计算，不碰 Revit。</summary>
internal static class ElecBoard
{
    private static readonly string[] Lay = { "铜芯 PVC 线穿管（BV）", "铜芯交联电缆走桥架（YJV）" }, Curve = { "B 型（5 倍）", "C 型（10 倍，照明插座常用）", "D 型（20 倍，电动机常用）", "不校验" };
    private static readonly double[] Trip = { 5, 10, 20, 0 };

    public static KitBoard Make(string title, List<Circuit> data, IList<string> ps)
    {
        var b = new KitBoard(title, "elec-calc", ("配电箱", 110), ("回路", 56), ("负荷名称", 130), ("相数", 50), ("有功 kW", 70), ("计算电流 A", 80), ("断路器 A", 70), ("电缆", 150), ("判断", 110), ("长度 m", 64), ("电压降 %", 72), ("截面由什么定", 90)) { Size = new System.Drawing.Size(1260, 700), Empty = "勾选的配电箱里没有回路" };
        b.Many("pn", "配电箱", data.Select(x => x.Panel).Distinct().ToList())
            .Part("负荷").Num("cos", "功率因数 cosφ", 0.85, 0.3, 1).Num("kx", "需要系数 Kx", 1, 0.05, 1, "只有一台设备的回路填 1。")
            .Part("断路器").Num("mg", "额定电流至少是计算电流的几倍", 1.1, 1, 2).Num("inmin", "最小额定电流 A", 16, 6, 100).Choice("trip", "脱扣曲线", Curve, 1, "用来核对线路末端短路时断路器跳不跳得开。")
            .Part("电缆").Choice("lay", "导线和敷设", Lay).Num("kt", "载流量修正系数", 0.8, 0.1, 1.2, "环境温度高、几根并排敷设时打折。").Num("smin", "最小截面 mm²", 2.5, 1, 50).Num("du", "允许电压降 %", 3, 0.5, 10).Num("ex", "每条回路另加长度 m", 3, 0, 500, "配电箱里和上下引线。")
            .Memo("tb", "自己的载流量表（空着用内置）", "", 3, "一行一个：截面 单相 A 三相 A")
            .Part("写回模型").Bool("wr", "断路器额定电流写进回路的「额定值」", true).Combo("p", "电缆规格写进回路参数", ps, ps[0]);
        b.Calc = x => Go(x, data); b.Help(Clips); return b;
    }

    private static IEnumerable<string> Go(KitBoard b, List<Circuit> data)
    {
        var own = b.Lines("tb"); var t = ElecMath.Table(own.Length > 0 ? own : (b.I("lay") == 0 ? ElecMath.Pvc : ElecMath.Xlpe).Split('\n')); double rho = b.I("lay") == 0 ? 0.0220 : 0.0234, cos = b.N("cos");
        var pn = data.Select(x => x.Panel).Distinct().ToList(); var keep = new HashSet<string>(b.L("pn").Select(i => pn[i])); int none = 0, bad = 0; double sum = 0;
        foreach (var c in data)
        {
            if (!keep.Contains(c.Panel)) continue;
            double p = (c.W > 0 ? c.W : c.Va * cos) * b.N("kx"); if (p <= 0) { none++; continue; }
            double len = c.Len + b.N("ex"), i = ElecMath.Ijs(p, c.Three, cos), inn = Math.Max(ElecMath.Breaker(i, b.N("mg")), b.N("inmin")); inn = ElecMath.In.Where(q => q >= inn - 1e-9).DefaultIfEmpty(inn).First();
            var k = ElecMath.Choose(t, i, inn, len, c.Three, cos, b.N("kt"), b.N("du"), rho, Trip[b.I("trip")], b.N("smin")); sum += p; bool big = inn < i * b.N("mg") - 1e-9; if (!k.Ok || big) bad++;
            b.Rows.Add(new BoardRow(c.Id, c.Panel, c.No, c.Load, c.Three ? "三相" : "单相", Math.Round(p / 1000, 2), Math.Round(i, 1), inn, ElecMath.Cable(t, k.S, c.Three, b.I("lay") == 0), big ? "电流超出断路器" : k.Ok ? "合适" : "最大截面也不够", Math.Round(len, 1), Math.Round(k.Du, 2), k.Why) { Group = c.Panel, On = k.Ok && !big, Warn = !k.Ok || big });
            yield return "正在计算…";
        }
        b.Head = $"{b.Rows.Count} 个回路　　合计 {sum / 1000:0.0} kW　　" + (bad > 0 ? $"{bad} 个不满足" : "全部满足") + "　　初选结果，没有校验短路分断和上下级配合，出图前要电气专业复核";
        if (none > 0) b.Note = $"有 {none} 个回路读不到负荷，没有列出。请检查设备族的「视在负荷」有没有填。";
    }

    public static readonly Clip[] Clips =
    {
        new Clip("改左边，右边马上算", "功率因数、允许电压降这些一改，电缆自动重选。", (s, t) =>
        {
            bool on = t > 0.5f; s.Text("允许电压降 %", 14, 34, Stage.Ink, 10, -1); s.Frame(t is > 0.3f and < 0.6f ? Stage.Blue : Stage.Gray, 14, 46, 84, 22); s.Text(t > 0.42f ? "2" : "3", 24, 57, Stage.Ink, 11, -1);
            string[] a = { "照明  BV-3×2.5", "插座  BV-3×4", "空调  BV-3×6" }, b = { "照明  BV-3×4", "插座  BV-3×4", "空调  BV-3×10" }; for (int i = 0; i < 3; i++) s.Row(i, on ? b[i] : a[i], null, on && i != 1, 116, 152, 24); s.Click(t, 0.3f, 60, 57); s.Mouse(t, 0.05f, 110, 110, 0.28f, 60, 57);
        }),
        new Clip("橙色的要处理", "橙色行是最大截面也不够，双击去模型里选中它。", (s, t) =>
        {
            s.Row(0, "照明回路 1", true, false); s.Row(1, "水泵回路 5", false, t > 0.4f); s.Row(2, "插座回路 2", true, false); s.Text("不够", 226, 48, Stage.Orange, 10); s.Click(t, 0.42f, 120, 40); s.Click(t, 0.48f, 120, 40); s.Mouse(t, 0.1f, 200, 110, 0.38f, 120, 40);
        }),
        new Clip("勾好写回模型", "选写进哪个参数，点右下角按钮，回路就带上断路器和电缆。", (s, t) =>
        {
            for (int i = 0; i < 3; i++) s.Row(i, "回路 " + (i + 1) + (t > 0.55f ? "   20 A   BV-3×4" : ""), true, t > 0.55f); s.Button("写回 3 个回路", 126, 96, 140, t is > 0.48f and < 0.55f); s.Click(t, 0.48f, 196, 107); s.Mouse(t, 0.15f, 60, 100, 0.45f, 196, 107); s.Done(t);
        }),
    };
}
