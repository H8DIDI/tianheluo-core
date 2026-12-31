namespace THL.Host;

/// <summary>功能区默认布局（纯计算，不依赖 Revit，单元测试直接编译）：
/// 按用途分面板，小按钮三个一列堆叠；一个面板超过 6 个时，第 6 格是「更多 ▾」下拉。</summary>
public static class Layout
{
    public const string Build = "建模布置", Edit = "编辑修改", Look = "查看定位", Anno = "标注标记", Sheet = "视图出图",
        Check = "检查清理", Calc = "算量计算", Data = "参数数据", Share = "协同交付", Tools = "工位工具";

    /// <summary>面板按「在做什么」分，各专业一样；从左到右按建模的先后。</summary>
    public static readonly string[] Panels = { Build, Edit, Look, Anno, Sheet, Check, Calc, Data, Share, Tools };

    /// <summary>一个面板最多几格（两列 × 三行）。</summary>
    public const int Cells = 6;

    /// <summary>插件放哪个面板：归类表优先，表里没有的（新插件、用户自己装的）按商店分类兜底。</summary>
    public static string PanelOf(string id, string category)
    {
        var known = Preset.Find(id)?.Panel ?? Taxonomy.PanelOf(id);
        if (known != null) return known;
        return category switch
        {
            "场地与道路" or "结构与钢筋" or "砌体与装修" or "建模辅助" => Build,
            "机电管线" or "井与排管" or "市政管线" => Edit,
            "视图与显示" or "视图管理" => Look,
            "标注与标记" => Anno,
            "图纸与导出" or "出图打印" or "导出" or "井大样出图" => Sheet,
            "模型检查与清理" => Check,
            "工程量统计" => Calc,
            "参数与族" or "数据处理" => Data,
            "协同与对接" => Share,
            _ => Tools,
        };
    }

    public sealed class PanelPlan
    {
        public string Title = "";
        /// <summary>每列 1～3 个插件 id；null 表示这一格是「更多 ▾」。</summary>
        public List<List<string?>> Columns = new();
        /// <summary>收进「更多 ▾」的插件。</summary>
        public List<string> More = new();
    }

    /// <summary>ids 已按用户顺序排好。没有插件的面板不出现。</summary>
    public static List<PanelPlan> Plan(IEnumerable<(string Id, string Category)> items)
    {
        var byPanel = items.GroupBy(i => PanelOf(i.Id, i.Category)).ToDictionary(g => g.Key, g => g.Select(i => i.Id).ToList());
        var result = new List<PanelPlan>();
        foreach (var title in Panels)
        {
            if (!byPanel.TryGetValue(title, out var ids)) continue;
            var plan = new PanelPlan { Title = title };
            var cells = new List<string?>(ids);
            if (ids.Count > Cells)
            {
                cells = ids.Take(Cells - 1).Cast<string?>().ToList();
                cells.Add(null);
                plan.More = ids.Skip(Cells - 1).ToList();
            }
            // 4 个排成 2+2，其余先排满 3 个一列
            int first = cells.Count == 4 ? 2 : 3;
            for (int i = 0; i < cells.Count; i += first) plan.Columns.Add(cells.Skip(i).Take(first).ToList());
            result.Add(plan);
        }
        return result;
    }
}
