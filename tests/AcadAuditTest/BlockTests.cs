// 图块批量处理（block-tools）纯规则的测试
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Thl.Acad;
using Thl.Acad.Blocks;

static class BlockTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "图块 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }

    static Ins I(string h, string name, string layer = "0", string state = "", params string[] kv)
    {
        var i = new Ins { Handle = h, Name = name, Layer = layer, State = state, X = 1.5, Y = 2 };
        for (int k = 0; k < kv.Length; k += 2) i.Put(kv[k], kv[k + 1]);
        return i;
    }

    public static int Run()
    {
        _fail = 0;
        var all = new List<Ins> { I("1E5", "井", "J", "", "编号", "001", "图层", "a", "编号", "x"), I("2A", "井", "J", "", "编号", "W2", BlockRules.Param + "宽", "100"), I("2B", "阀门/DN", "F", "关", "口径", "DN100") };
        Check("重名标记", all[0].Keys.SequenceEqual(new[] { "编号", "图层", "编号#2" }));
        var f = Path.Combine(Path.GetTempPath(), "thl-block-test.xlsx");
        XlsxLite.Write(f, BlockRules.ToSheets(all)); var b = XlsxLite.Read(f); File.Delete(f);
        var notes = new List<string>();
        Check("原样导回没有差别", BlockRules.Diff(b, all, notes).Count == 0 && notes.Count == 0, string.Join(";", notes));
        Check("编号不会变成数字", b.Sheets.Any(s => s[1, 0] == "#1E5" && s[1, 7] == "001"), b.Sheets[0][1, 0]);

        var sh = b.Sheets.First(s => s[0, 7] == "编号"); int cc = Enumerable.Range(0, sh.Cols).First(c => sh[0, c] == BlockRules.Param + "宽"); int lay = Enumerable.Range(7, sh.Cols - 7).First(c => sh[0, c] == "图层");
        void Set(int r, int c, string t) => sh.Put(r, c, new XCell { Text = t });
        Set(1, 7, "002"); Set(1, 3, "改图层没用"); Set(1, lay, "属性图层"); Set(2, cc, "100.0");
        var d = BlockRules.Diff(b, all, notes);
        Check("只改属性列", d.Count == 2 && d.Any(x => x.Key == "编号" && x.New == "002") && d.Any(x => x.Key == "图层" && x.New == "属性图层"), string.Join(";", d.Select(x => x.Key + x.New)));
        Set(2, cc, "120"); Check("改参数", BlockRules.Diff(b, all, notes).Any(x => x.Key == "参数:宽" && x.New == "120"));
        Set(2, 0, "#FFF"); Set(3, 0, "#1E5"); notes.Clear(); BlockRules.Diff(b, all, notes); Check("找不到和重复", notes.Count == 2, string.Join(";", notes));
        try { BlockRules.Diff(new XBook { Sheets = { new XSheet() } }, all, notes); Check("别的表", false); } catch (FormatException) { Check("别的表", true); }

        var many = new[] { "W10", "W2", "W2" }.Select(n => I(Guid.NewGuid().ToString(), n)).ToList();
        var t = BlockRules.Count(many, new BlockRules.CountOptions());
        Check("统计和自然排序", t.Count == 4 && t[1][1] == "W2" && t[1][2] == "2" && t[2][1] == "W10" && t[3][2] == "3", string.Join("|", t.Select(r => string.Join(",", r))));
        t = BlockRules.Count(all, new BlockRules.CountOptions { ByKey = "编号", ByLayer = true, ByState = true });
        Check("分开统计", t.Count == 5 && t[0].Length == 6, t.Count);

        var ex = new[] { "a1", "a2", "b1", "c" };
        var r1 = BlockRules.Rename(new[] { "a1", "a2" }, ex, "A", "b", "", "");
        Check("改名撞名", r1[0].why != null && r1[1].now == "b2" && r1[1].why == null, string.Join(";", r1));
        Check("改名加前缀", BlockRules.Rename(new[] { "c" }, ex, "", "", "TH-", "")[0].now == "TH-c" && BlockRules.Rename(new[] { "c" }, ex, "", "", "*", "")[0].why != null);
        Check("名字没变不列", BlockRules.Rename(new[] { "c" }, ex, "x", "y", "", "").Count == 0);
        return _fail;
    }
}
