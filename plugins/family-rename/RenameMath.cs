namespace KaifaTools.FamilyRename;

/// <summary>一个名字：族名或类型名。Scope 相同的不能重名（族按类别，类型按族）。</summary>
internal sealed class Item { public long Id; public bool Fam; public string Cat = "", Family = "", Old = "", New = "", Scope = "", Bad = ""; public bool Diff => New != Old; }

/// <summary>改名规则和先后顺序。不碰 Revit。</summary>
internal static class RenameMath
{
    public static readonly string[] Rules = { "加前缀", "加后缀", "查找替换", "全部大写", "全部小写", "去掉首尾空格", "去掉前几个字", "去掉后几个字" };
    private const string Not = "\\:{}[]|;<>?`~";
    public static bool NeedText(int rule) => rule < 3 || rule > 5;

    /// <summary>名字有什么问题；空串表示没问题。</summary>
    public static string Problem(string s)
    {
        if (s.Trim().Length == 0) return "名字是空的"; if (s != s.Trim()) return "首尾有空格";
        var bad = s.Where(c => Not.IndexOf(c) >= 0).Distinct().ToList(); return bad.Count > 0 ? "不能用 " + string.Join(" ", bad) : "";
    }

    /// <summary>去掉几个字时 a 填个数，不够长的名字不动；前后缀已经有的不重复加。</summary>
    public static string Apply(string s, int rule, string a, string b)
    {
        switch (rule)
        {
            case 0: return s.StartsWith(a, StringComparison.Ordinal) ? s : a + s;
            case 1: return s.EndsWith(a, StringComparison.Ordinal) ? s : s + a;
            case 2: return a.Length > 0 ? s.Replace(a, b) : s;
            case 3: return s.ToUpperInvariant();
            case 4: return s.ToLowerInvariant();
            case 5: return s.Trim();
            default: return int.TryParse(a, out int n) && n > 0 && n < s.Length ? rule == 6 ? s.Substring(n) : s.Substring(0, s.Length - n) : s;
        }
    }

    /// <summary>写好每个要改的名字的 Bad。重名的只标要改的那几个，不改的不标。</summary>
    public static void Check(List<Item> all)
    {
        foreach (var i in all) i.Bad = i.Diff ? Problem(i.New) : "";
        // 标了问题的按原名算，会不会因此又和别人重名，要再查一遍
        for (bool again = true; again;)
        {
            again = false;
            foreach (var g in all.GroupBy(i => (i.Scope, (i.Diff && i.Bad == "" ? i.New : i.Old).ToLowerInvariant())).Where(g => g.Count() > 1))
                foreach (var i in g.Where(i => i.Diff && i.Bad == "")) { i.Bad = "和另一个" + (i.Fam ? "族" : "类型") + "重名"; again = true; }
        }
    }

    /// <summary>依次执行的改名步骤。名字互换（A↔B）这种转圈的，先借一个临时名让开。先 Check，有 Bad 的不改。</summary>
    public static List<(Item Item, string Name)> Steps(List<Item> all)
    {
        var used = new Dictionary<(string, string), Item>(); foreach (var i in all) used[(i.Scope, i.Old.ToLowerInvariant())] = i;
        var cur = all.ToDictionary(i => i, i => i.Old); var wait = all.Where(i => i.Diff && i.Bad == "").ToList(); var steps = new List<(Item, string)>();
        void Go(Item i, string name) { used.Remove((i.Scope, cur[i].ToLowerInvariant())); used[(i.Scope, name.ToLowerInvariant())] = i; cur[i] = name; steps.Add((i, name)); }
        while (wait.Count > 0)
        {
            var now = new List<Item>(); foreach (var i in wait) if (!used.TryGetValue((i.Scope, i.New.ToLowerInvariant()), out var who) || who == i) { Go(i, i.New); now.Add(i); }
            if (now.Count > 0) { var done = new HashSet<Item>(now); wait.RemoveAll(done.Contains); continue; }
            var f = wait[0]; int n = 1; while (used.ContainsKey((f.Scope, $"{cur[f]}_临时{n}".ToLowerInvariant()))) n++; Go(f, $"{cur[f]}_临时{n}");
        }
        return steps;
    }

    /// <summary>从 Excel 的几张表里找「编号」「改成」两列；空着的不改。</summary>
    public static Dictionary<long, string>? FromSheets(IEnumerable<List<List<string>>> sheets)
    {
        foreach (var s in sheets)
        {
            if (s.Count == 0) continue; int a = s[0].IndexOf("编号"), b = s[0].IndexOf("改成"); if (a < 0 || b < 0) continue;
            var d = new Dictionary<long, string>(); foreach (var r in s.Skip(1)) if (a < r.Count && b < r.Count && r[b].Trim().Length > 0 && double.TryParse(r[a], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double id)) d[(long)id] = r[b].Trim();
            return d;
        }
        return null;
    }
}
