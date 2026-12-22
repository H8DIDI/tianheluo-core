// 图层标准化（layer-std）纯规则的测试
using System;
using System.Collections.Generic;
using System.Linq;
using Thl.Acad;
using Thl.Acad.Layers;

static class LayerTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "图层 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }

    static XSheet Sheet(params string[] rows)
    {
        var s = new XSheet(); for (int r = 0; r < rows.Length; r++) { var c = rows[r].Split('/'); for (int k = 0; k < c.Length; k++) s.Put(r, k, new XCell { Text = c[k] }); }
        return s;
    }
    static LayerDef L(string n, string c = "7", string lt = "Continuous", string w = "默认", string p = "是") => new LayerDef { Name = n, Color = c, Linetype = lt, Weight = w, Plot = p };

    public static int Run()
    {
        _fail = 0;
        Check("颜色写法", LayerRules.NormColor("红色") == "1" && LayerRules.NormColor("255, 0,0") == "255,0,0" && LayerRules.NormColor("30") == "30" && LayerRules.NormColor("300") == null && LayerRules.NormColor("256") == null && LayerRules.NormColor("") == "" && LayerRules.NormColor("1,2,300") == null);
        Check("线宽写法", LayerRules.NormWeight("0.3mm") == "0.30" && LayerRules.NormWeight("0.31") == null && LayerRules.NormWeight("默认") == "默认" && LayerRules.Weight(25) == "0.25" && LayerRules.Weight(-3) == "默认");

        var notes = new List<string>();
        var std = LayerRules.FromSheet(Sheet("某院图层标准", "图层名/颜色（1-255）/线型/线宽/打印/说明/原来的图层名", "给水管/蓝/DASHED/0.5/是//J*；给水", "排水管/3/////PS?;W-*", "辅助线/怪色///否", "给水管/1", "坏*名/1"), notes);
        Check("读标准表", std.Count == 3 && std[0].Color == "5" && std[0].Weight == "0.50" && std[0].Old.Count == 2 && std[2].Color == "" && std[2].Plot == "否" && notes.Count == 3, string.Join(";", notes));
        try { LayerRules.FromSheet(Sheet("a/b"), notes); Check("没有表头", false); } catch (FormatException) { Check("没有表头", true); }

        var cur = new[] { L("0", "1"), L("JS"), L("给水", "5", "dashed", "0.50"), L("排水管"), L("PS1"), L("PS12"), L("Defpoints"), L("辅助线", p: "否") };
        var p = LayerRules.Plan(cur, std); string S(string n) { var x = p.FirstOrDefault(t => t.From.Name == n); return x == null ? "" : x.Kind + x.Text; }
        Check("第一个改名带设置", S("JS") == "改名→ 给水管，颜色 7 改成 5，线型 Continuous 改成 DASHED，线宽 默认 改成 0.50", S("JS"));
        Check("第二个并入", S("给水") == "并入→ 给水管" && S("PS1") == "并入→ 排水管", S("给水"));
        Check("改设置", S("排水管") == "改设置颜色 7 改成 3", S("排水管"));
        Check("不认识的放最后", S("PS12") == "标准里没有" && p.Last().From.Name == "PS12");
        Check("0 层和合格的不列", S("0") == "" && S("Defpoints") == "" && S("辅助线") == "");
        Check("写全的优先于通配", LayerRules.Plan(new[] { L("J1") }, new[] { new LayerDef { Name = "A", Old = { "J*" } }, new LayerDef { Name = "B", Old = { "j1" } } })[0].To.Name == "B");

        var f = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "thl-layer-test.xlsx"); XlsxLite.Write(f, LayerRules.ToSheet(cur)); notes.Clear();
        var back = LayerRules.FromSheet(XlsxLite.Read(f).Sheets[0], notes); System.IO.File.Delete(f);
        Check("导出再读回没有差别", notes.Count == 0 && back.Count == cur.Length && LayerRules.Plan(cur, back).Count == 0, string.Join(";", notes));
        return _fail;
    }
}
