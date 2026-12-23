using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using KaifaTools.JointCalc;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>钢结构螺栓群和角焊缝验算，给出计算过程，可写进选中构件的注释。</summary>
public class JointCalcCommand : KitCommand
{
    protected override string Title => "螺栓与焊缝验算";
    private const string Note = "只验算螺栓和焊缝本身，没有验算连接板、净截面、撬力和节点域，必须由注册结构工程师复核。";

    internal override void Run(Ctx c)
    {
        var sel = c.Selected(e => e.Is(BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructConnections, BuiltInCategory.OST_GenericModel)); int m = Menu.Show(Title, Note + (sel.Count > 0 ? $"\n已选中 {sel.Count} 个构件，结论可以写进它们的「注释」。" : ""), "螺栓群：剪力、轴力、偏心弯矩", "两条角焊缝：剪力、轴力、弯矩"); if (m < 0) return; var sb = new StringBuilder(); bool ok; string brief;
        if (m == 0)
        {
            var a = new Ask(Title, Note, "joint-bolt").Choice("k", "螺栓", JointMath.Kinds).Choice("d", "直径", JointMath.Dia.Select(x => "M" + x).ToArray(), 2).Num("r", "行数（竖向）", 3, 1, 30).Num("c", "列数", 1, 1, 10).Num("p", "竖向间距 mm", 80, 20, 1000).Num("g", "横向间距 mm", 80, 20, 1000).Num("e1", "端距 mm（受力方向）", 45, 10, 500).Num("e2", "边距 mm", 45, 10, 500).Num("nf", "剪切面或摩擦面数", 1, 1, 4).Num("t", "同方向较小总厚度 mm", 10, 2, 200).Num("fc", "承压强度 fcb N/mm²", 470, 100, 800, "承压型：Q235 470、Q355 590；普通 C 级：Q235 305、Q355 385").Num("mu", "抗滑移系数 μ", 0.4, 0.15, 0.5, "喷砂 0.40–0.45，钢丝刷除锈 0.30–0.35").Num("V", "剪力设计值 V kN", 150, 0).Num("N", "轴力设计值 N kN（板面内，水平向）", 0, 0).Num("e", "剪力到螺栓群中心的偏心 mm", 60, 0, 5000).Num("T", "另加面内弯矩 kN·m", 0, 0); if (!a.Show()) return;
            int k = a.I("k"), di = a.I("d"), r = (int)a.N("r"), cc = (int)a.N("c"); if (k <= 3 && di == 0) throw new KitException("高强螺栓从 M16 起。"); double one = JointMath.Shear(k, di, (int)a.N("nf"), a.N("t"), a.N("fc"), a.N("mu")), T = a.N("V") * 1000 * a.N("e") + a.N("T") * 1e6, w = JointMath.Worst(r, cc, a.N("p"), a.N("g"), a.N("V") * 1000, a.N("N") * 1000, T); var lay = JointMath.Layout(JointMath.Dia[di], r, cc, a.N("p"), a.N("g"), a.N("e1"), a.N("e2")); ok = w <= one && lay.Count == 0;
            sb.AppendLine($"{JointMath.Kinds[k]} M{JointMath.Dia[di]}，{r} 行 {cc} 列，共 {r * cc} 个").AppendLine($"单个螺栓抗剪承载力 = {one / 1000:0.0} kN").AppendLine($"面内扭矩 = V·e + T = {T / 1e6:0.0} kN·m").AppendLine($"受力最大的螺栓 = {w / 1000:0.0} kN，利用率 {w / one * 100:0}%").AppendLine(lay.Count == 0 ? "间距、边距满足最小要求" : string.Join("；", lay)); brief = $"{r * cc}-M{JointMath.Dia[di]} 利用率 {w / one * 100:0}%";
        }
        else
        {
            var a = new Ask(Title, "竖向两条角焊缝，对称布置。" + Note, "joint-weld").Num("hf", "焊脚尺寸 hf mm", 8, 3, 40).Num("l", "单条焊缝长度 mm", 200, 40, 5000).Num("t1", "较厚板厚 mm", 12, 2, 200).Num("t2", "较薄板厚 mm", 10, 2, 200).Num("ff", "角焊缝强度 ffw N/mm²", 160, 100, 300, "Q235 配 E43 160，Q355 配 E50 200，Q390/Q420 配 E55 220").Num("V", "剪力 V kN（沿焊缝）", 150, 0).Num("N", "轴力 N kN（垂直焊缝）", 0, 0).Num("M", "弯矩 M kN·m", 10, 0).Bool("dy", "直接承受动力荷载", false); if (!a.Show()) return;
            double s = JointMath.Weld(a.N("hf"), a.N("l"), a.N("V") * 1000, a.N("N") * 1000, a.N("M") * 1e6, a.B("dy")), min = JointMath.MinLeg(a.N("t1")), max = a.N("t2") <= 6 ? a.N("t2") : a.N("t2") - 1.5; var why = new List<string>(); if (a.N("hf") < min) why.Add($"焊脚小于最小值 {min}"); if (a.N("hf") > max) why.Add($"沿板边的焊缝焊脚不宜大于 {max:0.#}"); if (a.N("l") - 2 * a.N("hf") < Math.Max(8 * a.N("hf"), 40)) why.Add("有效长度小于 8hf 或 40 mm"); if (a.N("l") - 2 * a.N("hf") > 60 * a.N("hf")) why.Add("有效长度超过 60hf，承载力要折减"); ok = s <= a.N("ff") && why.Count == 0;
            sb.AppendLine($"两条角焊缝 hf = {a.N("hf")}，每条长 {a.N("l")}").AppendLine($"折算应力 = {s:0.0} N/mm²，强度 {a.N("ff")}，利用率 {s / a.N("ff") * 100:0}%").AppendLine(why.Count == 0 ? "焊脚和长度满足构造要求" : string.Join("；", why)); brief = $"角焊缝 hf{a.N("hf")} 利用率 {s / a.N("ff") * 100:0}%";
        }
        sb.Insert(0, ok ? "结论：满足\n\n" : "结论：不满足\n\n").AppendLine().Append(Note); var td = new Autodesk.Revit.UI.TaskDialog(Title) { MainContent = sb.ToString(), CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Close }; td.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink1, "把计算过程存成文本"); if (sel.Count > 0) td.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink2, "把结论写进选中构件的注释"); var res = td.Show();
        if (res == Autodesk.Revit.UI.TaskDialogResult.CommandLink1 && c.SaveFile("文本|*.txt", Title + ".txt") is { } f) File.WriteAllText(f, sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(true)); else if (res == Autodesk.Revit.UI.TaskDialogResult.CommandLink2) { c.Tx(Title, () => { foreach (var e in sel) { string old = e.Comment(); int i = old.IndexOf("【连接】", StringComparison.Ordinal); if (i >= 0) old = old.Substring(0, i).TrimEnd(); e.Mark((old + " 【连接】" + brief + (ok ? "，满足" : "，不满足")).Trim()); } }); c.Done($"写了 {sel.Count} 个构件的注释。"); }
    }
}
