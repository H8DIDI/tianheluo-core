// 天河落 · Excel 表格互通：读写图上的表格对象，以及表格上记的来源。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Tables
{
    static class TableIO
    {
        const string LinkKey = "THL_TABLE_LINK";

        // ---------------------------------------------------------------- 来源
        public static Link ReadLink(Transaction tr, Table t)
        {
            if (t.ExtensionDictionary.IsNull) return null;
            var d = (DBDictionary)tr.GetObject(t.ExtensionDictionary, OpenMode.ForRead);
            if (!d.Contains(LinkKey)) return null;
            using (var rb = ((Xrecord)tr.GetObject(d.GetAt(LinkKey), OpenMode.ForRead)).Data)
            {
                var v = rb?.AsArray().Select(x => Convert.ToString(x.Value, Args.IC)).ToArray();
                return v == null || v.Length < 3 ? null : new Link { File = v[0], Sheet = v[1], Range = v[2], Time = v.Length > 3 ? v[3] : "" };
            }
        }

        public static void WriteLink(Transaction tr, Table t, Link l)
        {
            if (t.ExtensionDictionary.IsNull) t.CreateExtensionDictionary();
            var d = (DBDictionary)tr.GetObject(t.ExtensionDictionary, OpenMode.ForWrite);
            if (d.Contains(LinkKey)) { var old = tr.GetObject(d.GetAt(LinkKey), OpenMode.ForWrite); d.Remove(LinkKey); old.Erase(); }
            if (l == null) return;
            l.Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            var x = new Xrecord();
            using (var rb = new ResultBuffer(new[] { l.File, l.Sheet, l.Range, l.Time }.Select(s => new TypedValue((int)DxfCode.Text, s ?? "")).ToArray())) x.Data = rb;
            d.SetAt(LinkKey, x);
            tr.AddNewlyCreatedDBObject(x, true);
        }

        /// <summary>图里所有记了来源的表格。</summary>
        public static List<LinkedTable> Linked(Database db)
        {
            var res = new List<LinkedTable>();
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId bid in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
                {
                    var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead);
                    if (!b.IsLayout) continue;
                    var lo = (Layout)tr.GetObject(b.LayoutId, OpenMode.ForRead);
                    foreach (ObjectId id in b)
                    {
                        if (!(tr.GetObject(id, OpenMode.ForRead) is Table t)) continue;
                        var l = ReadLink(tr, t);
                        if (l == null) continue;
                        var x = new LinkedTable { Key = t.Handle.ToString(), Space = lo.ModelType ? "" : lo.LayoutName, Link = l, Rows = t.Rows.Count, Cols = t.Columns.Count, Id = id };
                        try { var e = t.GeometricExtents; x.Box = new[] { e.MinPoint.X, e.MinPoint.Y, e.MaxPoint.X, e.MaxPoint.Y }; } catch { x.Box = new[] { t.Position.X, t.Position.Y, t.Position.X, t.Position.Y }; }
                        res.Add(x);
                    }
                }
                tr.Commit();
            }
            return res;
        }

        /// <summary>先按记下的完整路径找，找不到再到图纸所在文件夹找同名文件（整个文件夹搬走也能用）。</summary>
        public static string Resolve(Link l, string dwgDir)
        {
            if (File.Exists(l.File)) return l.File;
            if (!string.IsNullOrEmpty(dwgDir)) { var p = Path.Combine(dwgDir, Path.GetFileName(l.File)); if (File.Exists(p)) return p; }
            return null;
        }

        // ---------------------------------------------------------------- 读写表格
        public static Grid Read(Table t)
        {
            var g = new Grid(t.Rows.Count, t.Columns.Count);
            for (int r = 0; r < g.Rows; r++)
                for (int c = 0; c < g.Cols; c++)
                {
                    var cell = t.Cells[r, c];
                    if (cell.IsMerged == true)
                    {
                        var m = cell.GetMergeRange();
                        if (m.TopRow != r || m.LeftColumn != c) continue;
                        if (m.BottomRow > r || m.RightColumn > c) g.Merges.Add(new[] { m.TopRow, m.LeftColumn, m.BottomRow, m.RightColumn });
                    }
                    string s;
                    try { s = cell.GetTextString(FormatOption.IgnoreMtextFormat); } catch { s = cell.TextString; }
                    g.T[r, c] = TableRules.Norm(s);
                }
            return g;
        }

        static void SetText(Table t, int r, int c, string s) => t.Cells[r, c].TextString = Draw.EscapeMText(s);

        public static Table Create(Database db, Transaction tr, BlockTableRecord space, Point3d at, Grid g, double[] colW, double h, Link link)
        {
            var t = new Table();
            t.SetDatabaseDefaults(db);
            t.TableStyle = db.Tablestyle;
            t.SetSize(g.Rows, g.Cols);
            t.Position = at;
            // 默认表格样式把第一行当标题并整行合并：Excel 有自己的合并，先全部拆开，按数据行处理
            try { if (t.Cells[0, 0].IsMerged == true) t.UnmergeCells(t.Cells[0, 0].GetMergeRange()); } catch { }
            for (int r = 0; r < Math.Min(2, g.Rows); r++)
                try { t.Rows[r].Style = "_DATA"; } catch { try { t.Rows[r].Style = "Data"; } catch { } }
            for (int c = 0; c < g.Cols; c++) t.Columns[c].Width = Math.Max(colW[c] * h * 0.75, h * 2);
            for (int r = 0; r < g.Rows; r++)
            {
                for (int c = 0; c < g.Cols; c++)
                {
                    t.Cells[r, c].TextHeight = h;
                    t.Cells[r, c].Alignment = CellAlignment.MiddleCenter;
                    if (g.T[r, c].Length > 0) SetText(t, r, c, g.T[r, c]);
                }
                t.Rows[r].Height = h * 2;      // 内容多行时 AutoCAD 会自动撑高
            }
            foreach (var m in g.Merges) t.MergeCells(CellRange.Create(t, m[0], m[1], m[2], m[3]));
            space.AppendEntity(t);
            tr.AddNewlyCreatedDBObject(t, true);
            t.GenerateLayout();
            if (link != null) WriteLink(tr, t, link);
            return t;
        }

        /// <summary>按 Excel 更新图上的表：只写有差别的格子，其余格子的字体颜色不受影响。</summary>
        public static void Apply(Table t, Grid src, Diff d)
        {
            int rows = t.Rows.Count, cols = t.Columns.Count;
            double h = 0; try { h = t.Cells[rows - 1, 0].TextHeight ?? 0; } catch { }
            if (d.AddRows > 0)
            {
                t.InsertRows(rows, t.Rows[rows - 1].Height, d.AddRows);
                for (int r = rows; r < rows + d.AddRows; r++) for (int c = 0; c < cols; c++) { if (h > 0) t.Cells[r, c].TextHeight = h; try { t.Cells[r, c].Alignment = t.Cells[rows - 1, c].Alignment; } catch { } }
            }
            else if (d.AddRows < 0) t.DeleteRows(src.Rows, -d.AddRows);
            if (d.AddCols > 0)
            {
                t.InsertColumns(cols, t.Columns[cols - 1].Width, d.AddCols);
                if (h > 0) for (int r = 0; r < t.Rows.Count; r++) for (int c = cols; c < cols + d.AddCols; c++) { t.Cells[r, c].TextHeight = h; try { t.Cells[r, c].Alignment = t.Cells[r, cols - 1].Alignment; } catch { } }
            }
            else if (d.AddCols < 0) t.DeleteColumns(src.Cols, -d.AddCols);
            foreach (var x in d.Changes) SetText(t, x.R, x.C, x.New);
            t.GenerateLayout();
        }

        // ---------------------------------------------------------------- 选中的线和文字
        public static Grid FromSelection(Transaction tr, ObjectId[] ids, out int outside)
        {
            var ln = new List<TableRules.Ln>(); var tx = new List<TableRules.Tx>();
            void Seg(Point3d a, Point3d b) => ln.Add(new TableRules.Ln { X0 = a.X, Y0 = a.Y, X1 = b.X, Y1 = b.Y });
            void One(Entity e, int depth)
            {
                if (e is Line l) Seg(l.StartPoint, l.EndPoint);
                else if (e is Polyline p) { for (int i = 0; i + 1 < p.NumberOfVertices + (p.Closed ? 1 : 0); i++) if (p.GetBulgeAt(i) == 0) Seg(p.GetPoint3dAt(i), p.GetPoint3dAt((i + 1) % p.NumberOfVertices)); }
                else if (e is DBText || e is MText)
                {
                    try { var x = e.GeometricExtents; tx.Add(new TableRules.Tx { X0 = x.MinPoint.X, Y0 = x.MinPoint.Y, X1 = x.MaxPoint.X, Y1 = x.MaxPoint.Y, S = Draw.TextOf(e) }); } catch { }
                }
                else if (e is BlockReference br && depth < 3)
                {
                    using (var parts = new DBObjectCollection())
                    {
                        try { br.Explode(parts); } catch { return; }      // 只在内存里炸开，不动图
                        foreach (DBObject o in parts) { if (o is Entity k && !(k is AttributeDefinition)) One(k, depth + 1); o.Dispose(); }
                    }
                    foreach (ObjectId aid in br.AttributeCollection)
                        if (aid.IsValid && !aid.IsNull && tr.GetObject(aid, OpenMode.ForRead) is AttributeReference a && !a.Invisible)
                            try { var x = a.GeometricExtents; tx.Add(new TableRules.Tx { X0 = x.MinPoint.X, Y0 = x.MinPoint.Y, X1 = x.MaxPoint.X, Y1 = x.MaxPoint.Y, S = a.TextString }); } catch { }
                }
            }
            foreach (var id in ids) if (tr.GetObject(id, OpenMode.ForRead) is Entity e) One(e, 0);
            return TableRules.FromLines(ln, tx, out outside);
        }
    }
}
