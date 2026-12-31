using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using KaifaTools.CircuitKit;
using KaifaTools.ClashAny;
using KaifaTools.ConcFace;
using KaifaTools.ElecCalc;
using KaifaTools.FamilyRename;
using KaifaTools.Kit;
using KaifaTools.PitEarth;
using THL.Plugins.ScheduleExcel;

namespace KaifaTools { internal static class DpiFit { public static void Apply(Form f) { } public static float Scale(Control c) => 1f; } }
namespace KaifaTools.Kit
{
    internal sealed class KitException : Exception { public KitException(string m) : base(m) { } }
    internal sealed class Owner : IWin32Window { public static readonly Owner Me = new Owner(); public IntPtr Handle => IntPtr.Zero; }
    internal static class KitLog { public static readonly string File = ""; public static void Write(string t, Exception e) => Console.WriteLine(e); }
}

internal static class Program
{
    private static int _bad; private static string _out = "."; private static string _only = "";
    private static void Check(string n, bool ok, object? info = null) { if (!ok) _bad++; Console.WriteLine((ok ? "通过 " : "失败 ") + n + (ok ? "" : "  " + info)); }

    [STAThread]
    private static int Main(string[] a)
    {
        _out = a.Length > 0 ? a[0] : "."; _only = a.Length > 1 ? a[1] : ""; Directory.CreateDirectory(_out); Application.EnableVisualStyles();
        // 从默认参数测起。会删掉存着的参数，所以只在 CI 或 Linux 上跑，别在自己电脑上跑
        if (Environment.OSVersion.Platform != PlatformID.Unix && Environment.GetEnvironmentVariable("CI") == null) { Console.WriteLine("只在 CI 或 Linux 上跑。"); return 2; }
        string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools"); foreach (var id in new[] { "elec-calc", "conc-face", "pit-earth", "clash-any", "circuit-kit", "schedule-excel", "schedule-excel-in", "family-rename", "clash-test" }) { string p = Path.Combine(docs, id + ".txt"); if (File.Exists(p)) File.Delete(p); }

        if (Do("elec"))
        {
            var rnd = new Random(1); string[] ln = { "照明", "插座", "空调", "水泵", "风机" };
            var cs = Enumerable.Range(0, 3000).Select(i => new Circuit { Id = 1000 + i, Panel = "AL" + (i % 4 + 1), No = (i / 4 + 1).ToString(), Load = ln[i % 5], Va = 800 + rnd.Next(12000), Three = i % 5 > 2, Len = 10 + rnd.Next(60) }).ToList(); cs[3].Va = 900000; cs[3].Three = true; cs[7].Va = 0;
            var b = ElecBoard.Make("回路负荷与电缆选型", cs, new[] { "（不写）", "注释" }); int wrote = 0; b.Main("先勾选回路", r => { wrote = r.Count; return $"写回了 {r.Count} 个回路，可以 Ctrl+Z 撤销。"; }, r => $"写回 {r.Count} 个回路");
            using var f = Open(b, "elec"); Check("回路：读不到负荷的不列", b.Rows.Count == 2999, b.Rows.Count); var big = b.Rows.First(r => (long)r.Tag! == 1003); Check("回路：不够的标橙、不勾", big.Warn && !big.On, big.V[8]);
            string old = (string)b.Rows[0].V[7]!; Set(f, "3", "0.5"); Check("回路：改压降后重算", b.Rows.Any(r => (string)r.V[11]! == "电压降"), old); Set(f, "0.5", "abc"); Check("回路：填错有提示", b.Rows.Count == 0 && Text(f).Contains("要填数字")); Set(f, "abc", "3");
            Btn(f, "写回").PerformClick(); Wait(b, f); Check("回路：写回勾选的", wrote > 2900 && Text(f).Contains("写回了"), wrote); Shot(f, "elec-2");
        }
        if (Do("conc"))
        {
            int loads = 0; IEnumerable<string> Load(bool conc, List<Piece> into) { loads++; string[] c = { "结构柱", "结构框架", "楼板" }; for (int i = 0; i < 400; i++) { var p = new Piece { Id = i, Level = "F" + (i % 5 + 1), LevelNo = i % 5, Cat = c[i % 3], Type = new[] { "混凝土柱 500x500", "混凝土梁 300x600", "现浇板 120" }[i % 3] }; p.Faces.Add(new FaceArea { Kind = 2, Gross = 7.2, Net = 6 }); p.Faces.Add(new FaceArea { Kind = 1, Gross = 2, Net = 1.5 }); p.Faces.Add(new FaceArea { Kind = 0, Gross = 2, Net = 2 }); into.Add(p); yield return $"正在算第 {i} 个"; } }
            var b = ConcBoard.Make("模板与抹灰面积", "当前视图里的", Load, new[] { "注释" }); b.Pick("去图上框选", () => { }); b.Button("删除面板", _ => ""); b.Button("生成面板", _ => "", true); b.Main("面积写进参数", _ => "", r => $"面积写进 {r.Sum(x => ((List<long>)x.Tag!).Count)} 个构件");
            using var f = Open(b, "conc"); double All() => b.Rows.Sum(r => (double)r.V[4]!); Check("模板：侧面+底面", Math.Abs(All() - 3000) < 1e-6, All()); Pick(f, 3); Check("模板：加顶面", Math.Abs(All() - 3800) < 1e-6, All()); Pick(f, 2); Check("模板：只算侧面、没有重算几何", Math.Abs(All() - 2400) < 1e-6 && loads == 1, (All(), loads));
        }
        if (Do("pit"))
        {
            var src = Enumerable.Range(0, 6).Select(i => new Dug { Name = $"承台 CT{i + 1}（{5000 + i}）", Ids = { 5000 + i }, Hull = new List<P2> { new P2(i * 30, 0), new P2(i * 30 + 10, 0), new P2(i * 30 + 10, 10), new P2(i * 30, 10) }, Bottom = -8, Below = _ => 300 }).ToList(); var pits = new List<Pit>();
            var b = PitBoard.Make("基坑土方量", src, new List<string>(), null, 0, pits); b.Pick("选坑底轮廓线", () => { }); b.Pick("选基础、集水井", () => { }); b.Button("删除坑面", _ => ""); b.Main("生成坑面", _ => "", r => $"生成 {r.Count} 个坑面");
            using var f = Open(b, "pit"); double h = 8 + 100 / 304.8, w = 10 + 2 * 300 / 304.8, want = PitMath.Frustum(w, w, h, 0.33) * 0.0283168; Check("基坑：和棱台公式差 2% 以内", Math.Abs((double)b.Rows[0].V[6]! - want) < want * 0.02, (b.Rows[0].V[6], want)); Set(f, "0.33", "0"); Check("基坑：直壁", Math.Abs((double)b.Rows[0].V[6]! - w * w * h * 0.0283168) < 0.6, b.Rows[0].V[6]);
            using var e = PitBoard.Make("基坑土方量", new List<Dug>(), new List<string>(), null, 0, pits); e.Pick("选坑底轮廓线", () => { }); e.Pick("选基础、集水井", () => { }); e.Main("生成坑面", _ => ""); using var g = Open(e, "pit-empty");
        }
        if (Do("clash"))
        {
            double[] X(params double[] v) => v; var ga = new List<double[]> { X(0, 0, 0, 10, 1, 1), X(100, 0, 0, 101, 1, 1) }; var gb = new List<double[]> { X(5, 0.5, 0.5, 6, 5, 5), X(5, 1.5, 0, 6, 2, 1), X(-40, -40, 0, -39, -39, 1) };
            Check("碰撞：粗筛", ClashMath.Pairs(ga, gb, 0, 15).OrderBy(p => p).SequenceEqual(new[] { (0, 0) }) && ClashMath.Pairs(ga, gb, 0.6, 15).OrderBy(p => p).SequenceEqual(new[] { (0, 0), (0, 1) })); Check("碰撞：相交盒", ClashMath.Overlap(ga[0], gb[0]).SequenceEqual(X(5, 0.5, 0.5, 6, 1, 1)) && ClashMath.Key("b", "a") == ClashMath.Key("a", "b"));
            string skipFile = Path.Combine(docs, "clash-test.txt"), old = Path.Combine(docs, "clash-old.json"); Directory.CreateDirectory(docs); File.WriteAllText(old, "{\"skip\": {\"甲\": {\"7|1007\": 1}}, \"rel\": true}"); var skips = new Skips(skipFile, old); Check("碰撞：旧标记带过来", skips.Keys.SetEquals(new[] { "7|1007" }), string.Join(",", skips.Keys));
            var cats = new[] { "风管", "管道", "电缆桥架", "线管", "结构框架", "结构柱", "墙", "楼板", "门", "窗", "机械设备" }; int runs = 0;
            Hit H(int i, bool gap) => new Hit { Key = i + "|" + (1000 + i), Level = "F" + (i % 4 + 1), LevelNo = i % 4, A = "风管 送风 1 矩形风管 800×320（" + i + "）", B = "结构框架 混凝土梁 300×600（" + (1000 + i) + "）", CatA = "风管", CatB = i % 2 == 0 ? "结构框架" : "墙", What = "相交 " + (i % 9 + 0.5) + " 升", Deep = i % 300, SrcA = "本模型", SrcB = i % 3 == 0 ? "结构.rvt" : "本模型", Gap = gap && i % 5 == 0 };
            var bank = Enumerable.Range(0, 2000).Select(i => H(i, false)).ToList(); int slow = 0; IEnumerable<string> Find(KitBoard x, List<Hit> hits) { runs++; for (int i = 0; i < 2000; i++) { if (x.Halt) yield break; hits.Add(x.N("gap") > 0 ? H(i, true) : bank[i]); if (slow > 0) System.Threading.Thread.Sleep(slow); if (slow > 0 || i % 200 == 0) yield return $"已比对 {i / 20}%"; } }
            var b = ClashBoard.Make("碰撞检查", new[] { "本模型", "结构.rvt" }, cats, skips, Find); string seen = ""; b.Open = r => { seen = ((Hit)r.Tag!).Key; b.Tell("第 1/1999 处：风管 送风 1 碰到 混凝土梁 300×600，相交 0.5 升。"); }; foreach (var t in new[] { "选中相撞的", "重新全查", "改完复查" }) b.Button(t, _ => ""); b.Button("下一处", _ => { b.Keep = true; b.Move(1); return null; }); b.Button("上一处", _ => { b.Keep = true; b.Move(-1); return null; }); b.MoreFilter = "BCF|*.bcfzip"; b.MoreSave = x => x; b.Main("标成没问题", r => ClashBoard.Mark(skips, r), r => $"{r.Count} 处标成没问题");
            // 像在 Revit 里那样：常驻窗口，碰模型的事排队到下一轮再做
            var q = new Queue<Action>(); string? no = null; b.Via = q.Enqueue; b.Ready = _ => no; using var tick = new System.Windows.Forms.Timer { Interval = 10 }; tick.Tick += (_, _) => { while (q.Count > 0) q.Dequeue()(); }; tick.Start();
            using var host = new Form { Font = Ui.Font, StartPosition = FormStartPosition.Manual }; var f = b.Make(host); Look.Apply(host); foreach (var g in All(host).OfType<DataGridView>()) g.ColumnHeadersDefaultCellStyle.Font = g.DefaultCellStyle.Font = Ui.Font; host.Show(); Wait(b, f); Check("碰撞：标过的不列", b.Rows.Count == 1999, b.Rows.Count); Shot(f, "clash");
            Btn(f, "下一处").PerformClick(); Wait(b, f); string k1 = seen; Btn(f, "下一处").PerformClick(); Wait(b, f); Check("碰撞：下一处接着往下走，窗口还在", k1 == ((Hit)b.Shown[0].Tag!).Key && seen == ((Hit)b.Shown[1].Tag!).Key && f.Visible && Text(f).Contains("第 1/1999 处"), k1 + " " + seen); Shot(f, "clash-next");
            string nxt = ((Hit)b.Shown[2].Tag!).Key; ClashBoard.Mark(skips, new List<BoardRow> { b.Shown[1] }); b.Again(); Wait(b, f); Btn(f, "下一处").PerformClick(); Wait(b, f); Check("碰撞：刚看的标掉了，下一处是补上来的那个", seen == nxt, seen + " " + nxt);
            Btn(f, "◀").PerformClick(); Application.DoEvents(); Check("碰撞：参数能收起", f.Width < 960, f.Width); Shot(f, "clash-slim"); Btn(f, "▶").PerformClick();
            foreach (var r in b.Rows.Take(3)) r.On = true; ClashBoard.Mark(skips, b.Rows.Take(3).ToList()); Set(f, "0", "50"); Wait(b, f); Check("碰撞：新标的也不列、净距进合计", b.Rows.Count == 1995 && b.Head.Contains("净距不够"), b.Rows.Count + b.Head);
            slow = 5; b.Again(); var w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 1200) { Application.DoEvents(); System.Threading.Thread.Sleep(2); } int part = b.Shown.Count; Check("碰撞：边查边列", part > 0 && part < 1995 && b.Busy, part); Shot(f, "clash-live"); Btn(f, "停止").PerformClick(); Wait(b, f); Check("碰撞：能停，停了的留着", !b.Busy && b.Rows.Count >= part && b.Rows.Count < 1995, b.Rows.Count); slow = 0;
            no = "清单是另一个项目的，先切回那个项目。"; string was = seen; Btn(f, "下一处").PerformClick(); Wait(b, f); Check("碰撞：换了项目不动图", seen == was && Text(f).Contains("另一个项目")); no = null; tick.Stop(); host.Close();
            Check("碰撞：重叠深度", Math.Abs(ClashMath.Deep(ga[0], gb[0]) - 0.5) < 1e-9 && ClashMath.Deep(X(0, 0, 0, 1, 1, 1), X(2, 0, 0, 3, 1, 1)) < 0);
            Check("碰撞：标记存盘能读回", new Skips(skipFile).Keys.Count == 5); File.Delete(skipFile); File.Delete(old);
        }
        if (Do("circuit"))
        {
            var ps = new[] { "AL1", "AL2", "ALE1" }; var last = Job.New;
            void Load(KitBoard x, Job j) { last = j; if (j == Job.New) return; for (int i = 0; i < 300; i++) x.Rows.Add(new BoardRow((long)i, "AL" + (i % 2 + 1), (i / 2 + 1).ToString(), "照明", 8, "双管灯×8、开关×2", j == Job.Move ? x.S2("to") + "，回路号由 Revit 排" : j == Job.Count ? "双管灯×8、开关×2" : "") { Group = "AL" + (i % 2 + 1), On = j != Job.Move }); x.Head = $"全部 {x.Rows.Count} 条回路"; }
            KitBoard M(int first) { var x = CircuitBoard.Make("电气回路批量工具", first, ps, new[] { "注释", "备注" }, new[] { "THWN" }, "画导线要先打开平面图或天花板平面图。", Load); x.Pick("去图上选设备", () => { }); x.Main("先勾选", r => $"换了 {r.Count} 条，可以 Ctrl+Z 撤销。", r => CircuitBoard.Button((Job)x.I("job"), r.Count)); return x; }
            using (var b = M(0)) { using var f = Open(b, "circuit-new"); Check("回路工具：没选设备有提示", b.Rows.Count == 0 && last == Job.New); Pick(f, 1); Check("回路工具：换箱列出全部、默认不勾", b.Rows.Count == 300 && b.Rows.All(r => !r.On)); foreach (var r in b.Rows.Take(4)) r.On = true; Shot(f, "circuit-move"); Pick(f, 2); Check("回路工具：统计默认全勾", Btn(f, "写进 300").Enabled); Shot(f, "circuit-count"); Pick(f, 3); Check("回路工具：不在平面图不能画导线", b.Rows.Count == 0 && Text(f).Contains("平面图")); Shot(f, "circuit-wire"); }
        }
        if (Do("sched"))
        {
            var b = ScheduleBoard.Out(x => { for (int i = 0; i < 80; i++) x.Rows.Add(new BoardRow((long)i, "明细表 " + (i + 1), new[] { "门", "窗", "房间" }[i % 3], 8, i % 4) { On = i == 1, Group = new[] { "门", "窗", "房间" }[i % 3] }); }); int kept = 0;
            b.Pick("导入改好的 Excel…", () => { }); b.Main("先勾选明细表", r => { b.Keep = true; kept = r.Count; return "导出了 1 张明细表、20 行。"; }, r => $"导出 {r.Count} 张明细表"); using (var f = Open(b, "sched")) { Btn(f, "导出 1 张").PerformClick(); Wait(b, f); Check("明细表：导出后勾选还在、说明还在", kept == 1 && b.Rows.Count(r => r.On) == 1 && Text(f).Contains("导出了"), Text(f)); }
            using var n = ScheduleBoard.In("门窗.xlsx", x => { for (int i = 0; i < 500; i++) x.Rows.Add(new BoardRow(i, "门明细表", "单扇 - 平开", 5000 + i, "备注", i % 2 == 0 ? "" : "旧", "甲级防火", i == 0 ? "参数是只读的" : "") { Warn = i == 0, On = i > 0 }); x.Head = "门窗.xlsx　　有 500 处改动"; }); n.Pick("返回导出", () => { }); n.Pick("换一个文件…", () => { }); n.Main("没有要写回的", r => "", r => $"写回 {r.Count} 处改动"); using var g = Open(n, "sched-in"); Check("明细表：改动逐格列出", Btn(g, "写回 499").Enabled);
        }
        if (Do("rename"))
        {
            Check("改名：规则", RenameMath.Apply("THL_门", 0, "THL_", "") == "THL_门" && RenameMath.Apply("THL_门", 6, "4", "") == "门" && RenameMath.Apply("门_旧", 7, "2", "") == "门" && RenameMath.Apply("门", 6, "3", "") == "门" && RenameMath.Problem("A:B").Length > 0 && RenameMath.Problem("门-M1021") == "");
            Item I(long id, string s, string o, string n) => new Item { Id = id, Scope = s, Old = o, New = n }; var sw = new List<Item> { I(1, "F", "A", "B"), I(2, "F", "B", "A"), I(3, "F", "C", "C") }; RenameMath.Check(sw); var st = RenameMath.Steps(sw); var cur = sw.ToDictionary(i => i, i => i.Old); bool clash = false; foreach (var (i, s) in st) { clash |= cur.Any(c => c.Key != i && string.Equals(c.Value, s, StringComparison.OrdinalIgnoreCase)); cur[i] = s; }
            Check("改名：互换能完成、中途不撞名", !clash && st.Count == 3 && cur[sw[0]] == "B" && cur[sw[1]] == "A"); var ch = new List<Item> { I(1, "F", "A", "B"), I(2, "F", "B", "C") }; RenameMath.Check(ch); Check("改名：链式先让开", RenameMath.Steps(ch).Select(x => x.Name).SequenceEqual(new[] { "C", "B" }));
            var dup = new List<Item> { I(1, "F", "A", "X"), I(2, "F", "B", "a"), I(3, "F", "X", "X"), I(4, "G", "A", "X") }; RenameMath.Check(dup); Check("改名：重名标出来，牵连的也标", dup[0].Bad != "" && dup[1].Bad != "" && dup[2].Bad == "" && dup[3].Bad == "", string.Join(",", dup.Select(d => d.Bad)));
            string xf = Path.Combine(_out, "rename.xlsx"); KaifaTools.Kit.Xlsx.Write(xf, ("结果", new[] { "现在的名字", "改成", "编号" }, new[] { new object[] { "M1", "门1", 11L }, new object[] { "M2", "", 12L } })); var map = RenameMath.FromSheets(THL.Plugins.ScheduleExcel.Xlsx.Read(xf).Select(s => s.Rows)); Check("改名：读回自己导出的 Excel", map is { Count: 1 } && map[11] == "门1");
            var names = Enumerable.Range(0, 5000).Select(i => new Item { Id = i, Fam = i % 5 == 0, Cat = i < 2500 ? "门" : "窗", Family = "平开门" + i / 5, Old = i % 5 == 0 ? "平开门" + i / 5 : "M" + i, Scope = i % 5 == 0 ? "族" : "类型" + i / 5 }).ToList(); var book = new RenameBoard.Book();
            var b = RenameBoard.Make("族与类型批量改名", new[] { "门", "窗" }, book, x => names); b.Button("读 Excel…", _ => { foreach (var x in map!) book.Hand[x.Key] = x.Value; return "读到 1 个新名字。"; }); b.Main("没有要改的", r => "", r => { int n = r.Count(x => ((Item)x.Tag!).Diff); return n > 0 ? $"改 {n} 个名字" : "没有要改的"; });
            using var f = Open(b, "rename-start"); Check("改名：开头什么都不改", b.Rows.Count == 5000 && b.Rows.All(r => !r.On)); var tb = All(f).OfType<KitTable<BoardRow>>().First(); var gr = All(tb).OfType<DataGridView>().First();
            gr.CurrentCell = gr[5, 1]; gr.BeginEdit(true); gr.EditingControl!.Text = "单扇门"; gr.EndEdit(); Application.DoEvents(); Check("改名：表里直接写", ((Item)b.Shown[1].Tag!).New == "单扇门" && b.Shown[1].On && Btn(f, "改 1 个").Enabled, b.Head); Shot(f, "rename-hand");
            tb.PasteAt(2, new[] { "甲", "", "乙:" }); Check("改名：粘贴一列，空的不动、有毛病的标橙不勾", b.Rows.Count(r => r.On) == 2 && b.Shown[2].V[4] as string == "甲" && b.Shown[4].Warn && !b.Shown[4].On && b.Head.Contains("1 个有问题"), b.Head);
            var pick = All(f).OfType<ComboBox>().First(c => c.Items.Count > 5); pick.SelectedIndex = 1; Wait(b, f); Check("改名：没填文字先提示", Text(f).Contains("还没填文字")); var box = All(f).OfType<TextBox>().Where(t => t.Parent is Panel { AutoScroll: true } && t.Visible).ElementAt(1); box.Text = "THL_"; Wait(b, f); Check("改名：规则预览，手写的优先", b.Rows.Count(r => r.On) == 4999 && ((Item)b.Shown[1].Tag!).New == "单扇门", b.Head); Shot(f, "rename");
            Btn(f, "清掉手写的").PerformClick(); Wait(b, f); Check("改名：清掉手写的", b.Rows.Count(r => r.On) == 5000 && book.Hand.Count == 0, b.Head); box.Text = "A:"; Wait(b, f); Check("改名：非法字符标橙不勾", b.Rows.All(r => r.Warn && !r.On)); Shot(f, "rename-bad"); pick.SelectedIndex = 0; Wait(b, f);
            Btn(f, "读 Excel").PerformClick(); Wait(b, f); Check("改名：Excel 填进表里", b.Rows.Count(r => r.On) == 1 && book.Hand[11] == "门1", b.Head); Shot(f, "rename-excel");
            // 选中三行，点其中一个勾，三行一起变
            var rows = new[] { 20, 21, 22 }; gr.ClearSelection(); foreach (int x in rows) gr.Rows[x].Selected = true; var ev = new DataGridViewCellMouseEventArgs(0, 21, 5, 5, new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0)); typeof(DataGridView).GetMethod("OnCellMouseDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(DataGridViewCellMouseEventArgs) }, null)!.Invoke(gr, new object[] { ev }); typeof(DataGridView).GetMethod("OnCellMouseClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(gr, new object[] { ev }); Check("清单：选中一片点一个勾，整片一起勾", rows.All(x => b.Shown[x].On) && !b.Shown[23].On && tb.Selected.Count() == 3, string.Join(",", rows.Select(x => b.Shown[x].On)) + tb.Selected.Count());
        }
        foreach (var (id, clips) in new[] { ("elec", ElecBoard.Clips), ("conc", ConcBoard.Clips), ("pit", PitBoard.Clips), ("clash", ClashBoard.Clips), ("circuit", CircuitBoard.Clips), ("sched", ScheduleBoard.Clips), ("rename", RenameBoard.Clips) }) if (Do(id)) for (int i = 0; i < clips.Length; i++) { using var h = HowTo.Make("怎么用", clips); h.Show(); var d = All(h).OfType<DemoBox>().First(); d.Index = i; foreach (float t in new[] { .45f, .8f }) { d.Still = t; d.Refresh(); Shot(h, $"{id}-help-{i}-{(int)(t * 100)}"); } }
        Console.WriteLine(_bad == 0 ? "全部通过" : $"{_bad} 项失败"); return _bad;
    }

    private static bool Do(string id) => _only.Length == 0 || _only == id;
    private static Form Open(KitBoard b, string name)
    {
        var w = System.Diagnostics.Stopwatch.StartNew(); var f = b.Make(); var g = All(f).OfType<DataGridView>().First(); g.ColumnHeadersDefaultCellStyle.Font = g.DefaultCellStyle.Font = f.Font; /* mono 表格不会自己继承字体 */
        f.Show(); long a = w.ElapsedMilliseconds; Wait(b, f); Console.WriteLine($"{name}：窗口 {a} ms，算完 {w.ElapsedMilliseconds} ms，{b.Rows.Count} 行"); Shot(f, name); return f;
    }
    private static void Wait(KitBoard b, Form f) { var w = System.Diagnostics.Stopwatch.StartNew(); do { Application.DoEvents(); System.Threading.Thread.Sleep(5); } while (w.ElapsedMilliseconds < 450 || b.Busy && w.ElapsedMilliseconds < 20000); }
    private static void Set(Form f, string from, string to) { All(f).OfType<TextBox>().Where(t => t.Parent is Panel { AutoScroll: true }).First(t => t.Text == from).Text = to; var w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 1500) { Application.DoEvents(); System.Threading.Thread.Sleep(5); } }
    private static void Pick(Form f, int i) { All(f).OfType<ComboBox>().First().SelectedIndex = i; var w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 700) { Application.DoEvents(); System.Threading.Thread.Sleep(5); } }
    private static Button Btn(Form f, string s) => All(f).OfType<Button>().First(b => b.Text.StartsWith(s));
    private static string Text(Form f) => string.Join("\n", All(f).OfType<Label>().Select(l => l.Text));
    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x)));
    private static void Shot(Form f, string n)
    {
        for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(5); }
        using var b = new Bitmap(f.Width, f.Height); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Left, f.Top, 0, 0, b.Size); b.Save(Path.Combine(_out, n + ".png"), ImageFormat.Png);
    }
}
