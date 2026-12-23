// 天河落 · 表格整理（table-kit）：图上 CAD 表格的排序、拆分、拼接、小计、编号。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.TableKit
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "table-kit"; protected override string Name => "表格整理";

        /// <summary>读出来的一张表：Head 是标题和表头行，Plain 是去掉格式码的正文，Raw 带格式码、写回时用。</summary>
        sealed class Tab { public Table T; public int First, Rows, Cols; public string[] Head; public List<string[]> Plain = new List<string[]>(), Raw = new List<string[]>(); }

        Tab Read(Transaction tr, ObjectId id, int headRows, bool rewrite)
        {
            var t = (Table)tr.GetObject(id, OpenMode.ForRead); if (Locked(tr, t)) throw new ToolMsg("表格在锁定的图层上。"); int nr = t.Rows.Count, nc = t.Columns.Count, f = 0;
            // 最上面整行合并的是标题，不算表头
            while (f < nr - 1 && nc > 1 && t.Cells[f, 0].IsMerged == true && t.Cells[f, 0].GetMergeRange().RightColumn >= nc - 1) f = t.Cells[f, 0].GetMergeRange().BottomRow + 1;
            int first = f + headRows; if (first >= nr) throw new ToolMsg("表头行数填多了，下面没有内容。");
            string P(int r, int c) => (t.Cells[r, c].GetTextString(FormatOption.IgnoreMtextFormat) ?? "").Trim();
            var o = new Tab { T = t, First = first, Rows = nr - first, Cols = nc, Head = Enumerable.Range(0, nc).Select(c => headRows > 0 ? P(first - 1, c) : "").ToArray() };
            for (int r = first; r < nr; r++)
            {
                var a = new string[nc]; var b = new string[nc];
                for (int c = 0; c < nc; c++)
                {
                    if (rewrite && t.Cells[r, c].IsMerged == true) throw new ToolMsg($"第 {r + 1} 行有合并的格子，调换行会乱。先取消合并再来。");
                    if (rewrite && t.Cells[r, c].Contents.Cast<CellContent>().Any(q => q.HasFormula)) throw new ToolMsg($"第 {r + 1} 行有公式，调换行后引用会错。先把公式换成数字再来。");
                    a[c] = P(r, c); b[c] = t.Cells[r, c].TextString ?? ""; if (rewrite && b[c].Length == 0 && !t.Cells[r, c].BlockTableRecordId.IsNull) throw new ToolMsg($"第 {r + 1} 行格子里放的是图块，暂时搬不了。");
                }
                o.Plain.Add(a); o.Raw.Add(b);
            }
            t.UpgradeOpen(); return o;
        }
        /// <summary>按新的正文写回，行数不够就加、多了就删。</summary>
        static void Write(Tab b, IList<string[]> rows)
        {
            var t = b.T; int n = b.Rows; if (rows.Count > n) t.InsertRowsAndInherit(b.First + n, b.First + n - 1, rows.Count - n); else if (rows.Count < n) t.DeleteRows(b.First + rows.Count, n - rows.Count);
            for (int r = 0; r < rows.Count; r++) for (int c = 0; c < b.Cols; c++) if (r >= n || t.Cells[b.First + r, c].TextString != rows[r][c]) t.Cells[b.First + r, c].TextString = rows[r][c]; t.GenerateLayout();
        }
        string On(Vals v, bool rewrite, Func<Transaction, BlockTableRecord, Tab, string> f) { var id = One("点一张 CAD 表格", typeof(Table)); return Tx((tr, sp) => f(tr, sp, Read(tr, id, v.I("hr"), rewrite))); }
        static double Tall(Table t, int from, int n) => Enumerable.Range(from, n).Sum(r => t.Rows[r].Height);

        static readonly List<string[]> Demo = new[] { "设备间,DN100,弯头,6", "设备间,DN80,弯头,12", "泵房,DN100,三通,4", "泵房,DN25,弯头,20", "泵房,DN25,弯头,8" }.Select(x => x.Split(',')).ToList(); static readonly string[] DHead = { "房间", "规格", "名称", "数量" };
        static Sketch Show(IEnumerable<string[]> rows) => TablePic(new[] { DHead }.Concat(rows).ToList());
        const string CH = "写列号、字母或表头文字，多列用逗号";

        protected override void Define()
        {
            Act Hr(Act a) => a.Num("hr", "表头占几行", 1, 0, 10, "整行合并的标题不用算");
            Hr(Add("sort", "排序", "按一列或几列给表格排序。DN80 会排在 DN100 前面，空格子放最后。", v => On(v, true, (tr, sp, b) => { var ks = TableRules.Cols(v.S("c"), b.Head); var o = TableRules.Order(b.Plain, ks, v.B("d")); Write(b, o.Select(i => b.Raw[i]).ToList()); return $"排好了 {b.Rows} 行，{o.Where((x, i) => x != i).Count()} 行换了位置。"; })).Text("c", "按哪列", "2", CH).Bool("d", "从大到小", false)).Preview(v => Show(TableRules.Order(Demo, TableRules.Cols(v.S("c"), DHead), v.B("d")).Select(i => Demo[i])));
            Hr(Add("split", "拆成几张", "长表按行数拆，或某一列内容变了就拆，每张都带标题和表头，格式不变。原来那张删掉。", v => On(v, false, (tr, sp, b) =>
            {
                int col = v.I("m") == 1 ? TableRules.Col(v.S("c"), b.Head) : -1; var ps = TableRules.Split(b.Plain, v.I("n"), col); if (ps.Count < 2) return "不用拆，只有一段。"; double x = b.T.Position.X, y = b.T.Position.Y, gap = v.N("g"); var u = b.T.Direction.GetNormal(); var w = b.T.Normal.CrossProduct(u);
                var last = new Vector3d(); int k = 0; foreach (var (f, t, _) in ps)
                {
                    var c = (Table)tr.GetObject(CopyOf(tr, sp, b.T.ObjectId), OpenMode.ForWrite); if (t < b.Rows) c.DeleteRows(b.First + t, b.Rows - t); if (f > 0) c.DeleteRows(b.First, f);
                    c.TransformBy(Matrix3d.Displacement(last)); c.GenerateLayout(); last += v.I("w") == 0 ? u * (Enumerable.Range(0, b.Cols).Sum(q => c.Columns[q].Width) + gap) : -w * (Tall(c, 0, c.Rows.Count) + gap); k++;
                }
                b.T.Erase(); return $"拆成了 {k} 张。";
            })).Choice("m", "怎么拆", new[] { "每张多少行", "某列内容变了就拆" }).Num("n", "每张行数", 30, 1, 5000).If(v => v.I("m") == 0).Text("c", "看哪列", "1", CH).If(v => v.I("m") == 1).Choice("w", "往哪排", new[] { "向右", "向下" }).Num("g", "间隔", 1000, 0));
            Hr(Add("join", "拼成一张", "选两张以上列数一样的表，接到最上面（或最左边）那张后面。别的表的标题、表头不重复。", v =>
            {
                var ids = Pick("选要拼的表格", "ACAD_TABLE"); return Tx((tr, sp) =>
                {
                    var l = ids.Select(i => Read(tr, i, v.I("hr"), true)).ToList(); if (l.Count < 2) throw new ToolMsg("至少选两张。"); l = v.I("o") == 0 ? l.OrderByDescending(b => Math.Round(b.T.Position.Y, 3)).ThenBy(b => b.T.Position.X).ToList() : l.OrderBy(b => Math.Round(b.T.Position.X, 3)).ThenByDescending(b => b.T.Position.Y).ToList();
                    if (l.Any(b => b.Cols != l[0].Cols)) throw new ToolMsg("列数不一样：" + string.Join("、", l.Select(b => b.Cols + " 列"))); Write(l[0], l.SelectMany(b => b.Raw).ToList()); foreach (var b in l.Skip(1)) b.T.Erase(); return $"{l.Count} 张拼成一张，共 {l.Sum(b => b.Rows)} 行。";
                });
            }).Choice("o", "先后", new[] { "从上到下", "从左到右" }));
            Hr(Add("sum", "加小计和总计", "数量列加起来。可以按房间、系统这类列分组小计。小计行用数字，以后改了数要重做。", v => On(v, true, (tr, sp, b) => { var ss = TableRules.Cols(v.S("c"), b.Head); int g = v.S("g").Trim() == "" ? -1 : TableRules.Col(v.S("g"), b.Head); var r = TableRules.Totals(b.Raw.Select((x, i) => x.Select((q, c) => ss.Contains(c) || c == g ? b.Plain[i][c] : q).ToArray()).ToList(), ss, g, v.S("s"), v.S("a")); Write(b, r.Select(x => x.Row).ToList()); return $"加了 {r.Count(x => x.Total)} 行合计。"; })).Text("c", "加哪几列", "4", CH).Text("g", "按哪列分组小计", "", "空着只加总计。先按这列排好序").Text("s", "小计写什么", "小计").Text("a", "总计写什么", "合计")).Preview(v => Show(TableRules.Totals(Demo, TableRules.Cols(v.S("c"), DHead), v.S("g").Trim() == "" ? -1 : TableRules.Col(v.S("g"), DHead), v.S("s"), v.S("a")).Select(x => x.Row)));
            Hr(Add("fold", "相同的并成一行", "除了数量和序号，其他列都一样的行并成一行，数量加起来。", v => On(v, true, (tr, sp, b) => { var ss = TableRules.Cols(v.S("c"), b.Head); var r = TableRules.Fold(b.Plain, ss, v.S("k").Trim() == "" ? new List<int>() : TableRules.Cols(v.S("k"), b.Head)); int n = b.Rows; Write(b, r.Select(x => x.Select(Draw.EscapeMText).ToArray()).ToList()); return $"{n} 行并成 {r.Count} 行。"; })).Text("c", "数量列", "4", CH).Text("k", "不用比的列", "", "比如序号、备注，留第一行的")).Preview(v => Show(TableRules.Fold(Demo, TableRules.Cols(v.S("c"), DHead), v.S("k").Trim() == "" ? new List<int>() : TableRules.Cols(v.S("k"), DHead))));
            Hr(Add("seq", "重编序号", "给一列填连续的号，会保留前缀和位数：GD-001、GD-002。", v => On(v, false, (tr, sp, b) => { int c = TableRules.Col(v.S("c"), b.Head), n = 0; for (int r = 0; r < b.Rows; r++) { if (v.B("e") && b.Plain[r].Where((x, i) => i != c).All(x => x.Length == 0)) continue; b.T.Cells[b.First + r, c].TextString = TableRules.Seq(v.S("f"), n++, v.I("s")); } b.T.GenerateLayout(); return $"编了 {n} 个号。"; })).Text("c", "哪一列", "1", CH).Text("f", "第一个号", "1").Num("s", "每次加", 1, 1, 1000).Bool("e", "空行不编", true));
            Hr(Add("same", "合并相同的格子", "一列里上下连着相同的格子并成一个，看着清楚。也可以反过来拆开并填满。", v => On(v, false, (tr, sp, b) =>
            {
                int n = 0; foreach (var c in TableRules.Cols(v.S("c"), b.Head))
                {
                    if (v.I("m") == 1) { for (int r = 0; r < b.Rows; r++) { var q = b.T.Cells[b.First + r, c]; if (q.IsMerged != true) continue; var g = q.GetMergeRange(); if (g.TopRow != b.First + r) continue; var s = b.T.Cells[g.TopRow, g.LeftColumn].TextString; b.T.UnmergeCells(g); for (int i = g.TopRow; i <= g.BottomRow; i++) for (int j = g.LeftColumn; j <= g.RightColumn; j++) b.T.Cells[i, j].TextString = s; n++; } }
                    else foreach (var (f, t) in TableRules.Same(b.Plain, c)) { if (Enumerable.Range(f, t - f).Any(r => b.T.Cells[b.First + r, c].IsMerged == true)) continue; for (int r = f + 1; r < t; r++) b.T.Cells[b.First + r, c].TextString = ""; b.T.MergeCells(CellRange.Create(b.T, b.First + f, c, b.First + t - 1, c)); n++; }
                }
                b.T.GenerateLayout(); return v.I("m") == 1 ? $"拆开了 {n} 处。" : $"合并了 {n} 处。";
            })).Text("c", "哪几列", "1", CH).Choice("m", "做什么", new[] { "合并", "拆开并填满" }));
            Hr(Add("cols", "挑列、调列、转置", "写出要留的列和先后，生成一张新表；也可以行列对调。原表不动。", v => On(v, false, (tr, sp, b) => { var rows = new List<string[]> { b.Head }; rows.AddRange(b.Plain); if (v.S("c").Trim() != "") { var k = TableRules.Cols(v.S("c"), b.Head); rows = rows.Select(r => k.Select(i => r[i]).ToArray()).ToList(); } if (v.B("t")) rows = TableRules.Turn(rows); var h = b.T.Cells[b.First, 0].TextHeight ?? 3.5; Draw.Table(Db, tr, sp, b.T.Position - new Vector3d(0, Tall(b.T, 0, b.T.Rows.Count) + h * 4, 0), rows, h); return $"新表 {rows.Count} 行 {rows[0].Length} 列，放在原表下面。"; })).Text("c", "留哪些列", "2,3,4", CH + "；空着全留").Bool("t", "行列对调", false)).Preview(v => { var r = new[] { DHead }.Concat(Demo).ToList(); if (v.S("c").Trim() != "") { var k = TableRules.Cols(v.S("c"), DHead); r = r.Select(q => k.Select(i => q[i]).ToArray()).ToList(); } return TablePic(v.B("t") ? TableRules.Turn(r) : r); });
        }
        ObjectId CopyOf(Transaction tr, BlockTableRecord sp, ObjectId id) { var m = new IdMapping(); Db.DeepCloneObjects(new ObjectIdCollection { id }, sp.ObjectId, m, false); return m[id].Value; }
    }
}
