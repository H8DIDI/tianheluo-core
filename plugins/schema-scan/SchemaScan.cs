using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>看各家插件在模型里存了什么隐藏数据，不要的清掉。</summary>
public class SchemaScanCommand : KitCommand
{
    protected override string Title => "插件残留数据检查";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var ss = Schema.ListSchemas().Select(s => (S: s, Ids: new FilteredElementCollector(d).WherePasses(new ExtensibleStorageFilter(s.GUID)).ToElementIds())).Where(x => x.Ids.Count > 0).OrderByDescending(x => x.Ids.Count).ToList(); if (ss.Count == 0) { c.Say("模型里没有插件存的隐藏数据。"); return; } string Acc(AccessLevel l) => l switch { AccessLevel.Public => "公开", AccessLevel.Vendor => "只限原厂商", _ => "只限原插件" }; string Name(Schema s) { try { return s.SchemaName; } catch (Autodesk.Revit.Exceptions.ApplicationException) { return s.GUID.ToString(); } } bool Read(Schema s) { try { return s.ReadAccessGranted(); } catch (Autodesk.Revit.Exceptions.ApplicationException) { return false; } }
        int m = Menu.Show(Title, $"{ss.Count} 种隐藏数据，存在 {ss.Sum(x => x.Ids.Count)} 个构件上。这些数据是插件写的，Revit 界面里看不到。删掉后原来的插件可能认不出自己做的东西。", "看有哪些、存在谁身上", "看选中构件上存的内容", "清掉选定的数据"); if (m < 0) return; if (m == 1)
        {
            var rows = new List<object[]>(); foreach (var e in c.SelectedOrPick(_ => true, "构件")) foreach (var g in e.GetEntitySchemaGuids()) { var s = Schema.Lookup(g); if (s is null) { rows.Add(new object[] { K.Label(e), g.ToString(), "", "数据的定义没有载入" }); continue; } if (!Read(s)) { rows.Add(new object[] { K.Label(e), Name(s), "", "不让读（" + Acc(s.ReadAccessLevel) + "）" }); continue; } var en = e.GetEntity(s); foreach (var f in s.ListFields()) rows.Add(new object[] { K.Label(e), Name(s), f.FieldName, Val(en, f) }); } if (rows.Count == 0) { c.Say("选中的构件上没有插件数据。"); return; } Sheet.View(Title, "", new[] { "构件", "数据名", "字段", "内容" }, rows); return;
        }
        var hd = new[] { "数据名", "厂商标识", "说明", "构件数", "字段", "谁能读", "谁能改" }; var data = ss.Select(x => new object[] { Name(x.S), x.S.VendorId ?? "", (x.S.Documentation ?? "").Replace('\n', ' '), x.Ids.Count, Read(x.S) ? string.Join("、", x.S.ListFields().Select(f => f.FieldName)) : "", Acc(x.S.ReadAccessLevel), Acc(x.S.WriteAccessLevel) }).ToList(); if (m == 0) { Sheet.View(Title, "双击选中带这种数据的构件。", hd, data, i => c.Select(ss[i].Ids)); return; }
        var pick = Sheet.Pick(Title, "勾上的会从所有构件上删掉。只能删「公开」的；THL 开头的是天河落插件自己用的，删了会丢失进度、编号等记录。", hd, data, "删除", _ => false); if (pick is null || pick.Count == 0) return; int n = 0; var bad = new List<string>(); c.Tx(Title, () => { foreach (int i in pick) { var (_, fl) = c.Each(ss[i].Ids, x => Name(ss[i].S), x => { d.GetElement(x).DeleteEntity(ss[i].S); n++; }); if (fl.Count > 0) bad.Add($"{fl[0]}（共 {fl.Count} 个构件）"); } }); c.Done($"清掉了 {n} 个构件上的数据。", bad);
    }
    /// <summary>字段类型是运行时才知道的，用反射按类型取；带单位的字段各年份写法不同，取不到就说明一声。</summary>
    private static string Val(Entity en, Field f)
    {
        try { Type t = f.ContainerType switch { ContainerType.Array => typeof(IList<>).MakeGenericType(f.ValueType), ContainerType.Map => typeof(IDictionary<,>).MakeGenericType(f.KeyType, f.ValueType), _ => f.ValueType }; var g = typeof(Entity).GetMethods().First(m => m.Name == "Get" && m.IsGenericMethod && m.GetParameters() is { Length: 1 } p && p[0].ParameterType == typeof(Field)).MakeGenericMethod(t); var v = g.Invoke(en, new object[] { f }); string s = v switch { null => "", string x => x, Entity => "（嵌套数据）", System.Collections.IEnumerable l => string.Join("；", l.Cast<object>().Take(20)), _ => v.ToString() ?? "" }; return s.Length > 300 ? s.Substring(0, 300) + "…" : s; }
        catch (System.Reflection.TargetInvocationException) { return "（带单位的数，或内容读不出）"; }
    }
}
