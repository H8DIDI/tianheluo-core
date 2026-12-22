namespace KaifaTools.PanelSld;

internal static class SldMath
{
    /// <summary>
    /// 干线图布局：每个节点的 (列=层级, 行位置)。叶子依次占一行，父节点放在子节点中间；森林按 roots 的顺序往下排。成环时把回头的那条边忽略。
    /// </summary>
    public static Dictionary<int, (int Col, double Row)> Tree(IList<int> roots, Func<int, IEnumerable<int>> kids)
    {
        var res = new Dictionary<int, (int, double)>(); var seen = new HashSet<int>(); double next = 0;
        double Put(int n, int col) { seen.Add(n); var rs = new List<double>(); foreach (int k in kids(n).ToList()) if (!seen.Contains(k)) rs.Add(Put(k, col + 1)); double r = rs.Count > 0 ? (rs[0] + rs[rs.Count - 1]) / 2 : next++; res[n] = (col, r); return r; }
        foreach (int r in roots) if (!seen.Contains(r)) Put(r, 0); return res;
    }

    /// <summary>回路号排序键：数字按大小，其余按文字（1,3,5 这种多极号取第一个数）。</summary>
    public static string Key(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\d+", m => m.Value.PadLeft(6, '0'));
}
