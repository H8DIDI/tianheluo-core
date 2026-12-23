// 天河落 · PDF 合并拆分盖章（pdf-kit）
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Thl.Acad.PdfKit
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "pdf-kit"; protected override string Name => "PDF 合并拆分盖章"; protected override string Note => "原来的 PDF 不会被改，结果都存成新文件。";
        const string Pdf = "PDF|*.pdf";
#if !NETFRAMEWORK
        static Plugin() { System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance); }      // PDFsharp 要用 1252 编码
#endif
        string Dst(Vals v, string near, string name) { var d = v.S("d"); if (d.Trim() == "") d = Path.GetDirectoryName(Path.GetFullPath(near)); Directory.CreateDirectory(d); return Files.Free(Path.Combine(d, Files.Safe(name) + ".pdf")); }
        string Done(string s, string file) { if (!Quiet) Files.Reveal(file); return s + "\n" + file; }
        static string[] In(Vals v) => v.Lines("f").Select(x => x.Trim('"')).ToArray();
        static double[] Rgb(int i) => new[] { new[] { .5, .5, .5 }, new[] { .8, .1, .1 }, new[] { 0.0, 0, 0 }, new[] { .1, .25, .7 } }[i]; static readonly string[] Colors = { "灰", "红", "黑", "蓝" }, Spots = { "左下", "下中", "右下", "左中", "正中", "右中", "左上", "上中", "右上", "斜着铺满" };

        string Each(Vals v, string tail, Func<string, string, int> f) { var fs = In(v); int n = 0; string last = null; var bad = new List<string>(); foreach (var x in fs) try { var o = Dst(v, x, Path.GetFileNameWithoutExtension(x) + tail); n += f(x, o); last = o; } catch (ToolMsg e) { bad.Add(e.Message); } var s = $"处理了 {fs.Length - bad.Count} 个文件，{n} 页。" + (bad.Count > 0 ? "\n没做成的：\n" + string.Join("\n", bad) : ""); return last == null ? s : Done(s, last); }

        protected override void Define()
        {
            const string DH = "空着就放在原文件旁边";
            Add("merge", "合并", "按下面的先后合成一个 PDF，每个文件加一条书签。行可以剪切、粘贴来调先后。", v => { var fs = In(v); if (v.B("s")) fs = fs.OrderBy(x => Path.GetFileName(x), Comparer<string>.Create(Natural)).ToArray(); var o = Dst(v, fs[0], v.S("n")); int n = PdfRules.Merge(fs, o, v.B("m")); return Done($"{fs.Length} 个文件合成一个，共 {n} 页。", o); }).Files("f", "PDF 文件", Pdf).Bool("s", "先按文件名排好（1、2、10）", false).Bool("m", "每个文件加书签", true).Text("n", "新文件名", "合并图纸").Folder("d", "放哪个文件夹", DH);
            Add("split", "拆开", "每几页存成一个文件，可以按图名列表起名。", v => { var x = v.S("f"); var dir = v.S("d").Trim() == "" ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(x)), Path.GetFileNameWithoutExtension(x) + "-拆开") : v.S("d"); var r = PdfRules.Split(x, v.I("n"), v.S("t").Replace("\r", "").Split('\n'), dir); return Done($"拆成了 {r.Count} 个文件。", r[0]); }).Open("f", "PDF 文件", Pdf).Num("n", "每几页一个", 1, 1, 100000).Memo("t", "文件名，一行一个，按先后", "", 6, "空着就用「原名-页码」").Folder("d", "放哪个文件夹", DH);
            Add("pages", "挑页、调序、旋转", "写要留的页和先后，存成新文件。", v => { var x = v.S("f"); int n; using (var d = PdfRules.Open(x)) n = d.PageCount; var ps = PdfRules.Pages(v.S("p"), n); if (v.I("m") == 1) ps = Enumerable.Range(1, n).Except(ps).ToList(); var o = Dst(v, x, Path.GetFileNameWithoutExtension(x) + "-挑页"); PdfRules.Take(x, ps, o, v.I("r") * 90); return Done($"原来 {n} 页，新文件 {ps.Count} 页。", o); }).Open("f", "PDF 文件", Pdf).Text("p", "页码", "", "1-3,8,12- 这样写；空着是全部").Choice("m", "这些页", new[] { "留下，按写的先后", "去掉" }).Choice("r", "再转", new[] { "不转", "顺时针 90°", "180°", "逆时针 90°" }).Folder("d", "放哪个文件夹", DH);
            Add("num", "加页码", "每页写上第几页、共几页，也可以写图纸编号。中文写成轮廓，不会缺字。", v => Each(v, "-页码", (x, o) => PdfRules.Stamp(x, o, (i, n) => i < v.I("from") ? null : Glyphs.Make(v.S("t").Replace("{页}", (i - v.I("from") + v.I("st")).ToString()).Replace("{总}", (n - v.I("from") + v.I("st")).ToString()), false), v.N("h"), v.I("at"), v.N("x"), v.N("y"), 0, 1, Rgb(v.I("c"))))).Files("f", "PDF 文件", Pdf, 4).Text("t", "写什么", "第 {页} 页 共 {总} 页").Num("from", "从第几页开始写", 1, 1).Num("st", "起始页码", 1, 0).Choice("at", "位置", Spots.Take(9).ToArray(), 1).Num("h", "字高 mm", 4, 0.5, 200).Num("x", "离左右边 mm", 10, 0).Num("y", "离上下边 mm", 8, 0).Choice("c", "颜色", Colors, 2).Folder("d", "放哪个文件夹", DH);
            Add("mark", "加水印", "给每页盖上「仅供参考」「报审版」这类字，可以斜着铺满。字盖在图上面，半透明。", v => Each(v, "-水印", (x, o) => { var g = Glyphs.Make(v.S("t"), true); return PdfRules.Stamp(x, o, (i, n) => g, v.N("h"), v.I("at"), v.N("x"), v.N("y"), v.N("r"), v.N("a") / 100, Rgb(v.I("c")), v.S("p").Trim() == "" ? null : PdfRules.Pages(v.S("p"), 100000)); })).Files("f", "PDF 文件", Pdf, 4).Text("t", "写什么", "仅供参考").Choice("at", "位置", Spots, 9).Num("h", "字高 mm", 18, 0.5, 1000).Num("r", "转多少度", 30, -180, 180).Num("a", "浓度 %", 20, 1, 100).Choice("c", "颜色", Colors).Num("x", "左右间隔或边距 mm", 40, 0).Num("y", "上下间隔或边距 mm", 40, 0).Text("p", "只盖哪些页", "", "空着是全部").Folder("d", "放哪个文件夹", DH);
            Add("count", "数张数和图幅", "送打印店前看看：每个 PDF 几页，A0、A1 各多少张，折合多少张 A1。", v =>
            {
                var rows = new List<string[]> { new[] { "文件", "页", "图幅", "张数", "折合 A1" } }; var all = new Dictionary<string, (int N, double A)>(); foreach (var x in In(v)) using (var d = PdfRules.Open(x)) { var g = d.Pages.Cast<PdfSharp.Pdf.PdfPage>().Select(PdfRules.Size).GroupBy(s => PdfRules.Paper(s.W, s.H)).OrderBy(q => q.Key); bool first = true; foreach (var q in g) { double a = q.Sum(s => s.W * s.H) / (594 * 841); rows.Add(new[] { first ? Path.GetFileName(x) : "", first ? d.PageCount.ToString() : "", q.Key, q.Count().ToString(), a.ToString("0.##", Args.IC) }); first = false; all.TryGetValue(q.Key, out var o); all[q.Key] = (o.N + q.Count(), o.A + a); } }
                foreach (var q in all.OrderBy(q => q.Key)) rows.Add(new[] { "合计", "", q.Key, q.Value.N.ToString(), q.Value.A.ToString("0.##", Args.IC) }); return string.Join("\n", all.OrderBy(q => q.Key).Select(q => $"{q.Key}：{q.Value.N} 张")) + "\n" + Table(v, "PDF 张数", rows);
            }).Files("f", "PDF 文件", Pdf).Out();
        }
        static int Natural(string a, string b) { var p = System.Text.RegularExpressions.Regex.Matches(a, @"\d+|\D+"); var q = System.Text.RegularExpressions.Regex.Matches(b, @"\d+|\D+"); for (int i = 0; i < Math.Min(p.Count, q.Count); i++) { int c = double.TryParse(p[i].Value, out var x) && double.TryParse(q[i].Value, out var y) ? x.CompareTo(y) : string.Compare(p[i].Value, q[i].Value, StringComparison.CurrentCultureIgnoreCase); if (c != 0) return c; } return p.Count.CompareTo(q.Count); }
    }
}
