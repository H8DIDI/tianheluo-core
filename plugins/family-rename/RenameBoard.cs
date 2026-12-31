using KaifaTools.Kit;

namespace KaifaTools.FamilyRename;

/// <summary>窗口，不碰 Revit。</summary>
internal static class RenameBoard
{
    /// <summary>直接写下的新名字：编号 → 新名字。比规则优先。</summary>
    internal sealed class Book { public readonly Dictionary<long, string> Hand = new Dictionary<long, string>(); }

    public static KitBoard Make(string title, IList<string> cats, Book book, Func<KitBoard, List<Item>> read)
    {
        var b = new KitBoard(title, "family-rename", ("类别", 85), ("是", 45), ("族", 150), ("现在的名字", 170), ("改成（点一下直接写）", 180), ("编号", 70), ("问题", 120)) { Size = new System.Drawing.Size(1300, 720), Empty = "没有符合条件的名字，放宽左边的条件试试", EditCol = 4 };
        Func<KitBoard, bool> one = x => x.I("rule1") > 0, two = x => one(x) && x.I("rule2") > 0; var rules = new[] { "（不用规则）" }.Concat(RenameMath.Rules).ToList();
        b.Part("列出哪些").Choice("what", "列出", new[] { "族名和类型名", "只列族名", "只列类型名" }).Many("cats", "类别", cats, true, 7).Text("has", "只要名字里含这些字的", "", "可以空着。").Bool("sys", "也列系统族的类型（墙、楼板、管道等）", false).Bool("diff", "只列会变的", false)
            .Part("怎么改").Tip("在右边「改成」那一列点一下，直接写新名字，回车到下一行。也能把 Excel 里复制的一列粘贴进来。")
            .Choice("rule1", "一批名字按规则改", rules).Text("a1", "文字或个数", "").When(x => one(x) && RenameMath.NeedText(x.I("rule1") - 1)).Text("b1", "换成", "", "空着就是删掉。").When(x => x.I("rule1") == 3)
            .Choice("rule2", "接着再做", rules).When(one).Text("a2", "文字或个数", "").When(x => two(x) && RenameMath.NeedText(x.I("rule2") - 1)).Text("b2", "换成", "", "空着就是删掉。").When(x => two(x) && x.I("rule2") == 3);
        List<Item> all = new List<Item>(); b.Calc = x => Go(x, book, y => all = read(y)); b.Help(Clips);
        b.Edit = l =>
        {
            // 写回原名或清空，就是不改这个
            foreach (var (r, t) in l) { var i = (Item)r.Tag!; string v = t.Trim(); i.New = v.Length > 0 ? v : i.Old; book.Hand[i.Id] = i.New; r.On = i.Diff; }
            RenameMath.Check(all); foreach (var r in b.Rows) { var i = (Item)r.Tag!; r.V[4] = i.Diff ? i.New : ""; r.V[6] = i.Bad; r.Warn = i.Bad.Length > 0; if (r.Warn) r.On = false; } foreach (var (r, _) in l) { var i = (Item)r.Tag!; r.On = i.Diff && i.Bad.Length == 0; } b.Head = Sum(b);
        };
        b.Button("清掉手写的", _ => { int n = book.Hand.Count; book.Hand.Clear(); return n > 0 ? $"清掉了 {n} 个手写的新名字。" : "没有手写的新名字。"; });
        return b;
    }

    private static string Sum(KitBoard b) { int bad = b.Rows.Count(r => r.Warn), n = b.Rows.Count(r => ((Item)r.Tag!).Diff); return $"{b.Rows.Count} 个名字，会改 {n - bad} 个" + (bad > 0 ? $"，{bad} 个有问题没勾" : ""); }

    private static IEnumerable<string> Go(KitBoard b, Book book, Func<KitBoard, List<Item>> read)
    {
        yield return "正在读名字…"; var all = read(b); string has = b.S("has"), note = "";
        bool Mine(Item i) => (b.I("what") == 0 || i.Fam == (b.I("what") == 1)) && (has.Length == 0 || i.Old.IndexOf(has, StringComparison.OrdinalIgnoreCase) >= 0);
        var steps = new List<(int R, string A, string B)>(); if (b.I("rule1") > 0) { steps.Add((b.I("rule1") - 1, b.S("a1"), b.S("b1"))); if (b.I("rule2") > 0) steps.Add((b.I("rule2") - 1, b.S("a2"), b.S("b2"))); }
        foreach (var s in steps) { if (RenameMath.NeedText(s.R) && s.A.Length == 0) note = $"「{RenameMath.Rules[s.R]}」还没填文字。"; else if (s.R > 5 && !int.TryParse(s.A, out _)) note = $"「{RenameMath.Rules[s.R]}」要填个数。"; }
        var mine = all.Where(Mine).ToList(); foreach (var i in all) i.New = i.Old;
        foreach (var i in mine) { if (book.Hand.TryGetValue(i.Id, out var v)) i.New = v; else if (note.Length == 0) foreach (var s in steps) i.New = RenameMath.Apply(i.New, s.R, s.A, s.B); }
        RenameMath.Check(all);
        foreach (var i in mine) if (i.Diff || !b.B("diff")) b.Rows.Add(new BoardRow(i, i.Cat, i.Fam ? "族" : "类型", i.Family, i.Old, i.Diff ? i.New : "", i.Id, i.Bad) { Group = i.Cat, On = i.Diff && i.Bad.Length == 0, Warn = i.Bad.Length > 0 });
        b.Head = Sum(b); b.Note = note;
    }

    public static readonly Clip[] Clips =
    {
        new Clip("点一下，直接写新名字", "在「改成」那一列点一下就能写，回车到下一行接着写。写完点右下角的按钮。", (s, t) =>
        {
            string[] o = { "M1", "M2", "M3" }, n = { "单扇门", "双扇门", "" }; s.Text("现在的名字", 66, 14, Stage.Mute, 10); s.Text("改成", 186, 14, Stage.Blue, 10);
            for (int r = 0; r < 3; r++) { float at = 0.2f + r * 0.22f; bool on = t > at && (r == 2 || t < at + 0.22f); s.Frame(Stage.Gray, 14, 26 + r * 22, 104, 19); s.Text(o[r], 66, 35 + r * 22, Stage.Ink, 10); s.Frame(on ? Stage.Blue : Stage.Gray, 122, 26 + r * 22, 142, 19); int k = (int)(Stage.Ease(t, at + 0.03f, at + 0.16f) * n[r].Length + 0.01f); s.Text(n[r].Substring(0, k), 193, 35 + r * 22, Stage.Ink, 10); }
            s.Button("改 2 个名字", 154, 95, 110, t is > 0.84f and < 0.92f); s.Click(t, 0.2f, 193, 35); s.Click(t, 0.84f, 209, 106); s.Mouse(t, 0.02f, 60, 108, 0.18f, 193, 35, 0.68f, 193, 35, 0.82f, 209, 106); s.Done(t, 0.93f);
        }),
        new Clip("一批名字，用规则一起改", "左边选规则、填文字，右边「改成」那一列跟着变，看好了再改。", (s, t) =>
        {
            s.Text("加前缀", 14, 20, Stage.Mute, 11, -1); s.Frame(Stage.Blue, 14, 30, 80, 24); string w = "THL_"; int k = (int)(Stage.Ease(t, 0.2f, 0.5f) * 4 + 0.01f); s.Text(w.Substring(0, k), 20, 42, Stage.Ink, 12, -1);
            string[] n = { "单扇门", "双扇门", "推拉窗" }; for (int i = 0; i < 3; i++) s.Row(i, n[i] + (k > 0 ? " → " + w.Substring(0, k) + n[i] : ""), k > 0, false, 104, 166, 20); s.Button("改 3 个名字", 160, 96, 110, t is > 0.75f and < 0.83f); s.Click(t, 0.75f, 215, 107); s.Mouse(t, 0.05f, 60, 100, 0.18f, 60, 44, 0.5f, 60, 44, 0.72f, 215, 107); s.Done(t);
        }),
        new Clip("重名和非法字符先标出来", "橙色的是改不了的，最后一列写着原因，不勾它就行。", (s, t) =>
        {
            s.Row(0, "M1 → 门1", true, false); s.Row(1, "M2 → 门1    和另一个类型重名", false, false); s.Row(2, "M3 → 门3", true, false); if (t > 0.3f) s.Frame(Stage.Orange, 17, 28, 246, 23); s.Done(t);
        }),
    };
}
