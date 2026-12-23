// 天河落 · 二维码和条形码（qr-cad）
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.QrCad
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "qr-cad"; protected override string Name => "二维码和条形码";
        static readonly string[] Lv = { "低（7%）", "中（15%）", "较高（25%）", "高（30%）" };

        static Sketch One(Vals v) { var s = new Sketch(); s.On("THL-二维码", 7); if (v.I("k") == 0) QrRules.DrawQr(s, v.S("t"), v.I("e"), 0, 0, v.N("s")); else QrRules.DrawBar(s, v.S("t").Replace("\n", ""), 0, 0, v.N("u"), v.N("bh")); if (v.S("n").Length > 0) { var b = s.Box(); s.Text(v.S("n"), (b[0] + b[2]) / 2, b[1] - v.N("h") * 1.6, v.N("h"), 1); } return s; }

        static Sketch Many(Vals v, List<string[]> rows)
        {
            var s = new Sketch(); s.On("THL-二维码", 7); double w = v.N("s"), h = v.N("h"), g = v.N("g"); int per = v.I("p"); if (rows.Count == 0) throw new ToolMsg("还没有内容。"); int i = 0; foreach (var r in rows)
            {
                double x = i % per * (w + g), y = -(i / per) * (w + g + h * 1.8 * Math.Max(1, r.Length - 1)); if (v.I("k") == 0) QrRules.DrawQr(s, r[0], v.I("e"), x, y, w); else { double n = QrRules.Bar128(r[0]).Sum(); QrRules.DrawBar(s, r[0], x, y, w / n, w * .35); }
                var t = r.Length > 1 ? r.Skip(1).ToArray() : new[] { r[0] }; for (int k = 0; k < t.Length; k++) s.Text(t[k], x + w / 2, y - h * 1.6 * (k + 1), h, 1); i++;
            }
            return s;
        }
        static List<string[]> Rows(Vals v)
        {
            if (v.I("src") == 0) return v.Rows("m").Where(r => r[0].Length > 0).ToList(); return Excel(v.S("f"), 4, v.B("hd") ? 1 : 0);
        }

        protected override void Define()
        {
            Add("one", "画一个", "网址、文字、设备编号都行，中文也可以。用带宽度的线画，打印清楚。", v => Place(One(v), "码")).Choice("k", "种类", new[] { "二维码", "条形码（Code 128）" }).Memo("t", "内容", "https://tianheluo.com", 3).Choice("e", "容错", Lv, 1).If(v => v.I("k") == 0).Num("s", "边长", 2000, 0.001).If(v => v.I("k") == 0).Num("u", "最细条宽", 30, 0.0001).If(v => v.I("k") == 1).Num("bh", "条高", 800, 0.001).If(v => v.I("k") == 1).Text("n", "下面写一行字", "").Num("h", "字高", 200, 0.001).Preview(One);
            Add("many", "一批标签", "一行一个：内容，再写要显示的字。能从 Excel 前几列读。排成网格，贴设备、钢筋、构件都行。", v => Place(Many(v, Rows(v)), "标签")).Choice("k", "种类", new[] { "二维码", "条形码（Code 128）" }).Choice("src", "内容来自", new[] { "下面填", "Excel 第一张表" }).Memo("m", "内容,第一行字,第二行字", "EQ-001,冷水机组,B1 冷冻机房\nEQ-002,冷却塔,屋面\nEQ-003,冷冻水泵,B1 冷冻机房\nEQ-004,组合式空调箱,3F 空调机房", 7).If(v => v.I("src") == 0).Open("f", "Excel 文件", "Excel|*.xlsx;*.xlsm;*.csv").If(v => v.I("src") == 1).Bool("hd", "第一行是表头", true).If(v => v.I("src") == 1).Choice("e", "容错", Lv, 1).If(v => v.I("k") == 0).Num("s", "宽", 2000, 0.001).Num("g", "间隔", 800, 0).Num("p", "一排几个", 4, 1, 1000).Num("h", "字高", 180, 0.001).Preview(v => Many(v, Rows(v).Take(40).ToList()));
            Add("sheet", "每张图盖一个", "按图框图块的属性拼内容，在每个图框的同一位置放二维码，扫出来就是图号、图名、版本。重做时先删旧的。", v =>
            {
                var bid = One("点一个图框图块", typeof(BlockReference)); return Tx((tr, sp) =>
                {
                    string Nm(BlockReference b) => ((BlockTableRecord)tr.GetObject(b.IsDynamicBlock ? b.DynamicBlockTableRecord : b.BlockTableRecord, OpenMode.ForRead)).Name; var name = Nm((BlockReference)tr.GetObject(bid, OpenMode.ForRead)); int n = 0; var miss = new HashSet<string>(); Draw.RegApp(Db, tr, "THL_QR");
                    foreach (var id in sp.Cast<ObjectId>().ToList()) if (tr.GetObject(id, OpenMode.ForRead) is Entity e && Draw.TagOf(e, "THL_QR") != null && !Locked(tr, e)) { e.UpgradeOpen(); e.Erase(); }
                    foreach (var id in sp.Cast<ObjectId>().ToList())
                    {
                        if (!(tr.GetObject(id, OpenMode.ForRead) is BlockReference b) || Nm(b) != name) continue; var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["文件名"] = Path.GetFileNameWithoutExtension(Doc.Name), ["日期"] = DateTime.Now.ToString("yyyy-MM-dd") }; foreach (ObjectId a in b.AttributeCollection) { var t = (AttributeReference)tr.GetObject(a, OpenMode.ForRead); d[t.Tag] = t.IsMTextAttribute ? t.MTextAttribute.Text : t.TextString; }
                        var x = b.GeometryExtentsBestFit(); double k = Math.Abs(b.ScaleFactors.X), w = v.N("s") * k, mx = v.N("x") * k, my = v.N("y") * k; int c = v.I("at"); var p = new Point3d(c % 2 == 0 ? x.MinPoint.X + mx : x.MaxPoint.X - mx - w, c < 2 ? x.MinPoint.Y + my : x.MaxPoint.Y - my - w, 0);
                        var s = new Sketch(); s.On("THL-二维码", 7); QrRules.DrawQr(s, QrRules.Fill(v.S("t"), d, miss), v.I("e"), 0, 0, w); var before = new HashSet<ObjectId>(sp.Cast<ObjectId>()); Put(tr, sp, s, p, 1, "二维码"); foreach (ObjectId q in sp) if (!before.Contains(q)) Draw.Tag((Entity)tr.GetObject(q, OpenMode.ForWrite), "THL_QR", "1"); n++;
                    }
                    return $"「{name}」共 {n} 个，都放好了。" + (miss.Count > 0 ? "\n图框里没有这些属性，留空了：" + string.Join("、", miss) : "");
                });
            }).Memo("t", "内容，{ } 里写图框属性名", "图号：{图号}\n图名：{图名}\n版本：{版本}\n日期：{日期}", 5, "另外可以用 {文件名}、{日期}").Choice("at", "放哪个角", new[] { "左下", "右下", "左上", "右上" }, 1).Num("s", "边长（图框 1:1 时）", 20, 0.001).Num("x", "离左右边", 15, 0).Num("y", "离上下边", 80, 0).Choice("e", "容错", Lv, 1).Preview(v => { var s = new Sketch(); s.On("图框", 8); s.Rect(0, 0, 420, 297); double w = v.N("s"); int c = v.I("at"); s.On("码", 7); QrRules.DrawQr(s, QrRules.Fill(v.S("t"), new Dictionary<string, string> { ["图号"] = "建施-01", ["图名"] = "一层平面图", ["版本"] = "A", ["日期"] = DateTime.Now.ToString("yyyy-MM-dd"), ["文件名"] = "示例" }), v.I("e"), c % 2 == 0 ? v.N("x") : 420 - v.N("x") - w, c < 2 ? v.N("y") : 297 - v.N("y") - w, w); return s; });
        }
    }
}
