using Autodesk.Revit.DB;

namespace THL.Plugins.ScheduleExcel;

public sealed class Change
{
    public Element Element = null!;
    public Parameter Param = null!;
    public string ScheduleName = "", Field = "", Old = "", New = "";
}

public sealed class ImportPlan
{
    public List<Change> Changes { get; } = new();
    public List<string> Issues { get; } = new();
    public int Rows, SheetsMatched;
    public int ElementsAffected => Changes.Select(c => c.Element.Id).Distinct().Count();
}

public sealed class ApplyResult
{
    public int Ok;
    public List<string> Failed { get; } = new();
    /// <summary>哪一处没写成、为什么。</summary>
    public List<(Change Item, string Why)> Bad { get; } = new();
    /// <summary>Revit 整个没接受，一处都没写。</summary>
    public bool Rolled;
}

/// <summary>明细表 ⇄ Excel：导出为 .xlsx，修改后按构件 ID 把改动写回 Revit。</summary>
public static class ScheduleService
{
    public const string MetaSheet = "__THL";
    const string IdHeader = "ElementId";

    // ------------------------------------------------------------ 公共小工具
    public static List<ViewSchedule> ListSchedules(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
            .Where(s => !s.IsTitleblockRevisionSchedule && !s.IsInternalKeynoteSchedule && !s.Definition.IsKeySchedule)
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    sealed class Col
    {
        public string Heading = "";
        public ScheduleField Field = null!;
        public bool Editable;
    }

    static List<Col> Columns(ViewSchedule s)
    {
        var def = s.Definition; var cols = new List<Col>();
        for (int i = 0; i < def.GetFieldCount(); i++)
        {
            var f = def.GetField(i);
            if (f.IsHidden) continue;
            var h = f.GetName();
            cols.Add(new Col { Heading = h, Field = f, Editable = f.FieldType == ScheduleFieldType.Instance });
        }
        return cols;
    }

    /// <summary>找到字段对应的参数（实例参数在构件上，类型参数在类型上）。</summary>
    static Parameter? FindParam(Document doc, Element e, ScheduleField f)
    {
        Element? holder = f.FieldType switch
        {
            ScheduleFieldType.Instance => e,
            ScheduleFieldType.ElementType => doc.GetElement(e.GetTypeId()),
            _ => null,
        };
        if (holder == null) return null;
        foreach (Parameter p in holder.Parameters)
            if (p.Id == f.ParameterId) return p;
        return null;
    }

    static string ValueText(Parameter? p)
    {
        if (p == null || !p.HasValue) return "";
        return p.StorageType == StorageType.String ? (p.AsString() ?? "") : (p.AsValueString() ?? "");
    }

    /// <summary>列表里显示用：几列、其中几列是实例参数（导回时可能能改）。</summary>
    public static (int All, int Edit) CountColumns(ViewSchedule s) { var c = Columns(s); return (c.Count, c.Count(x => x.Editable)); }

    // ------------------------------------------------------------ 导出
    public static int Export(Document doc, IReadOnlyList<ViewSchedule> schedules, string path, bool onlyEdit = false)
    {
        var sheets = new List<Sheet>(); var map = new Sheet(MetaSheet) { Hidden = true };
        map.Rows.Add(new List<string> { "SheetName", "ScheduleName", "ScheduleUniqueId", "Project" });
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MetaSheet };
        int totalRows = 0;

        foreach (var s in schedules)
        {
            var cols = Columns(s);
            var name = Xlsx.SafeSheetName(s.Name); var baseName = name; int k = 2;
            while (!used.Add(name)) name = Xlsx.SafeSheetName(baseName.Length > 27 ? baseName[..27] : baseName) + "_" + k++;
            var sh = new Sheet(name);
            var elems = new FilteredElementCollector(doc, s.Id).WhereElementIsNotElementType().ToList();
            // 只有“实例参数且参数本身可写”的列才标 RW（例如墙的长度是只读的，标 RO）
            foreach (var c in cols.Where(c => c.Editable))
                c.Editable = elems.Take(50).Select(e => FindParam(doc, e, c.Field)).Any(p => p != null && !p.IsReadOnly);
            if (onlyEdit && cols.Any(c => c.Editable))      // 留第一列认构件，其余只读的不导
                cols = cols.Where((c, i) => i == 0 || c.Editable).ToList();
            sh.Rows.Add(new List<string> { IdHeader }.Concat(cols.Select(c => c.Heading)).ToList());
            sh.Rows.Add(new List<string> { "RO" }.Concat(cols.Select(c => c.Editable ? "RW" : "RO")).ToList());

            foreach (var e in elems)
            {
                var row = new List<string> { e.Id.V().ToString() };
                foreach (var c in cols) row.Add(ValueText(FindParam(doc, e, c.Field)));
                sh.Rows.Add(row);
            }
            totalRows += elems.Count;
            sheets.Add(sh);
            map.Rows.Add(new List<string> { name, s.Name, s.UniqueId, doc.Title });
        }
        sheets.Add(map);
        Xlsx.Write(path, sheets);
        return totalRows;
    }

    // ------------------------------------------------------------ 导入：先出预览
    public static ImportPlan Plan(Document doc, string path)
    {
        var plan = new ImportPlan();
        var book = Xlsx.Read(path);
        var meta = book.FirstOrDefault(b => b.Name == MetaSheet);
        var byName = ListSchedules(doc).ToDictionary(s => s.Name, s => s, StringComparer.OrdinalIgnoreCase);
        var byUid = ListSchedules(doc).ToDictionary(s => s.UniqueId, s => s);

        foreach (var sh in book.Where(b => b.Name != MetaSheet))
        {
            ViewSchedule? sched = null;
            var m = meta?.Rows.Skip(1).FirstOrDefault(r => r.Count > 0 && r[0] == sh.Name);
            if (m != null && m.Count > 2 && byUid.TryGetValue(m[2], out var s1)) sched = s1;
            else if (m != null && m.Count > 1 && byName.TryGetValue(m[1], out var s2)) sched = s2;
            else if (byName.TryGetValue(sh.Name, out var s3)) sched = s3;
            if (sched == null) { plan.Issues.Add($"工作表「{sh.Name}」找不到对应的明细表，已跳过"); continue; }
            if (sh.Rows.Count < 3) continue;
            plan.SheetsMatched++;

            var header = sh.Rows[0]; var flags = sh.Rows[1];
            var cols = Columns(sched);
            // 按表头文字对应字段（允许用户调整列的顺序）；同名表头按先后顺序依次对应
            var taken = new HashSet<int>(); var colMap = new Dictionary<int, Col>();
            for (int c = 1; c < header.Count; c++)
            {
                var idx = cols.FindIndex(x => !taken.Contains(cols.IndexOf(x)) && x.Heading == header[c]);
                if (idx < 0) continue;
                taken.Add(idx); colMap[c] = cols[idx];
            }

            for (int r = 2; r < sh.Rows.Count; r++)
            {
                var row = sh.Rows[r];
                if (row.Count == 0 || !long.TryParse(row[0], out var id)) continue;
                plan.Rows++;
                var e = doc.GetElement(EidCompat.MakeEid(id));
                if (e == null) { plan.Issues.Add($"「{sh.Name}」第 {r + 1} 行：找不到构件 {id}（可能已被删除）"); continue; }

                foreach (var kv in colMap)
                {
                    var c = kv.Key; var col = kv.Value;
                    if (!col.Editable) continue;
                    if (c < flags.Count && flags[c] == "RO") continue;
                    var p = FindParam(doc, e, col.Field);
                    if (p == null || p.IsReadOnly) continue;
                    var cell = (c < row.Count ? row[c] : "").Trim();
                    var cur = ValueText(p).Trim();
                    if (cell == cur || SameNumber(doc, p, cell)) continue;
                    if (cell.Length == 0 && p.StorageType != StorageType.String) continue; // 数值类参数不能置空
                    plan.Changes.Add(new Change { Element = e, Param = p, ScheduleName = sched.Name, Field = col.Heading, Old = cur, New = cell });
                }
            }
        }
        return plan;
    }

#if NETFRAMEWORK
    /// <summary>同一个 net472 DLL 要在 2018~2024 都能跑：2021 及以前用 Definition.UnitType，2022 起改成 GetDataType()（ForgeTypeId），
    /// UnitFormatUtils.TryParse 的重载也跟着变。这里用反射按「在不在」挑，不在编译期绑死某一种。</summary>
    static bool TryParseUnits(Units units, Definition def, string text, out double value)
    {
        value = 0;
        object? spec = def.GetType().GetMethod("GetDataType", Type.EmptyTypes)?.Invoke(def, null)
                    ?? def.GetType().GetMethod("GetSpecTypeId", Type.EmptyTypes)?.Invoke(def, null)
                    ?? def.GetType().GetProperty("UnitType")?.GetValue(def);
        if (spec == null) return false;
        foreach (var m in typeof(UnitFormatUtils).GetMethods())
        {
            if (m.Name != "TryParse") continue;
            var ps = m.GetParameters();
            if (ps.Length != 4 || !ps[1].ParameterType.IsInstanceOfType(spec) || ps[2].ParameterType != typeof(string)) continue;
            var args = new object?[] { units, spec, text, 0.0 };
            if (m.Invoke(null, args) is bool ok && ok) { value = (double)args[3]!; return true; }
            return false;
        }
        return false;
    }
#endif

    /// <summary>数值参数按数值比较：Excel 里的「2400」「2400.0」「2,400」和 Revit 的 2400 mm 是同一个值，不算改动。</summary>
    static bool SameNumber(Document doc, Parameter p, string cell)
    {
        try
        {
            if (p.StorageType == StorageType.Integer)
                return int.TryParse(cell.Replace(",", ""), out var i) && i == p.AsInteger();
            if (p.StorageType != StorageType.Double) return false;
#if NETFRAMEWORK
            if (!TryParseUnits(doc.GetUnits(), p.Definition, cell.Replace(",", ""), out double v)) return false;
#else
            if (!UnitFormatUtils.TryParse(doc.GetUnits(), p.Definition.GetDataType(), cell.Replace(",", ""), out double v)) return false;
#endif
            return Math.Abs(v - p.AsDouble()) <= 1e-6 * Math.Max(1.0, Math.Abs(v));
        }
        catch { return false; }
    }

    // ------------------------------------------------------------ 导入：应用（单个事务，可一步撤销）
    public static ApplyResult Apply(Document doc, ImportPlan plan) => Apply(doc, plan.Changes);
    public static ApplyResult Apply(Document doc, IEnumerable<Change> changes)
    {
        var res = new ApplyResult();
        void Fail(Change ch, string why) { res.Bad.Add((ch, why)); res.Failed.Add($"{ch.ScheduleName} · {ch.Element.Id.V()} · {ch.Field}：{why}"); }
        using var tx = new Transaction(doc, "天河落 明细表导入");
        tx.Start();
        foreach (var ch in changes)
        {
            try
            {
                bool ok = ch.Param.StorageType == StorageType.String
                    ? ch.Param.Set(ch.New)
                    : ch.Param.SetValueString(ch.New);
                if (ok) res.Ok++;
                else Fail(ch, $"值「{ch.New}」写不进去（格式不对或参数受限）");
            }
            catch (Exception ex)
            {
                Fail(ch, ex.Message);
            }
        }
        if (tx.Commit() != TransactionStatus.Committed)
        {
            // 例如有构件被别人占用（协同）：Revit 整个回滚了，一项都没写进去
            res.Failed.Insert(0, $"Revit 没能提交这次修改（常见原因：有构件被别人占用或模型不是最新），{res.Ok} 项都已撤销，模型未改动。");
            res.Ok = 0; res.Rolled = true;
        }
        return res;
    }
}
