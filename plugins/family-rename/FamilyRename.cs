using System.IO;
using Autodesk.Revit.DB;
using KaifaTools.FamilyRename;
using KaifaTools.Kit;
using Book = THL.Plugins.ScheduleExcel.Xlsx;

namespace KaifaTools.Commands;

/// <summary>族与类型批量改名：在窗口里直接写、按规则或读 Excel，先看结果再改，一步撤销。</summary>
public class FamilyRenameCommand : KitCommand
{
    protected override string Title => "族与类型批量改名";

    internal override void Run(Ctx c)
    {
        if (c.Doc.IsFamilyDocument) throw new KitException("请在项目文件里用，族编辑器里改不了已载入族的名字。");
        List<Item>? own = null, sys = null; var book = new RenameBoard.Book();
        List<Item> Read(KitBoard b)
        {
            own ??= Loaded(c); if (b.B("sys")) sys ??= System(c); var on = new HashSet<string>(b.L("cats").Select(i => _cats[i]));
            return own.Concat(b.B("sys") ? sys! : new List<Item>()).Where(i => on.Contains(i.Cat)).ToList();
        }
        own = Loaded(c); sys = System(c); _cats = own.Concat(sys).Select(i => i.Cat).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList(); if (_cats.Count == 0) throw new KitException("项目里没有能改名的族。");
        using var b = RenameBoard.Make(Title, _cats, book, Read);
        b.Button("读 Excel…", _ =>
        {
            using var d = new global::System.Windows.Forms.OpenFileDialog { Title = "选填好的 Excel", Filter = "Excel 工作簿 (*.xlsx)|*.xlsx" }; if (d.ShowDialog(Owner.Me) != global::System.Windows.Forms.DialogResult.OK) return null;
            Dictionary<long, string>? map; try { map = RenameMath.FromSheets(Book.Read(d.FileName).Select(s => s.Rows)); } catch (Exception ex) when (ex is IOException or InvalidDataException or global::System.Xml.XmlException) { throw new KitException("读不了这个 Excel：" + ex.Message); }
            if (map == null) throw new KitException("这个 Excel 里没有「编号」和「改成」两列。请用本窗口导出的表格来填。"); foreach (var x in map) book.Hand[x.Key] = x.Value; return $"读到 {map.Count} 个新名字，已经填进「改成」那一列。";
        });
        b.Main("没有要改的", rows => { string s = Rename(c, rows.Select(r => (Item)r.Tag!).Where(i => i.Diff).ToList(), own!.Concat(sys!).ToList()); own = Loaded(c); sys = System(c); foreach (var i in rows) book.Hand.Remove(((Item)i.Tag!).Id); return s; }, rows => { int n = rows.Count(r => ((Item)r.Tag!).Diff); return n > 0 ? $"改 {n} 个名字" : "没有要改的"; });
        b.Show(Owner.Me);
    }
    private List<string> _cats = new();

    private static List<Item> Loaded(Ctx c)
    {
        var l = new List<Item>();
        foreach (var f in c.All<Family>().Where(f => !f.IsInPlace && f.IsEditable))
        {
            string cat = f.FamilyCategory?.Name ?? "其他", name = f.Name; long id = f.Id.V(); l.Add(new Item { Id = id, Fam = true, Cat = cat, Family = name, Old = name, Scope = "族|" + cat });
            foreach (var s in f.GetFamilySymbolIds()) if (c.Doc.GetElement(s) is { } e) l.Add(new Item { Id = s.V(), Cat = cat, Family = name, Old = e.Name, Scope = "类型|" + id });
        }
        return Sort(l);
    }

    private static List<Item> System(Ctx c) => Sort(new FilteredElementCollector(c.Doc).WhereElementIsElementType().Where(e => e is ElementType and not FamilySymbol && e.Category is { CategoryType: CategoryType.Model } && e.Name.Length > 0).Cast<ElementType>()
        .Select(t => new Item { Id = t.Id.V(), Cat = t.Category.Name, Family = t.FamilyName, Old = t.Name, Scope = "系统|" + t.GetType().Name + "|" + t.FamilyName }).ToList());

    private static List<Item> Sort(List<Item> l) => l.OrderBy(i => i.Cat, StringComparer.CurrentCulture).ThenBy(i => i.Family, StringComparer.CurrentCulture).ThenBy(i => !i.Fam).ThenBy(i => i.Old, StringComparer.CurrentCulture).ToList();

    private static string Rename(Ctx c, List<Item> pick, List<Item> all)
    {
        if (pick.Count == 0) throw new KitException("勾的这些名字都没有变化。");
        // 只改勾了的：没勾的按原名参与查重，也包括没列出来的类别
        var on = new HashSet<long>(pick.Select(i => i.Id)); foreach (var i in all) if (!on.Contains(i.Id)) i.New = i.Old; RenameMath.Check(all);
        var bad = new Dictionary<long, string>(); foreach (var i in all.Where(i => i.Bad.Length > 0)) bad[i.Id] = i.Bad; int ok = 0; var borrowed = new HashSet<long>();
        c.Tx("族与类型批量改名", () =>
        {
            foreach (var (i, name) in RenameMath.Steps(all))
            {
                if (bad.ContainsKey(i.Id)) continue; var e = c.Doc.GetElement(EidCompat.MakeEid(i.Id));
                try { e.Name = name; if (name == i.New) { ok++; borrowed.Remove(i.Id); } else borrowed.Add(i.Id); } catch (Autodesk.Revit.Exceptions.ApplicationException ex) { bad[i.Id] = ex.Message.Split('\n')[0]; }
            }
            // 借了临时名又没改成的，改回原名
            foreach (long id in borrowed.ToList()) try { c.Doc.GetElement(EidCompat.MakeEid(id)).Name = all.First(i => i.Id == id).Old; } catch (Autodesk.Revit.Exceptions.ApplicationException) { bad[id] += "，现在是临时名"; }
        });
        var old = all.ToDictionary(i => i.Id, i => i.Old); return $"改了 {ok} 个名字" + (ok > 0 ? "，可以 Ctrl+Z 撤销。" : "。") + (bad.Count > 0 ? $"{bad.Count} 个没改成：" + string.Join("；", bad.Take(3).Select(x => old[x.Key] + "：" + x.Value)) : "");
    }
}
