using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.AssetList;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>设备资产编码与台账：按规则编码、写回参数，导出运维台账和 COBie 格式的表。</summary>
public class AssetListCommand : KitCommand
{
    protected override string Title => "设备资产台账";
    private static readonly (string N, BuiltInCategory C)[] Cats = { ("机械设备", BuiltInCategory.OST_MechanicalEquipment), ("电气设备", BuiltInCategory.OST_ElectricalEquipment), ("电气装置", BuiltInCategory.OST_ElectricalFixtures), ("照明设备", BuiltInCategory.OST_LightingFixtures), ("卫浴装置", BuiltInCategory.OST_PlumbingFixtures), ("管路附件", BuiltInCategory.OST_PipeAccessory), ("风管附件", BuiltInCategory.OST_DuctAccessory), ("专用设备", BuiltInCategory.OST_SpecialityEquipment), ("安防设备", BuiltInCategory.OST_SecurityDevices), ("火警设备", BuiltInCategory.OST_FireAlarmDevices), ("喷头", BuiltInCategory.OST_Sprinklers), ("家具", BuiltInCategory.OST_Furniture), ("门", BuiltInCategory.OST_Doors) };
    private static string T(Element? e, BuiltInParameter b) => e is null ? "" : K.Text(e.get_Parameter(b)).Trim();

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var sel = c.Selected(e => e is FamilyInstance && Cats.Any(x => e.Is(x.C))); var cnt = Cats.Select(x => c.Cat(x.C).OfType<FamilyInstance>().Where(f => f.SuperComponent is null).ToList()).ToList(); var have = Enumerable.Range(0, Cats.Length).Where(i => cnt[i].Count > 0).ToList(); if (have.Count == 0) throw new KitException("项目里没有设备类的构件。"); var tp = K.TextParams(have.SelectMany(i => cnt[i].Take(5)).Cast<Element>().ToList()); const string Mk = "标记（自带）";
        var a = new Ask(Title, sel.Count > 0 ? $"只处理选中的 {sel.Count} 个。" : "整个项目。", "asset-list"); if (sel.Count == 0) a.Checks("ct", "类别", have.Select(i => $"{Cats[i].N}：{cnt[i].Count} 个").ToList(), false, 7); a.Text("tpl", "编码规则", "{楼层}-{类别}-{序号:4}", true, "可用：{楼层} {类别} {类型} {系统} {房间} {年份} {序号} {序号:4}").Combo("p", "编码写进参数", new[] { Mk }.Concat(tp).ToList(), Mk).Bool("keep", "已经有编码的不动", true).Bool("wr", "写回模型", true).Choice("fmt", "导出", new[] { "资产台账", "资产台账 + COBie 各页", "不导出" }, 1); if (!a.Show()) return;
        var es = (sel.Count > 0 ? sel.Cast<FamilyInstance>() : a.L("ct").SelectMany(i => cnt[have[i]])).ToList(); if (es.Count == 0) throw new KitException("没有勾类别。"); var lvs = c.Levels(); var phase = d.Phases.Cast<Phase>().LastOrDefault(); Parameter? Pr(Element e) => a.S("p") == Mk ? e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) : e.LookupParameter(a.S("p"));
        var it = es.Select(f => { var p = f.Location is LocationPoint l ? l.Point : f.get_BoundingBox(null) is { } b ? (b.Min + b.Max) / 2 : XYZ.Zero; Room? rm = null; try { rm = phase != null ? f.get_Room(phase) : f.Room; } catch (Autodesk.Revit.Exceptions.ApplicationException) { } rm ??= d.GetRoomAtPoint(p + XYZ.BasisZ * 0.5); return (E: f, P: p, Lv: d.GetElement(f.LevelId) as Level ?? c.LevelBelow(p.Z), Rm: rm, Cat: Cats.First(x => f.Is(x.C)).N, Ty: d.GetElement(f.GetTypeId()), Sys: T(f, BuiltInParameter.RBS_SYSTEM_NAME_PARAM)); }).OrderBy(x => x.Lv.ProjectElevation).ThenBy(x => x.Cat, StringComparer.Ordinal).ThenBy(x => Math.Round(-x.P.Y / 10)).ThenBy(x => x.P.X).ToList();
        var code = AssetMath.Run(a.S("tpl"), it.Select(x => (Func<string, string>)(k => k switch { "楼层" => x.Lv.Name, "类别" => x.Cat, "类型" => x.Ty?.Name ?? "", "系统" => x.Sys.Length > 0 ? x.Sys : "无系统", "房间" => x.Rm?.Number ?? "无房间", "年份" => DateTime.Now.Year.ToString(), _ => throw new KitException($"编码规则里的 {{{k}}} 不认识。") })).ToList(), it.Select(x => a.B("keep") ? K.Text(Pr(x.E)).Trim() : "").ToList(), 4);
        var hd = new[] { "资产编码", "名称", "类别", "型号", "制造商", "系统", "楼层", "房间编号", "房间名称", "安装日期", "保修到期", "负责人", "Revit ID", "UniqueId" }; var rows = it.Select((x, i) => new object[] { code[i], x.E.Symbol.FamilyName, x.Cat, T(x.Ty, BuiltInParameter.ALL_MODEL_MODEL) is { Length: > 0 } m ? m : x.Ty?.Name ?? "", T(x.Ty, BuiltInParameter.ALL_MODEL_MANUFACTURER), x.Sys, x.Lv.Name, x.Rm?.Number ?? "", RName(x.Rm), "", "", "", x.E.Id.V(), x.E.UniqueId }).ToList(); int same = code.Count - code.Distinct().Count(); var pick = Sheet.Pick(Title, $"{it.Count} 个资产。取消勾选的不写、不导出。" + (same > 0 ? $"\n有 {same} 个编码和别的重复（原来就有的）。" : ""), hd, rows, a.B("wr") ? "写回并导出" : "导出"); if (pick is null || pick.Count == 0) return;
        (int Ok, List<string> Fail) r = (0, new List<string>()); if (a.B("wr")) c.Tx(Title, () => r = c.Each(pick, i => K.Label(it[i].E), i => { var p = Pr(it[i].E); if (K.Text(p) == code[i]) return; if (p is not { IsReadOnly: false } || !p.Set(code[i])) throw new KitException("参数写不进去"); }));
        if (a.I("fmt") < 2 && c.SaveFile("Excel|*.xlsx", "设备资产台账.xlsx") is { } fn)
        {
            var use = pick.Select(i => (I: i, X: it[i])).ToList(); var sh = new List<(string, string[], IEnumerable<object[]>)> { ("资产台账", hd, pick.Select(i => rows[i])) }; if (a.I("fmt") == 1)
            {
                string by = "n/a", on = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"), app = "Autodesk Revit"; object[] B(params object[] v) => v; var info = d.ProjectInformation; string TN(FamilyInstance f) => K.TypeName(f); string Sp(Room? x) => x is null ? "n/a" : x.Number;
                sh.Add(("Facility", new[] { "Name", "CreatedBy", "CreatedOn", "Category", "ProjectName", "SiteName", "LinearUnits", "AreaUnits", "VolumeUnits", "CurrencyUnit", "AreaMeasurement", "ExternalSystem" }, new[] { B(string.IsNullOrWhiteSpace(info.BuildingName) ? info.Name : info.BuildingName, by, on, "n/a", info.Name, "n/a", "millimeters", "squaremeters", "cubicmeters", "CNY", "Revit", app) }));
                sh.Add(("Floor", new[] { "Name", "CreatedBy", "CreatedOn", "Category", "ExtSystem", "ExtObject", "ExtIdentifier", "Description", "Elevation", "Height" }, lvs.Select((l, i) => B(l.Name, by, on, "Floor", app, "IfcBuildingStorey", l.UniqueId, l.Name, Math.Round(l.Elevation * K.Mm), i + 1 < lvs.Count ? Math.Round((lvs[i + 1].Elevation - l.Elevation) * K.Mm) : (object)"n/a"))));
                sh.Add(("Space", new[] { "Name", "CreatedBy", "CreatedOn", "Category", "FloorName", "Description", "ExtSystem", "ExtObject", "ExtIdentifier", "RoomTag", "UsableHeight", "GrossArea", "NetArea" }, c.Cat(BuiltInCategory.OST_Rooms).OfType<Room>().Where(x => x.Area > 0).Select(x => B(x.Number, by, on, "n/a", x.Level?.Name ?? "n/a", RName(x), app, "IfcSpace", x.UniqueId, x.Number, Math.Round(x.UnboundedHeight * K.Mm), "n/a", Math.Round(x.Area * U.M2, 2)))));
                sh.Add(("Type", new[] { "Name", "CreatedBy", "CreatedOn", "Category", "Description", "AssetType", "Manufacturer", "ModelNumber", "ExtSystem", "ExtObject", "ExtIdentifier" }, use.GroupBy(x => TN(x.X.E)).Select(g => B(g.Key, by, on, "n/a", T(g.First().X.Ty, BuiltInParameter.ALL_MODEL_DESCRIPTION) is { Length: > 0 } s ? s : g.Key, "Fixed", T(g.First().X.Ty, BuiltInParameter.ALL_MODEL_MANUFACTURER) is { Length: > 0 } s2 ? s2 : "n/a", T(g.First().X.Ty, BuiltInParameter.ALL_MODEL_MODEL) is { Length: > 0 } s3 ? s3 : "n/a", app, "IfcTypeObject", g.First().X.Ty?.UniqueId ?? "n/a"))));
                sh.Add(("Component", new[] { "Name", "CreatedBy", "CreatedOn", "TypeName", "Space", "Description", "ExtSystem", "ExtObject", "ExtIdentifier", "SerialNumber", "InstallationDate", "WarrantyStartDate", "TagNumber", "BarCode", "AssetIdentifier" }, use.Select(x => B(code[x.I], by, on, TN(x.X.E), Sp(x.X.Rm), x.X.E.Symbol.FamilyName, app, "IfcElement", x.X.E.UniqueId, "n/a", "n/a", "n/a", code[x.I], "n/a", code[x.I]))));
                sh.Add(("System", new[] { "Name", "CreatedBy", "CreatedOn", "Category", "ComponentNames", "ExtSystem", "ExtObject", "ExtIdentifier", "Description" }, use.Where(x => x.X.Sys.Length > 0).SelectMany(x => x.X.Sys.Split(',').Select(s => B(s.Trim(), by, on, "n/a", code[x.I], app, "IfcSystem", "n/a", s.Trim())))));
            }
            Xlsx.Write(fn, sh.ToArray());
        }
        c.Done($"{pick.Count} 个资产处理好了" + (a.B("wr") ? $"，编码写进了 {r.Ok} 个构件的「{a.S("p")}」" : "") + "。" + (a.I("fmt") == 1 ? "\nCOBie 页按 COBie 2.4 的列名写，创建人、分类编码、序列号这些模型里没有的填了 n/a，交付前要补。" : ""), r.Fail);
    }
    private static string RName(Room? r) => r?.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "";
}
