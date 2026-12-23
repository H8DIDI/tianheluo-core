// 天河落 · 配筋图和钢筋统计（rebar-cad）
using Autodesk.AutoCAD.DatabaseServices;
using KaifaTools.StructCheck;

namespace Thl.Acad.RebarCad
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "rebar-cad"; protected override string Name => "配筋图和钢筋统计"; protected override string Note => "锚固搭接按 GB 50010 第 8 章，下料按直角弯扣 2d、箍筋 135° 弯钩。结果需要专业复核。试用版。钢筋级别用 A、B、C、D 表示。";
        protected override void Define()
        {
            Add("beam", "梁配筋断面", "填截面和配筋，画断面图，算配筋率，查钢筋净距。", v => { var s = RebarRules.Beam(v.S("n"), v.N("b"), v.N("h"), v.N("c"), v.S("t"), v.S("d"), v.S("s"), v.S("g"), v.N("th"), out var say); return Place(s, "梁断面") + "\n" + say; }).Text("n", "名称", "KL1").Num("b", "宽", 300, 100).Num("h", "高", 650, 150).Num("c", "保护层", 25, 10, 100).Text("t", "上部筋", "2C25+2C22", "两排用 / 隔开，外排在前").Text("d", "下部筋", "4C25/2C25").Text("s", "侧面筋", "G4C12", "没有就空着").Text("g", "箍筋", "C8@100/200(4)").Num("th", "字高", 30, 0.1).Preview(v => RebarRules.Beam(v.S("n"), v.N("b"), v.N("h"), v.N("c"), v.S("t"), v.S("d"), v.S("s"), v.S("g"), v.N("th"), out _));
            Sketch Col(Vals v, out string say) => RebarRules.Column(v.S("n"), v.N("b"), v.N("h"), v.N("c"), v.S("k"), v.S("mb"), v.S("mh"), v.S("g"), v.I("lx"), v.I("ly"), v.N("th"), out say);
            Add("col", "柱配筋断面", "角筋加两边中部筋，箍筋肢数自己定。", v => { var s = Col(v, out var say); return Place(s, "柱断面") + "\n" + say; }).Text("n", "名称", "KZ1").Num("b", "b", 600, 150).Num("h", "h", 600, 150).Num("c", "保护层", 25, 10, 100).Text("k", "角筋", "4C25").Text("mb", "b 边每侧中部筋", "3C22").Text("mh", "h 边每侧中部筋", "3C22").Text("g", "箍筋", "C10@100/200").Num("lx", "b 边肢数", 4, 2, 12).Num("ly", "h 边肢数", 4, 2, 12).Num("th", "字高", 30, 0.1).Preview(v => Col(v, out _));
            Add("bill", "钢筋下料表", "按形状算下料长度和重量，带形状简图。", v => { var s = RebarRules.Bill(v.Rows("m"), v.N("h"), out var t, out var say); var r = Place(s, "钢筋表") + "\n" + say; if (v.B("x") && !Quiet) { try { var f = SaveTo("Excel|*.xlsx", "钢筋下料表"); SaveXlsx(f, Sheet("钢筋下料表", t)); r += "\n存到 " + f; } catch (OperationCanceledException) { } } return r; }).Memo("m", "钢筋", "1,C25,375+7200+375,2,6\n2,C22,330+2600,4,6\n3,C12,7100,4,6\n4,C8,箍250x600,46,6", 7, "编号,规格,形状（外包尺寸用 + 连，箍筋写 箍宽x高）,每构件根数,构件数").Num("h", "字高", 3, 0.01).Bool("x", "同时存 Excel", false).Preview(v => RebarRules.Bill(v.Rows("m"), v.N("h"), out _, out _));
            Add("count", "统计图上的钢筋标注", "选标注文字，按规格数个数，把写了根数的加起来。", v => { var d = new SortedDictionary<string, (int T, int N)>(StringComparer.Ordinal); int bad = 0; using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) foreach (var id in Pick("选钢筋标注文字", "TEXT,MTEXT")) { var o = tr.GetObject(id, OpenMode.ForRead); var p = RebarRules.Parse(o is DBText t ? t.TextString : ((MText)o).Text); if (p.Count == 0) bad++; foreach (var x in p) { var k = $"{x.G}{x.D:00}" + (x.S > 0 ? "@" + x.S : ""); d.TryGetValue(k, out var q); d[k] = (q.T + 1, q.N + x.N); } } if (d.Count == 0) throw new ToolMsg("没读到像 4C20、C8@200 这样的标注。用了特殊字体符号的可能读不出来。"); var rows = new List<string[]> { new[] { "规格", "标注处数", "写明的根数" } }; rows.AddRange(d.Select(x => new[] { x.Key, x.Value.T.ToString(), x.Value.N > 0 ? x.Value.N.ToString() : "" })); return Table(v, "钢筋标注统计", rows) + (bad > 0 ? $"\n有 {bad} 条文字里没有钢筋。" : ""); }).Out(3);
            Add("la", "锚固和搭接长度表", "按混凝土、钢筋、抗震等级列表，向上取整到 5 mm。", v => Table(v, "锚固搭接长度表", La(v))).Choice("st", "钢筋", RebarRules.SteelNames, 1).Choice("q", "抗震等级", new[] { "一、二级", "三级", "四级", "非抗震" }, 1).Num("p", "搭接接头百分率 %", 50, 0, 100).Num("k", "锚固修正系数", 1, 0.6, 2, "d>25 的 1.1 已自动乘").Choice("g", "混凝土", new[] { "C25 到 C40", "全部" }.Concat(RcMath.Grades).ToArray()).Text("d", "直径", "12,14,16,18,20,22,25,28,32").Out(3).Preview(v => TablePic(La(v)));
            Add("area", "钢筋面积表", "常用的根数面积表和间距面积表。", v => Table(v, "钢筋面积表", Ar(v))).Choice("k", "哪种表", new[] { "按根数 mm²", "按间距 mm²/m" }).Text("d", "直径", "6,8,10,12,14,16,18,20,22,25,28,32").Num("n", "最多几根", 9, 1, 20).If(v => v.I("k") == 0).Text("s", "间距", "80,100,110,120,125,130,140,150,160,180,200,250,300").If(v => v.I("k") == 1).Out(3).Preview(v => TablePic(Ar(v)));
        }
        static List<string[]> La(Vals v) { int g = v.I("g"); return RebarRules.Anchor(v.I("st"), v.I("q"), v.N("p"), v.N("k"), g == 0 ? new[] { 1, 2, 3, 4 } : g == 1 ? Enumerable.Range(0, RcMath.Grades.Length) : new[] { g - 2 }, v.Nums("d")); }
        static List<string[]> Ar(Vals v) => v.I("k") == 0 ? RebarRules.AreaTab(v.Nums("d"), v.I("n")) : RebarRules.SpaceTab(v.Nums("d"), v.Nums("s"));
    }
}
