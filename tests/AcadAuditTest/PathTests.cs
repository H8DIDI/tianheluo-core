// 图纸批量处理（batch-files）参照路径规则的测试
using System;
using System.Collections.Generic;
using System.Linq;
using Thl.Acad.Batch;

static class PathTests
{
    static int _fail;
    static void Eq(string name, string got, string want) { var ok = got == want; Console.WriteLine((ok ? "PASS " : "FAIL ") + "路径 " + name + (ok ? "" : $"  得到「{got}」应为「{want}」")); if (!ok) _fail++; }

    public static int Run()
    {
        _fail = 0; const string D = @"D:\项目\图纸\给水";
        Eq("完整路径", PathRules.Full(D, @"..\底图\a.dwg"), @"D:\项目\图纸\底图\a.dwg"); Eq("上级到顶", PathRules.Full(@"D:\a", @"..\..\..\b.dwg"), @"D:\b.dwg"); Eq("网络盘", PathRules.Full(@"\\srv\s\a", @"..\..\..\b.dwg"), @"\\srv\s\b.dwg");
        Eq("同一文件夹", PathRules.Rel(D, @"d:\项目\图纸\给水\a.dwg"), @".\a.dwg"); Eq("下级", PathRules.Rel(D, D + @"\x\a.dwg"), @".\x\a.dwg"); Eq("兄弟", PathRules.Rel(D, @"D:\项目\图纸\底图\a.dwg"), @"..\底图\a.dwg"); Eq("别的盘", PathRules.Rel(D, @"E:\a.dwg"), @"E:\a.dwg");
        Eq("网络盘相对", PathRules.Rel(@"\\srv\s\a", @"\\srv\s\b\c.dwg"), @"..\b\c.dwg"); Eq("别的共享", PathRules.Rel(@"\\srv\s\a", @"\\srv\t\c.dwg"), @"\\srv\t\c.dwg");

        var disk = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"D:\项目\图纸\底图\a.dwg", @"E:\新\b.dwg", D + @"\c.png" };
        string why; string F(string p, PathOptions o, params string[] hits) => PathRules.Fix(D, p, o, disk.Contains, _ => hits.ToList(), out why);
        Eq("换盘符", F(@"C:\旧\b.dwg", new PathOptions { From = @"c:/旧", To = @"E:\新" }), @"E:\新\b.dwg"); Eq("换成功没有说明", why, null);
        Eq("换了还是没有", F(@"C:\旧\z.dwg", new PathOptions { From = @"C:\旧", To = @"E:\新" }), @"E:\新\z.dwg"); Eq("要说明", why, "换了以后还是找不到文件");
        Eq("到文件夹找", F(@"C:\q\a.dwg", new PathOptions { SearchDir = "x", Relative = true }, @"D:\项目\图纸\底图\a.dwg"), @"..\底图\a.dwg");
        Eq("同名两个不猜", F(@"C:\q\a.dwg", new PathOptions { SearchDir = "x" }, "1", "2"), null); Eq("同名两个说明", why, "文件夹里有 2 个同名文件，不知道该用哪个");
        Eq("图纸旁边就有", F(@"C:\q\c.png", new PathOptions { Relative = true }), @".\c.png");
        Eq("好的不动", F(@"..\底图\a.dwg", new PathOptions { Relative = true, SearchDir = "x" }), null); Eq("好的没有说明", why, null);
        return _fail;
    }
}
