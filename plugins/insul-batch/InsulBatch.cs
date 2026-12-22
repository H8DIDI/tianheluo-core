using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.InsulBatch;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>按「系统 + 管径 → 厚度」规则给水管、风管和管件批量加保温，已有的改厚度，也能批量删。</summary>
public class InsulBatchCommand : KitCommand
{
    protected override string Title => "保温批量添加";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "没有选中管线时处理整个项目。", "水管保温（含管件、附件）", "风管保温（含管件、附件）", "删除保温"); if (m < 0) return; bool P(Element e) => e.Is(BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_FlexPipeCurves); bool D(Element e) => e.Is(BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_FlexDuctCurves); bool Ok(Element e) => m == 0 ? P(e) : m == 1 ? D(e) : P(e) || D(e); var es = c.Selected(Ok); bool all = es.Count == 0; if (all) es = new FilteredElementCollector(d).WhereElementIsNotElementType().Where(Ok).ToList(); if (es.Count == 0) throw new KitException("没有找到管线。");
        List<ElementId> Ins(Element e) => InsulationLiningBase.GetInsulationIds(d, e.Id).ToList();
        if (m == 2) { var g = es.Where(e => Ins(e).Count > 0).GroupBy(Mep.SystemType).OrderBy(x => x.Key).ToList(); if (g.Count == 0) throw new KitException("这些管线都没有保温。"); var b = new Ask(Title, all ? "整个项目里有保温的系统，勾选要删的。" : "选中的管线里有保温的系统，勾选要删的。", "insul-batch-del").Checks("s", "系统类型（构件数）", g.Select(x => $"{(x.Key == "" ? "（没有系统）" : x.Key)}（{x.Count()}）").ToList(), !all, 12); if (!b.Show()) return; var del = b.L("s").SelectMany(i => g[i]).SelectMany(Ins).Distinct().ToList(); if (del.Count == 0) return; c.Tx(Title, () => d.Delete(del)); c.Done($"删了 {del.Count} 段保温。"); return; }
        var ts = m == 0 ? c.Types<PipeInsulationType>().Cast<ElementType>().ToList() : c.Types<DuctInsulationType>().Cast<ElementType>().ToList(); if (ts.Count == 0) throw new KitException("项目里没有保温层类型。"); var sys = es.Select(Mep.SystemType).Where(x => x != "").Distinct().OrderBy(x => x).ToList();
        var a = new Ask(Title, $"{(all ? "整个项目" : "选中的")} {es.Count} 个构件。规则每行一条：系统关键字, 最大管径 mm, 保温厚度 mm。从上往下第一条对得上的生效，* 表示不限。厚度以设计说明为准。\n项目里的系统：{string.Join("、", sys.Take(12))}", "insul-batch" + m).Choice("t", "保温层类型", ts.Select(t => t.Name).ToList()).Memo("r", "规则", m == 0 ? "冷水, 50, 30\n冷水, 150, 40\n冷水, *, 50\n热水, 50, 40\n热水, *, 50" : "送风, *, 30\n回风, *, 30", 8).Choice("have", "已经有保温的", new[] { "改成规则里的厚度和类型", "不动" }); if (!a.Show()) return; var rules = InsulRules.Parse(a.Lines("r")); if (rules.Count == 0) throw new KitException("还没有写规则。"); double Dim(Element e) => e switch { Pipe p => p.Diameter * K.Mm, _ => Mep.Ends(e).Where(k => k.Domain is Domain.DomainPiping or Domain.DomainHvac).Select(k => k.Shape == ConnectorProfileType.Round ? k.Radius * 2 : Math.Max(k.Width, k.Height)).DefaultIfEmpty(0).Max() * K.Mm };
        var plan = es.Select(e => (E: e, S: Mep.SystemType(e), R: InsulRules.Find(rules, Mep.SystemType(e), Dim(e)))).Where(x => x.R != null).ToList(); if (plan.Count == 0) throw new KitException("没有一根管线对得上规则，请看一下系统名称的关键字。"); var gr = plan.GroupBy(x => (x.S, x.R!.Thick)).OrderBy(x => x.Key.S).ThenBy(x => x.Key.Thick).ToList(); var keep = Sheet.Pick(Title, $"对上规则的 {plan.Count} 个，没对上的 {es.Count - plan.Count} 个不动。", new[] { "系统类型", "厚度 mm", "构件数" }, gr.Select(g => new object[] { g.Key.S, g.Key.Thick, g.Count() }).ToList(), "添加保温"); if (keep is null || keep.Count == 0) return; int add = 0, mod = 0, same = 0; (int Ok, List<string> Fail) r = (0, new List<string>()); var tid = ts[a.I("t")].Id;
        c.Tx(Title, () => r = c.Each(keep.SelectMany(i => gr[i]), x => K.Label(x.E), x =>
        {
            double th = K.Ft(x.R!.Thick); var old = Ins(x.E); if (old.Count > 0) { if (a.I("have") == 1) { same++; return; } var o = (InsulationLiningBase)d.GetElement(old[0]); if (Math.Abs(o.Thickness - th) < 1e-6 && o.GetTypeId() == tid) { same++; return; } if (o.GetTypeId() != tid) o.ChangeTypeId(tid); o.Thickness = th; mod++; return; } if (m == 0) PipeInsulation.Create(d, x.E.Id, tid, th); else DuctInsulation.Create(d, x.E.Id, tid, th); add++;
        })); c.Done($"新加 {add} 个，改厚度 {mod} 个，不用改 {same} 个。", r.Fail);
    }
}
