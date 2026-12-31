using KaifaTools.Kit;

namespace KaifaTools.FamilyRename;

/// <summary>窗口，不碰 Revit。</summary>
internal static class RenameBoard
{
    /// <summary>选过的 Excel：编号 → 新名字。</summary>
    internal sealed class Book { public Dictionary<long, string>? Map; public string Name = ""; }

    public static KitBoard Make(string title, IList<string> cats, Book book, Func<KitBoard, List<Item>> read)
    {
        var b = new KitBoard(title, "family-rename", ("类别", 85), ("是", 45), ("族", 150), ("现在的名字", 165), ("改成", 165), ("编号", 70), ("问题", 130)) { Size = new System.Drawing.Size(1300, 720), Empty = "没有符合条件的名字，放宽左边的条件试试" };
        Func<KitBoard, bool> rule = x => x.I("way") == 0, second = x => x.I("way") == 0 && x.I("r2") > 0; var more = new[] { "（不用）" }.Concat(RenameMath.Rules).ToList();
        b.Part("改哪些").Choice("what", "改", new[] { "族名和类型名", "只改族名", "只改类型名" }).Many("cats", "类别", cats, true, 7).Text("has", "只要名字里含这些字的", "", "可以空着。").Bool("sys", "也列系统族的类型（墙、楼板、管道等）", false).Bool("diff", "只列会变的", false)
            .Part("改成什么").Choice("way", "怎么改", new[] { "按规则", "按 Excel 里填的" })
            .Choice("r1", "规则", RenameMath.Rules).When(rule).Text("a1", "文字或个数", "").When(x => rule(x) && RenameMath.NeedText(x.I("r1"))).Text("b1", "换成", "", "空着就是删掉。").When(x => rule(x) && x.I("r1") == 2)
            .Choice("r2", "接着再做", more).When(rule).Text("a2", "文字或个数", "").When(x => second(x) && RenameMath.NeedText(x.I("r2") - 1)).Text("b2", "换成", "", "空着就是删掉。").When(x => second(x) && x.I("r2") == 3)
            .Tip("点「导出 Excel…」，在「改成」那一列填新名字，存盘后点「选 Excel…」。空着的不改，「编号」列不要动。").When(x => !rule(x));
        b.Calc = x => Go(x, book, read); b.Help(Clips); return b;
    }

    private static IEnumerable<string> Go(KitBoard b, Book book, Func<KitBoard, List<Item>> read)
    {
        yield return "正在读名字…"; var all = read(b); var on = new HashSet<int>(b.L("cats")); string has = b.S("has"), note = "";
        bool Mine(Item i) => (b.I("what") == 0 || i.Fam == (b.I("what") == 1)) && (has.Length == 0 || i.Old.IndexOf(has, StringComparison.OrdinalIgnoreCase) >= 0);
        var steps = new List<(int R, string A, string B)> { (b.I("r1"), b.S("a1"), b.S("b1")) }; if (b.I("r2") > 0) steps.Add((b.I("r2") - 1, b.S("a2"), b.S("b2")));
        if (b.I("way") == 0) foreach (var s in steps) { if (RenameMath.NeedText(s.R) && s.A.Length == 0) note = $"「{RenameMath.Rules[s.R]}」还没填文字。"; else if (s.R > 5 && !int.TryParse(s.A, out _)) note = $"「{RenameMath.Rules[s.R]}」要填个数。"; }
        else if (book.Map == null) note = "还没选 Excel。";
        var mine = all.Where(Mine).ToList();
        foreach (var i in all) i.New = i.Old;
        if (note.Length == 0) foreach (var i in mine)
        {
            if (b.I("way") == 1) { if (book.Map!.TryGetValue(i.Id, out var v)) i.New = v; continue; }
            foreach (var s in steps) i.New = RenameMath.Apply(i.New, s.R, s.A, s.B);
        }
        RenameMath.Check(all); int n = 0, bad = 0;
        foreach (var i in mine)
        {
            if (i.Diff) n++; if (i.Bad.Length > 0) bad++; if (b.B("diff") && !i.Diff) continue;
            b.Rows.Add(new BoardRow(i, i.Cat, i.Fam ? "族" : "类型", i.Family, i.Old, i.Diff ? i.New : "", i.Id, i.Bad) { Group = i.Cat, On = i.Diff && i.Bad.Length == 0, Warn = i.Bad.Length > 0 });
        }
        b.Head = $"{mine.Count} 个名字，会改 {n - bad} 个" + (bad > 0 ? $"，{bad} 个有问题没勾" : "") + (b.I("way") == 1 && book.Map != null ? $"　　按 {book.Name}" : ""); b.Note = note;
    }

    public static readonly Clip[] Clips =
    {
        new Clip("选规则，马上看到改完的样子", "左边选规则、填文字，右边「改成」那一列跟着变，看好了再改。", (s, t) =>
        {
            s.Text("加前缀", 14, 20, Stage.Mute, 11, -1); s.Frame(Stage.Blue, 14, 30, 80, 24); string w = "THL_"; int k = (int)(Stage.Ease(t, 0.2f, 0.5f) * 4 + 0.01f); s.Text(w.Substring(0, k), 20, 42, Stage.Ink, 12, -1);
            string[] n = { "单扇门", "双扇门", "推拉窗" }; for (int i = 0; i < 3; i++) s.Row(i, n[i] + (k > 0 ? " → " + w.Substring(0, k) + n[i] : ""), k > 0, false, 104, 166, 20); s.Button("改 3 个名字", 160, 96, 110, t is > 0.75f and < 0.83f); s.Click(t, 0.75f, 215, 107); s.Mouse(t, 0.05f, 60, 100, 0.18f, 60, 44, 0.5f, 60, 44, 0.72f, 215, 107); s.Done(t);
        }),
        new Clip("名字没规律，就用 Excel 填", "先导出 Excel，在「改成」一列填好、存盘，再点「选 Excel…」。", (s, t) =>
        {
            string[] h = { "现在的名字", "改成", "编号" }; for (int c = 0; c < 3; c++) { s.Text(h[c], 60 + c * 80, 20, c == 1 ? Stage.Blue : Stage.Mute, 10); for (int r = 0; r < 3; r++) { s.Frame(c == 1 && r == 1 && t > 0.25f ? Stage.Blue : Stage.Gray, 22 + c * 80, 32 + r * 24, 76, 20); s.Text(c == 0 ? "族" + (r + 1) : c == 2 ? "35" + r : r == 1 && t > 0.5f ? "防火门" : "", 60 + c * 80, 42 + r * 24, Stage.Ink, 10); } } s.Click(t, 0.25f, 140, 66); s.Mouse(t, 0.05f, 220, 112, 0.22f, 140, 66);
        }),
        new Clip("重名和非法字符先标出来", "橙色的是改不了的，最后一列写着原因，不勾它就行。", (s, t) =>
        {
            s.Row(0, "M1 → 门1", true, false); s.Row(1, "M2 → 门1    和另一个类型重名", false, false); s.Row(2, "M3 → 门3", true, false); if (t > 0.3f) s.Frame(Stage.Orange, 17, 28, 246, 23); s.Done(t);
        }),
    };
}
