using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;
using KaifaTools.TextCheck;

namespace KaifaTools.Commands;

/// <summary>检查图面文字里的错别字、单位写法、标点和术语，勾选后一次改好。</summary>
public class TextCheckCommand : KitCommand
{
    protected override string Title => "图面文字检查";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var a = new Ask(Title, "自带的错别字只收工程图里常见、基本不会误伤的。自己的术语写在下面，会记住。", "text-check").Checks("w", "查哪些", new[] { "文字注释", "图纸名称", "视图名称和图上标题", "房间名称", "标注上手写的替换文字", "明细表列标题" }, true, 6).Checks("o", "查什么", new[] { "错别字", "单位写法（m2 → m²、KN → kN）", "标点", "重复字、多余空格、全角数字" }, true, 4).Memo("m", "自己的术语表：错的=对的，一行一个", "砼=混凝土\n地下室一层=地下一层", 6).Bool("v", "只查当前视图里的文字注释和标注", false); if (!a.Show()) return; var w = new HashSet<int>(a.L("w")); var o = new HashSet<int>(a.L("o")); var mine = a.Lines("m").Select(l => { int i = l.IndexOf('='); return i > 0 ? (l.Substring(0, i).Trim(), l.Substring(i + 1).Trim()) : throw new KitException($"术语表这行要写成 错的=对的：{l}"); }).ToList();
        var jobs = new List<(Element E, string Where, string Old, string New, string Why, Action<string>? Set)>(); void Try(Element e, string where, string? s, Action<string>? set) { if (string.IsNullOrWhiteSpace(s)) return; var (t, why) = WordMath.Check(s!, o, mine); if (why.Count > 0) jobs.Add((e, where, s!, t, string.Join("；", why), t == s ? null : set)); } IEnumerable<T> In<T>() where T : Element => (a.B("v") ? new FilteredElementCollector(d, c.View.Id) : new FilteredElementCollector(d)).OfClass(typeof(T)).Cast<T>(); string Vn(Element e) => d.GetElement(e.OwnerViewId)?.Name ?? "";
        if (w.Contains(0)) foreach (var t in In<TextNote>()) { var n = t; Try(n, "文字：" + Vn(n), n.Text.Replace('\r', '\n').TrimEnd('\n'), s => n.Text = s.Replace('\n', '\r')); }
        if (w.Contains(1)) foreach (var s in c.All<ViewSheet>()) { var n = s; Try(n, "图纸 " + n.SheetNumber, n.Name, x => n.Name = x); } if (w.Contains(2)) foreach (var v in c.All<View>().Where(v => !v.IsTemplate && v is not ViewSheet)) { var n = v; Try(n, "视图名称", n.Name, x => n.Name = x); var p = n.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION); if (p is { IsReadOnly: false }) Try(n, "图上标题：" + n.Name, p.AsString(), x => p.Set(x)); }
        if (w.Contains(3)) foreach (var r in c.Cat(BuiltInCategory.OST_Rooms).OfType<Room>()) { var p = r.get_Parameter(BuiltInParameter.ROOM_NAME); Try(r, "房间 " + r.Number, p?.AsString(), x => p!.Set(x)); }
        if (w.Contains(4)) foreach (var q in In<Dimension>().Where(q => q.ViewSpecific)) { var n = q; if (n.NumberOfSegments <= 1) { Try(n, "标注替换文字：" + Vn(n), n.ValueOverride, x => n.ValueOverride = x); } else foreach (DimensionSegment g in n.Segments) { var k = g; Try(n, "标注替换文字：" + Vn(n), k.ValueOverride, x => k.ValueOverride = x); } }
        if (w.Contains(5)) foreach (var s in c.All<ViewSchedule>().Where(s => !s.IsTitleblockRevisionSchedule && !s.IsTemplate)) { var f = s.Definition; for (int i = 0; i < f.GetFieldCount(); i++) { var k = f.GetField(i); Try(s, "明细表列：" + s.Name, k.ColumnHeading, x => k.ColumnHeading = x); } }
        if (jobs.Count == 0) { c.Say("没有查到问题。"); return; } string One(string s) => s.Replace("\n", " ⏎ "); var pick = Sheet.Pick(Title, $"查到 {jobs.Count} 处。请逐条看，勾上的才改；写着「请手工改」的不会自动改。只改文字，一条注释里原来有加粗、上标的，改完格式会丢。", new[] { "位置", "原文", "改成", "问题" }, jobs.Select(j => new object[] { j.Where, One(j.Old), j.Set is null ? "" : One(j.New), j.Why }).ToList(), "改这些", i => jobs[i].Set != null); if (pick is null) return;
        (int Ok, List<string> Fail) r2 = (0, new List<string>()); c.Tx(Title, () => r2 = c.Each(pick.Where(i => jobs[i].Set != null), i => jobs[i].Where, i => jobs[i].Set!(jobs[i].New))); c.Done($"改好了 {r2.Ok} 处。", r2.Fail);
    }
}
