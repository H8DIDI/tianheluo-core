namespace THL.Host;

/// <summary>功能区排版：每个分类一个面板；插件多了以后每个面板只直接放前几个，其余收进「更多 ▾」。不依赖 AutoCAD，可单独测试。</summary>
public static class RibbonPlan
{
    /// <summary>启用的插件不超过这个数时全部直接显示。</summary>
    public const int ShowAllUpTo = 10;
    /// <summary>超过后每个分类直接显示的个数。</summary>
    public const int DirectPerPanel = 3;

    public sealed class Panel<T>
    {
        public string Title = "";
        public List<T> Direct = new();
        public List<T> More = new();
    }

    /// <param name="items">已按用户排序的插件</param>
    /// <param name="order">商店清单里的分类顺序；清单里没有的分类按出现先后排在后面</param>
    public static List<Panel<T>> Build<T>(IReadOnlyList<T> items, Func<T, string> category, IEnumerable<string> order)
    {
        var rank = order.Distinct().Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i);
        var result = new List<Panel<T>>();
        // GroupBy / OrderBy 都是稳定的：分类内保持用户排序，没有名次的分类保持出现先后
        foreach (var g in items.GroupBy(x => category(x) is { } c && c.Trim().Length > 0 ? c.Trim() : "其它")
                     .OrderBy(g => rank.TryGetValue(g.Key, out var i) ? i : int.MaxValue))
        {
            var all = g.ToList();
            // 只多出一个时直接放出来，不为一个插件做下拉
            int direct = items.Count <= ShowAllUpTo || all.Count <= DirectPerPanel + 1 ? all.Count : DirectPerPanel;
            result.Add(new Panel<T> { Title = g.Key, Direct = all.Take(direct).ToList(), More = all.Skip(direct).ToList() });
        }
        return result;
    }
}
