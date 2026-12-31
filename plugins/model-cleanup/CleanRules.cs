namespace KaifaTools.Cleanup;

/// <summary>一类能清的东西。</summary>
internal sealed class Kind
{
    public readonly string Key, Name, Action, Tip;
    public readonly bool Deletes, On;
    /// <summary>警告文字的关键词，一组里全部命中才算（中文版、英文版 Revit 都认）。</summary>
    public readonly string[][] Words;
    public Kind(string key, string name, string action, bool deletes, bool on, string tip, params string[][] words) { Key = key; Name = name; Action = action; Deletes = deletes; On = on; Tip = tip; Words = words; }

    // 顺序就是窗口左边的顺序，也是执行顺序：先处理构件，再清没人用的族和类型（前面删掉的会让后面多出可清的）
    public static readonly Kind[] All =
    {
        new Kind("dup", "重复构件", "删除多余的，每处留一个", true, true, "同一个位置叠着一模一样的构件，会让工程量翻倍。"),
        new Kind("lines", "重叠的线", "删除被盖住的那条", true, true, "一条线完全盖住另一条。", new[] { "线", "重叠" }, new[] { "lines overlap" }),
        new Kind("room_multi", "同一区域的多余房间", "保留最早建的，删除多余的", true, true, "一个封闭区域里放了好几个房间或空间。", new[] { "多个", "同一" }, new[] { "multiple", "same" }),
        new Kind("unjoin", "连接了但没碰到", "取消连接", false, true, "两个构件连接着，其实不相交，会拖慢模型。", new[] { "连接", "不相交" }, new[] { "joined", "not intersect" }),
        new Kind("offaxis", "稍微歪了的墙和线", "转正", false, true, "差一点点才水平或垂直，标注和对齐会出错。", new[] { "偏离轴" }, new[] { "off axis" }),
        new Kind("mark", "标记值重复", "后面的加编号", false, true, "两个构件用了同一个标记，最早建的保留原值。", new[] { "标记", "重复" }, new[] { "duplicate", "mark" }),
        new Kind("tag_out", "跑到房间外的标记", "移回房间中间", false, true, "房间标记不在自己的房间里。", new[] { "标记", "之外" }, new[] { "标记", "外部" }, new[] { "tag", "outside" }),
        new Kind("room_open", "没有围合的房间", "删除房间，填过的数据会丢", true, false, "房间四周没有封闭。多数情况应该去补墙，不是删房间。", new[] { "不", "闭合" }, new[] { "not in a properly" }, new[] { "not enclosed" }),
        new Kind("room_none", "没放置的房间", "删除", true, false, "明细表里有、图上没有的房间。"),
        new Kind("cad", "导入的 CAD 图", "删除", true, false, "直接导入（不是链接）的 CAD，会带进大量图层和线型。"),
        new Kind("template", "没人用的视图样板", "删除", true, false, "没有任何视图在用。"),
        new Kind("filter", "没人用的过滤器", "删除", true, false, "没有任何视图和样板在用。"),
        new Kind("other", "其他警告", "删除较新的那个构件", true, false, "插件认不出的警告。勾之前先双击看看，确定多余再删。"),
        new Kind("purge", "未使用的族和类型", "删除", true, true, "和 Revit 的「清除未使用项」是同一份清单，能让文件变小。"),
    };
    public static Kind Of(string key) => All.First(k => k.Key == key);
}

/// <summary>用户能调的规则。</summary>
internal sealed class CleanRules
{
    public bool KeepNewest;                 // 重复构件保留最新的（默认留最早的）
    public double TolMm = 1;                // 位置差多少以内算重叠
    public double MaxDeg = 2;               // 偏差不超过几度才转正
    public string MarkSep = "-";
    public string[] KeepNames = Array.Empty<string>();   // 名字里带这些字的一律不删
    public string[] KeepCats = { "电线" };               // 这些类别的类型不清
    public bool AllowHosts;                 // 允许删带门窗的构件
    public bool Again = true;               // 删完又冒出来的未使用项接着清

    public bool Keeps(string name) => KeepNames.Any(w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
    public bool KeepsCat(string cat) => KeepCats.Any(w => string.Equals(cat, w, StringComparison.OrdinalIgnoreCase));
    public static string[] Words(string s) => s.Split(new[] { '\n', '\r', ';', '；', ',', '，', '、' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToArray();
}

/// <summary>清单里的一行。只存编号和文字，不存 Revit 对象：删过东西以后旧对象一读就报错。</summary>
internal sealed class Item
{
    public readonly Kind Kind; public readonly long Id; public readonly string Name, Cat;
    public long Other = -1;                 // 连接的另一个构件
    public string Value = "";               // 要写的新标记
    public string Note = "";                // 会怎么处理、或者没做成的原因
    public bool On, Failed;
    public Item(Kind kind, long id, string name, string cat, string note = "") { Kind = kind; Id = id; Name = name; Cat = cat; Note = note; On = kind.On; }
    public bool Match(string q) => q.Length == 0 || Has(Name, q) || Has(Cat, q) || Has(Note, q) || Id.ToString() == q;
    private static bool Has(string s, string q) => s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
}

/// <summary>不碰 Revit 的判断，可以离线测试。</summary>
internal static class CleanMath
{
    /// <summary>警告文字属于哪一类；认不出的算「其他」。</summary>
    public static Kind Classify(string text)
    {
        string t = text.ToLowerInvariant();
        if (!t.Contains("type mark") && !t.Contains("类型标记"))      // 类型标记重复要改类型，不能按构件改
            foreach (var k in Kind.All)
                if (k.Words.Any(g => g.All(t.Contains))) return k;
        return Kind.Of("other");
    }

    public static string NextMark(string v, string sep, HashSet<string> used)
    {
        for (int n = 2; ; n++) if (used.Add(v + sep + n)) return v + sep + n;
    }

    /// <summary>方向离最近的横竖差多少弧度；已经正了、或差得太多（本来就是斜的）返回 0。</summary>
    public static double Snap(double dx, double dy, double maxDeg)
    {
        if (Math.Abs(dx) < 1e-12 && Math.Abs(dy) < 1e-12) return 0;
        double a = Math.Atan2(dy, dx), q = Math.PI / 2, d = a - Math.Round(a / q) * q;
        return Math.Abs(d) < 1e-9 || Math.Abs(d) > maxDeg * Math.PI / 180 ? 0 : d;
    }

    /// <summary>线段 b 是不是整条落在线段 a 上。坐标依次是 x0 y0 z0 x1 y1 z1。</summary>
    public static bool Covers(double[] a, double[] b, double tol)
    {
        double[] d = { a[3] - a[0], a[4] - a[1], a[5] - a[2] }; double l = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
        if (l < tol) return false;
        for (int e = 0; e < 6; e += 3)
        {
            double[] p = { b[e] - a[0], b[e + 1] - a[1], b[e + 2] - a[2] };
            double t = (p[0] * d[0] + p[1] * d[1] + p[2] * d[2]) / l, off2 = p[0] * p[0] + p[1] * p[1] + p[2] * p[2] - t * t;
            if (off2 > tol * tol || t < -tol || t > l + tol) return false;
        }
        return true;
    }

    /// <summary>整批做；这批不行就对半拆开，直到找出是哪几个不行。attempt 成功返回 null，失败时必须已经完全撤回。</summary>
    public static void Bisect<T>(IList<T> items, Func<IList<T>, string?> attempt, Action<T, string> bad)
    {
        if (items.Count == 0) return;
        string? why = attempt(items);
        if (why == null) return;
        if (items.Count == 1) { bad(items[0], why); return; }
        int m = items.Count / 2;
        Bisect(items.Take(m).ToList(), attempt, bad); Bisect(items.Skip(m).ToList(), attempt, bad);
    }

    /// <summary>主按钮上的字：删几个、修几个。</summary>
    public static string ButtonText(IEnumerable<Item> on)
    {
        int del = 0, fix = 0; foreach (var i in on) if (i.Kind.Deletes) del++; else fix++;
        return del + fix == 0 ? "先勾选要清理的" : del == 0 ? $"修正 {fix} 项" : fix == 0 ? $"删除 {del} 项" : $"删除 {del} 项，修正 {fix} 项";
    }
}

/// <summary>窗口要用到的几件事，真正的实现在 CleanModel；分开是为了不开 Revit 也能看窗口。</summary>
internal interface ICleanModel
{
    string DocName { get; }
    int WarningCount { get; }
    /// <summary>一步一步扫描，每步返回下一步在做什么；找到的往 into 里加。</summary>
    IEnumerable<string> Scan(CleanRules r, List<Item> into);
    /// <summary>执行。做成的不在返回值里；返回没做成的（Note 是原因）。</summary>
    CleanResult Run(CleanRules r, IList<Item> items, bool purgeAll, Action<string> progress);
    void Locate(IEnumerable<Item> items);
}

internal sealed class CleanResult { public int Deleted, Fixed, Extra, WarningsBefore, WarningsAfter; public readonly List<Item> Failed = new List<Item>(); }
