// 天河落 AutoCAD 插件共用：日志、设置文件、图层、扩展数据标记、定位、文件不覆盖。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad
{
    /// <summary>一个插件的日志和设置：%AppData%\Tianheluo\AutoCAD\logs|settings\&lt;id&gt;.*</summary>
    sealed class Kit
    {
        static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "AutoCAD");
        readonly string _log, _set;
        readonly Dictionary<string, string> _v = new Dictionary<string, string>();

        public Kit(string id)
        {
            _log = Path.Combine(Root, "logs", id + ".log");
            _set = Path.Combine(Root, "settings", id + ".txt");
            try
            {
                if (File.Exists(_set))
                {
                    var all = File.ReadAllLines(_set, Encoding.UTF8); var v2 = all.Length > 0 && all[0] == V2;
                    foreach (var ln in all)
                    {
                        var i = ln.IndexOf('=');
                        if (i > 0) _v[ln.Substring(0, i)] = v2 ? Dec(ln.Substring(i + 1)) : ln.Substring(i + 1).Replace("\\n", "\n");
                    }
                }
            }
            catch { }
        }

        // 第一行有这个记号的，反斜杠是转义过的；以前的文件没有，C:\new 这种路径会被读错
        const string V2 = "#2";
        static string Dec(string s) { var b = new StringBuilder(); for (int i = 0; i < s.Length; i++) if (s[i] == '\\' && i + 1 < s.Length) { i++; b.Append(s[i] == 'n' ? '\n' : s[i]); } else b.Append(s[i]); return b.ToString(); }

        public void Log(string s)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(_log)); File.AppendAllText(_log, $"{DateTime.Now:MM-dd HH:mm:ss} {s}\n"); } catch { }
        }

        public IDictionary<string, string> Values => _v;
        public string Get(string k, string def = "") => Args.S(_v, k, def);
        public void Set(string k, object v) => _v[k] = Convert.ToString(v, Args.IC) ?? "";
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_set));
                File.WriteAllLines(_set, new[] { V2 }.Concat(_v.Select(kv => kv.Key + "=" + kv.Value.Replace("\r", "").Replace("\\", "\\\\").Replace("\n", "\\n"))), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    static class Draw
    {
        /// <summary>取得图层，没有就建。已有的图层不改颜色和打印设置，只保证看得见。</summary>
        public static ObjectId Layer(Database db, Transaction tr, string name, short color, bool plot = true)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(name))
            {
                var old = (LayerTableRecord)tr.GetObject(lt[name], OpenMode.ForRead);
                if (old.IsOff || old.IsFrozen)
                {
                    old.UpgradeOpen();
                    old.IsOff = false;
                    if (old.IsFrozen && db.Clayer != old.ObjectId) old.IsFrozen = false;
                }
                return old.ObjectId;
            }
            lt.UpgradeOpen();
            var l = new LayerTableRecord { Name = name, Color = Color.FromColorIndex(ColorMethod.ByAci, color), IsPlottable = plot };
            var id = lt.Add(l);
            tr.AddNewlyCreatedDBObject(l, true);
            return id;
        }

        public static void RegApp(Database db, Transaction tr, string app)
        {
            var rt = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rt.Has(app)) return;
            rt.UpgradeOpen();
            var r = new RegAppTableRecord { Name = app };
            rt.Add(r);
            tr.AddNewlyCreatedDBObject(r, true);
        }

        public static ObjectId Add(BlockTableRecord space, Transaction tr, Entity e, string app = null, string tag = null)
        {
            var id = space.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
            if (app != null) Tag(e, app, tag);
            return id;
        }

        /// <summary>给对象打上「哪个插件画的 + 键值」标记；对象要已可写，app 要先 RegApp。</summary>
        public static void Tag(Entity e, string app, string tag)
        {
            var s = tag ?? "";
            if (s.Length > 250) s = s.Substring(0, 250);   // 单个扩展数据字符串上限 255
            using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, app), new TypedValue((int)DxfCode.ExtendedDataAsciiString, s)))
                e.XData = rb;
        }

        /// <summary>没有标记返回 null。</summary>
        public static string TagOf(DBObject e, string app)
        {
            using (var rb = e.GetXDataForApplication(app))
            {
                if (rb == null) return null;
                var a = rb.AsArray();
                return a.Length > 1 ? Convert.ToString(a[1].Value, Args.IC) : "";
            }
        }

        /// <summary>画一张普通的 CAD 表格：第一行是表头。at 是左上角，h 是字高。</summary>
        public static ObjectId Table(Database db, Transaction tr, BlockTableRecord space, Point3d at, IList<string[]> rows, double h)
        {
            int nr = rows.Count, nc = rows.Max(r => r.Length);
            var t = new Table();
            t.SetDatabaseDefaults(db); t.TableStyle = db.Tablestyle; t.SetSize(nr, nc); t.Position = at;
            // 默认样式把第一行当标题并整行合并，先拆开，全部按数据行处理
            try { if (t.Cells[0, 0].IsMerged == true) t.UnmergeCells(t.Cells[0, 0].GetMergeRange()); } catch { }
            for (int r = 0; r < Math.Min(2, nr); r++) try { t.Rows[r].Style = "_DATA"; } catch { try { t.Rows[r].Style = "Data"; } catch { } }
            for (int c = 0; c < nc; c++) t.Columns[c].Width = h * Math.Max(3, 1.5 + rows.Max(r => c < r.Length ? (r[c] ?? "").Sum(ch => ch > 255 ? 1.05 : 0.75) : 0));
            for (int r = 0; r < nr; r++)
            {
                for (int c = 0; c < nc; c++)
                {
                    t.Cells[r, c].TextHeight = h; t.Cells[r, c].Alignment = CellAlignment.MiddleCenter;
                    if (c < rows[r].Length && !string.IsNullOrEmpty(rows[r][c])) t.Cells[r, c].TextString = EscapeMText(rows[r][c]);
                }
                t.Rows[r].Height = h * 2;
            }
            space.AppendEntity(t); tr.AddNewlyCreatedDBObject(t, true); t.GenerateLayout();
            return t.ObjectId;
        }

        /// <summary>矩形外扩 margin 的云线，弧朝外凸，每段弧长约 arc。</summary>
        public static Polyline Cloud(double x0, double y0, double x1, double y1, double margin, double arc)
        {
            x0 -= margin; y0 -= margin; x1 += margin; y1 += margin; double w = x1 - x0, h = y1 - y0; arc = Math.Max(arc, 2 * (w + h) / 200);
            int nx = Math.Max(2, (int)Math.Round(w / arc)), ny = Math.Max(2, (int)Math.Round(h / arc)), k = 0; var p = new Polyline { Closed = true };
            void Side(double ax, double ay, double bx, double by, int n) { for (int i = 0; i < n; i++) p.AddVertexAt(k++, new Point2d(ax + (bx - ax) * i / n, ay + (by - ay) * i / n), 0.5, 0, 0); }
            Side(x0, y0, x1, y0, nx); Side(x1, y0, x1, y1, ny); Side(x1, y1, x0, y1, nx); Side(x0, y1, x0, y0, ny);
            return p;
        }

        public static string EscapeMText(string s) =>
            (s ?? "").Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}").Replace("\r\n", "\n").Replace("\n", "\\P");

        /// <summary>一个对象的文字（单行、多行）；不是文字返回 null。</summary>
        public static string TextOf(Entity e)
        {
            if (e is DBText t) return t.TextString;
            if (e is MText m) { try { return m.Text.Replace("\r\n", "\n"); } catch { return m.Contents; } }
            return null;
        }
    }

    static class ViewUtil
    {
        /// <summary>切到对应的布局并把范围放到视图中间。space：null 或 Model = 模型空间。</summary>
        public static void Zoom(Document doc, string space, double x0, double y0, double x1, double y1, double factor = 1.15)
        {
            var ed = doc.Editor;
            using (doc.LockDocument())
            {
                try
                {
                    var want = string.IsNullOrEmpty(space) ? "Model" : space;
                    if (LayoutManager.Current.CurrentLayout != want) LayoutManager.Current.CurrentLayout = want;
                    if (want != "Model") ed.SwitchToPaperSpace();
                }
                catch { }
                using (var v = ed.GetCurrentView())
                {
                    var toDcs = WcsToDcs(v);
                    var ps = new[] { new Point3d(x0, y0, 0), new Point3d(x1, y0, 0), new Point3d(x1, y1, 0), new Point3d(x0, y1, 0) }.Select(p => p.TransformBy(toDcs)).ToList();
                    double ax = ps.Min(p => p.X), bx = ps.Max(p => p.X), ay = ps.Min(p => p.Y), by = ps.Max(p => p.Y);
                    var ratio = v.Height > 0 ? v.Width / v.Height : 1.6;
                    var h = Math.Max(Math.Max(by - ay, (bx - ax) / ratio), 1e-6) * factor;
                    v.CenterPoint = new Point2d((ax + bx) / 2, (ay + by) / 2);
                    v.Height = h; v.Width = h * ratio;
                    ed.SetCurrentView(v);
                }
                try { ed.UpdateScreen(); } catch { }
            }
        }

        public static Matrix3d WcsToDcs(AbstractViewTableRecord v) =>
            (Matrix3d.Rotation(-v.ViewTwist, v.ViewDirection, v.Target) * Matrix3d.Displacement(v.Target - Point3d.Origin) * Matrix3d.PlaneToWorld(v.ViewDirection)).Inverse();
    }

    /// <summary>处理一批文件时让鼠标转圈，结束自动恢复。</summary>
    sealed class Busy : IDisposable
    {
        readonly System.Windows.Forms.Cursor _old;
        public Busy(Document doc) { _old = System.Windows.Forms.Cursor.Current; if (!Ui.IsConsole) System.Windows.Forms.Cursor.Current = System.Windows.Forms.Cursors.WaitCursor; }
        public void Dispose() { if (!Ui.IsConsole) System.Windows.Forms.Cursor.Current = _old; }
    }

    static class Files
    {
        /// <summary>已有同名文件时加 (2)(3)…，不覆盖。</summary>
        public static string Free(string path)
        {
            if (!File.Exists(path)) return path;
            var d = Path.GetDirectoryName(path); var n = Path.GetFileNameWithoutExtension(path); var x = Path.GetExtension(path);
            for (int i = 2; ; i++) { var p = Path.Combine(d ?? "", $"{n}({i}){x}"); if (!File.Exists(p)) return p; }
        }

        public static string Safe(string s)
        {
            var bad = Path.GetInvalidFileNameChars().Concat("<>:\"/\\|?*").ToArray();
            s = new string((s ?? "").Select(c => bad.Contains(c) || c < 32 ? '_' : c).ToArray()).Trim().TrimEnd('.');
            return s.Length > 120 ? s.Substring(0, 120).Trim() : s;
        }

        public static void Reveal(string path) { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } }
    }
}
