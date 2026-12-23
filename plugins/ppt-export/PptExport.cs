using System.IO;
using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.PptExport;

namespace KaifaTools.Commands;

/// <summary>勾选视图、图纸，导出成一份 PowerPoint。</summary>
public class PptExportCommand : KitCommand
{
    protected override string Title => "视图导出 PPT";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var sel = new HashSet<long>(c.Selected(e => e is View).Select(e => e.Id.V())); var vs = c.All<View>().Where(v => !v.IsTemplate && v.CanBePrinted && v is not ViewSchedule).OrderBy(v => v is ViewSheet ? 0 : 1).ThenBy(v => v.ViewType.ToString()).ThenBy(v => v is ViewSheet s ? s.SheetNumber : v.Name, StringComparer.CurrentCulture).ToList(); if (vs.Count == 0) throw new KitException("没有能导出的视图。"); static string N(View v) => v is ViewSheet s ? $"{s.SheetNumber} {s.Name}" : v.Name;
        var pick = Sheet.Pick(Title, "勾选要放进 PPT 的视图和图纸，按列表顺序排页。在项目浏览器里先选中，这里就会自动勾上。", new[] { "名称", "种类", "比例" }, vs.Select(v => new object[] { N(v), v is ViewSheet ? "图纸" : v.ViewType switch { ViewType.ThreeD => "三维", ViewType.FloorPlan => "平面", ViewType.CeilingPlan => "天花", ViewType.Elevation => "立面", ViewType.Section => "剖面", ViewType.DraftingView => "绘图", ViewType.Legend => "图例", _ => v.ViewType.ToString() }, v.Scale > 0 ? "1:" + v.Scale : "" }).ToList(), "下一步", i => sel.Count > 0 ? sel.Contains(vs[i].Id.V()) : vs[i].Id == c.View.Id); if (pick is null || pick.Count == 0) return; if (pick.Count > 200) throw new KitException("一次最多 200 张。");
        var a = new Ask(Title, $"{pick.Count} 张图。", "ppt-export").Text("cv", "封面标题（留空不要封面）", d.ProjectInformation.Name is { Length: > 0 } s ? s : d.Title).Text("sub", "封面副标题", DateTime.Today.ToString("yyyy-MM-dd")).Choice("per", "每页放", new[] { "1 张", "2 张", "4 张" }).Choice("bg", "背景", new[] { "白色", "深色" }).Num("px", "图片宽 像素", 2400, 600, 8000).Bool("info", "图下面写比例和标高", true); if (!a.Show()) return; var fn = c.SaveFile("PowerPoint|*.pptx", d.Title + ".pptx"); if (fn is null) return;
        string dir = Path.Combine(Path.GetTempPath(), "thl-ppt-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); var bad = new List<string>(); var ps = new List<PptOut.Page>(); try
        {
            foreach (int i in pick) { var v = vs[i]; try { string f = Shot.Png(d, v.Id, Path.Combine(dir, i + ".png"), (int)a.N("px")); var (w, h) = PptOut.Size(f); ps.Add(new PptOut.Page { Title = N(v), File = f, W = w, H = h, Text = a.B("info") ? string.Join("    ", new[] { v is not ViewSheet && v.Scale > 1 ? "比例 1:" + v.Scale : "", v.GenLevel is { } l ? "标高 " + l.Name : "" }.Where(x => x.Length > 0)) : "" }); } catch (Exception ex) when (ex is KitException or IOException or Autodesk.Revit.Exceptions.ApplicationException) { bad.Add(N(v) + "：" + ex.Message); } }
            if (ps.Count == 0) throw new KitException("一张图也没导出来。\n" + string.Join("\n", bad.Take(5))); PptOut.Write(fn, a.S("cv").Trim(), a.S("sub"), ps, new[] { 1, 2, 4 }[a.I("per")], a.I("bg") == 1);
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } } c.Done($"{ps.Count} 张图导出成 PPT：\n{fn}\n图是图片，标题和说明可以在 PowerPoint 里改。", bad);
    }
}
