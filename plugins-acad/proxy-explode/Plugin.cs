// 天河落 · 天正图转普通图（proxy-explode）：把天正等专业软件的自定义对象、代理对象炸成线、文字、标注。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;

namespace Thl.Acad.ProxyExplode
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "proxy-explode"; protected override string Name => "天正图转普通图";
        protected override string Note => "转完就不能再用天正编辑这些墙、门窗了，请先留好原图。";

        /// <summary>自定义对象：没装对应软件时是代理对象；装了天正时类名以 TCH、TDb 开头。</summary>
        static bool Custom(Entity e, out string name) { if (e is ProxyEntity p) { name = p.OriginalDxfName.Length > 0 ? p.OriginalDxfName : p.OriginalClassName; return true; } var c = e.GetRXClass(); name = c.DxfName ?? c.Name; return name.StartsWith("TCH", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("TDb", StringComparison.Ordinal); }
        static string Cn(string s) { foreach (var (k, v) in new[] { ("WALL", "墙"), ("OPENING", "门窗"), ("COLUMN", "柱"), ("DIMENSION", "标注"), ("ELEVATION", "标高"), ("AXIS", "轴号"), ("TEXT", "文字"), ("ARROW", "箭头"), ("STAIR", "楼梯"), ("SPACE", "房间"), ("ROOM", "房间"), ("PIPE", "管线"), ("EQUIPMENT", "设备"), ("DRAWINGNAME", "图名"), ("INDEX", "索引"), ("SYMB", "符号"), ("SLAB", "楼板"), ("ROOF", "屋顶") }) if (s.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return v; return ""; }

        static IEnumerable<BlockTableRecord> Spaces(Database db, Transaction tr, bool blocks) => ((BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead)).Cast<ObjectId>().Select(i => (BlockTableRecord)tr.GetObject(i, OpenMode.ForRead)).Where(b => !b.IsFromExternalReference && !b.IsDependent && (b.IsLayout || blocks));

        sealed class Sum { public int Ok, Made; public readonly Dictionary<string, int> Bad = new Dictionary<string, int>(); public readonly List<ObjectId> Left = new List<ObjectId>(); }

        static void Run(Database db, Transaction tr, IEnumerable<(BlockTableRecord B, ObjectId Id)> what, Sum s, bool keepLayer)
        {
            foreach (var (b, id) in what)
            {
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead); if (!Custom(e, out var nm)) continue; var lt = (LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead); bool lk = lt.IsLocked; if (lk) { lt.UpgradeOpen(); lt.IsLocked = false; }
                try
                {
                    var o = Burst(e, 0); if (o.Count == 0) throw new InvalidOperationException(); if (!b.IsWriteEnabled) b.UpgradeOpen(); foreach (var q in o) { if (q.LayerId.IsNull || q.Layer == "0" && keepLayer) q.LayerId = e.LayerId; b.AppendEntity(q); tr.AddNewlyCreatedDBObject(q, true); s.Made++; }
                    e.UpgradeOpen(); e.Erase(); s.Ok++;
                }
                catch (Exception x) when (x is Autodesk.AutoCAD.Runtime.Exception || x is InvalidOperationException) { s.Bad.TryGetValue(nm, out int n); s.Bad[nm] = n + 1; s.Left.Add(id); }
                finally { if (lk) lt.IsLocked = true; }
            }
        }
        /// <summary>一直炸到没有自定义对象为止。</summary>
        static List<Entity> Burst(Entity e, int depth) { var c = new DBObjectCollection(); e.Explode(c); var r = new List<Entity>(); foreach (DBObject d in c) { if (!(d is Entity q)) { d.Dispose(); continue; } if (depth < 6 && Custom(q, out _)) try { r.AddRange(Burst(q, depth + 1)); q.Dispose(); continue; } catch (Autodesk.AutoCAD.Runtime.Exception) { } r.Add(q); } return r; }
        static string Say(Sum s) => $"转了 {s.Ok} 个对象，变成 {s.Made} 个普通图形。" + (s.Bad.Count > 0 ? $"\n还有 {s.Bad.Values.Sum()} 个没转成：" + string.Join("、", s.Bad.Select(b => (Cn(b.Key) + " " + b.Key).Trim() + "×" + b.Value)) + "\n这些对象没带图形，要装天正插件（官网免费）再转一次。" : "");

        protected override void Define()
        {
            Add("list", "看看有多少", "数一数图里的天正对象和代理对象，按种类列出来。", v => { var g = new Dictionary<string, int>(); int no = 0; using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) foreach (var b in Spaces(Db, tr, true)) foreach (ObjectId id in b) if (tr.GetObject(id, OpenMode.ForRead) is Entity e && Custom(e, out var n)) { g.TryGetValue(n, out int k); g[n] = k + 1; if (e is ProxyEntity p && p.GraphicsMetafileType == GraphicsMetafileType.NoMetafile) no++; } if (g.Count == 0) return "这张图里没有天正对象，也没有代理对象。"; var rows = new List<string[]> { new[] { "对象类名", "大概是", "数量" } }; rows.AddRange(g.OrderByDescending(x => x.Value).Select(x => new[] { x.Key, Cn(x.Key), x.Value.ToString() })); return (no > 0 ? $"有 {no} 个没带图形，不装天正转不了。\n" : "") + Table(v, "自定义对象", rows); }).Out();
            Add("here", "转当前图", "天正的墙、门窗、标注、轴号等变成普通的线、文字、图块。能撤销。", v =>
            {
                var s = new Sum(); var ids = v.I("r") == 1 ? new HashSet<ObjectId>(Pick("选要转的对象")) : null; var r = Tx((tr, sp) => { var l = ids != null ? ids.Select(i => (sp, i)).ToList() : Spaces(Db, tr, v.B("b")).ToList().SelectMany(b => b.Cast<ObjectId>().ToList().Select(i => (b, i))).ToList(); Run(Db, tr, l, s, v.B("k")); return ""; });
                // 接口炸不开的，再用命令炸一次（只管当前空间里的）
                if (s.Left.Count > 0 && !Ui.IsConsole) { List<ObjectId> cur; using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) cur = s.Left.Where(i => !i.IsErased && tr.GetObject(i, OpenMode.ForRead).OwnerId == Db.CurrentSpaceId).ToList(); if (cur.Count > 0) try { Ed.SetImpliedSelection(cur.ToArray()); Ed.Command("_.EXPLODE"); int n = cur.Count(i => i.IsErased); s.Ok += n; Set.Log($"命令炸开 {n}/{cur.Count}"); if (n == s.Left.Count) s.Bad.Clear(); else if (n > 0) r = $"\n上面没转成的里，用炸开命令又转了 {n} 个。"; } catch (Autodesk.AutoCAD.Runtime.Exception x) { Set.Log("EXPLODE " + x.Message); } }
                return s.Ok + s.Left.Count == 0 ? "没有要转的对象。" : Say(s) + r;
            }).Choice("r", "范围", new[] { "整张图（模型和所有布局）", "框选" }).Bool("b", "图块里面的也转", true).Bool("k", "炸出来在 0 层的放回原图层", true);
            Add("many", "转一批图", "一次转很多张，默认存到新文件夹，原图不动。发给没装天正的单位很方便。", v =>
            {
                var fs = v.Lines("f").Where(x => File.Exists(x) && x.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)).ToArray(); if (fs.Length == 0) throw new ToolMsg("没有 DWG 文件。"); var o = new BatchOut(fs, "转普通图", v.B("ip")); var rows = new List<string[]> { new[] { "图纸", "转了", "没转成", "说明" } };
                foreach (var f in fs) try { var bz = o.Busy(f); if (bz != null) { rows.Add(new[] { Path.GetFileName(f), "", "", bz }); continue; } using (var d = new SideDb(f, true)) { var s = new Sum(); using (var tr = d.Db.TransactionManager.StartTransaction()) { Run(d.Db, tr, Spaces(d.Db, tr, true).ToList().SelectMany(b => b.Cast<ObjectId>().ToList().Select(i => (b, i))).ToList(), s, true); tr.Commit(); } if (s.Ok > 0) o.Save(d.Db, f); rows.Add(new[] { Path.GetFileName(f), s.Ok.ToString(), s.Left.Count.ToString(), s.Ok == 0 && s.Left.Count == 0 ? "没有天正对象，没另存" : s.Left.Count > 0 ? string.Join("、", s.Bad.Select(b => b.Key + "×" + b.Value)) : "" }); } } catch (Exception x) { rows.Add(new[] { Path.GetFileName(f), "", "", "打不开：" + x.Message }); }
                Directory.CreateDirectory(o.OutDir); XlsxLite.Write(Path.Combine(o.OutDir, "转换结果.xlsx"), Sheet("结果", rows)); if (!Quiet) Files.Reveal(Path.Combine(o.OutDir, "转换结果.xlsx")); return $"{fs.Length} 张处理完，结果表在：\n{o.OutDir}";
            }).Files("f", "图纸", "CAD 图纸|*.dwg").Bool("ip", "直接改原图（先备份）", false);
        }
    }
}
