// 天河落 · 图层标准化：读写图层。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;

namespace Thl.Acad.Layers
{
    static class LayerIO
    {
        static string ColorText(Color c) => c.IsByColor ? $"{c.Red},{c.Green},{c.Blue}" : c.ColorIndex.ToString(Args.IC);
        static Color ToColor(string s) { var p = s.Split(','); return p.Length == 3 ? Color.FromRgb(byte.Parse(p[0]), byte.Parse(p[1]), byte.Parse(p[2])) : Color.FromColorIndex(ColorMethod.ByAci, short.Parse(s)); }

        /// <summary>自己的图层（不含外部参照带来的）。</summary>
        public static List<LayerDef> Read(Database db, Transaction tr)
        {
            var n = new Dictionary<ObjectId, int>();
            foreach (var e in Entities(db, tr, true)) n[e.LayerId] = (n.TryGetValue(e.LayerId, out var k) ? k : 0) + 1;
            var res = new List<LayerDef>();
            foreach (ObjectId id in (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead))
            {
                var l = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead); if (l.IsDependent) continue;
                res.Add(new LayerDef { Name = l.Name, Color = ColorText(l.Color), Linetype = ((LinetypeTableRecord)tr.GetObject(l.LinetypeObjectId, OpenMode.ForRead)).Name, Weight = LayerRules.Weight((int)l.LineWeight), Plot = l.IsPlottable ? "是" : "否", Desc = l.Description ?? "", Count = n.TryGetValue(id, out var c) ? c : 0, Ref = id });
            }
            return res.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>所有布局和图块里的对象，连同图块属性。外部参照里面的不算。</summary>
        public static IEnumerable<Entity> Entities(Database db, Transaction tr, bool blocks)
        {
            foreach (ObjectId bid in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
            {
                var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead); if (b.IsFromExternalReference || b.IsDependent || !blocks && !b.IsLayout) continue;
                foreach (ObjectId id in b)
                {
                    if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue;
                    yield return e;
                    if (e is BlockReference r) foreach (ObjectId a in r.AttributeCollection) if (!a.IsNull && !a.IsErased && tr.GetObject(a, OpenMode.ForRead) is Entity x) yield return x;
                }
            }
        }

        static ObjectId Linetype(Database db, Transaction tr, string name)
        {
            var t = (LinetypeTable)tr.GetObject(db.LinetypeTableId, OpenMode.ForRead); if (t.Has(name)) return t[name];
            foreach (var f in new[] { "acadiso.lin", "acad.lin" }) { try { db.LoadLineTypeFile(name, f); } catch { } if (t.Has(name)) return t[name]; }
            return ObjectId.Null;
        }

        public static void Apply(Database db, Transaction tr, List<Step> steps, List<string> bad)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead); var move = new Dictionary<ObjectId, ObjectId>();
            foreach (var s in steps.Where(s => s.Act == Act.Props || s.Act == Act.Rename))
            {
                var l = (LayerTableRecord)tr.GetObject(lt[s.From.Name], OpenMode.ForWrite);
                if (s.Act == Act.Rename) l.Name = s.To.Name;
                foreach (var (what, _, now) in s.Props)
                    switch (what)
                    {
                        case "颜色": l.Color = ToColor(now); break;
                        case "线型": var id = Linetype(db, tr, now); if (id.IsNull) bad.Add($"{l.Name}：找不到线型 {now}，没改线型"); else l.LinetypeObjectId = id; break;
                        case "线宽": l.LineWeight = now == "默认" ? LineWeight.ByLineWeightDefault : (LineWeight)(int)Math.Round(double.Parse(now, Args.IC) * 100); break;
                        case "打印": try { l.IsPlottable = now == "是"; } catch { bad.Add($"{l.Name}：这个图层不能改打印"); } break;
                        case "说明": l.Description = now; break;
                    }
            }
            foreach (var s in steps.Where(s => s.Act == Act.Merge))
            {
                if (!lt.Has(s.To.Name)) { bad.Add($"{s.From.Name}：要并入的「{s.To.Name}」没有建出来，没动"); continue; }     // 对应的改名那一行被取消勾选了
                move[lt[s.From.Name]] = lt[s.To.Name];
            }
            if (move.Count == 0) return;
            foreach (var e in Entities(db, tr, true).ToList()) if (move.TryGetValue(e.LayerId, out var to)) ((Entity)tr.GetObject(e.ObjectId, OpenMode.ForWrite, false, true)).LayerId = to;
            if (move.TryGetValue(db.Clayer, out var cur)) { var c = (LayerTableRecord)tr.GetObject(cur, OpenMode.ForRead); db.Clayer = c.IsFrozen ? db.LayerZero : cur; }
            // 空了的旧图层删掉；还有别的东西在用就留着
            var ids = new ObjectIdCollection(move.Keys.ToArray()); db.Purge(ids);
            foreach (ObjectId id in ids) tr.GetObject(id, OpenMode.ForWrite).Erase();
            foreach (var id in move.Keys) if (!id.IsErased) bad.Add($"{((LayerTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name}：对象已经挪走，图层还被别处用着，没删");
        }

        /// <summary>颜色、线型、线宽改成随图层。随图块的不动。返回改了多少个对象。</summary>
        public static int ByLayer(Transaction tr, IEnumerable<Entity> es, bool color, bool ltype, bool weight, bool test)
        {
            int n = 0;
            foreach (var e in es.ToList())
            {
                bool c = color && !e.Color.IsByLayer && !e.Color.IsByBlock, t = ltype && !e.Linetype.Equals("ByLayer", StringComparison.OrdinalIgnoreCase) && !e.Linetype.Equals("ByBlock", StringComparison.OrdinalIgnoreCase), w = weight && e.LineWeight != LineWeight.ByLayer && e.LineWeight != LineWeight.ByBlock;
                if (!c && !t && !w) continue;
                n++; if (test) continue;
                var x = (Entity)tr.GetObject(e.ObjectId, OpenMode.ForWrite, false, true);
                if (c) x.Color = Color.FromColorIndex(ColorMethod.ByLayer, 256); if (t) x.LinetypeId = x.Database.ByLayerLinetype; if (w) x.LineWeight = LineWeight.ByLayer;
            }
            return n;
        }
    }
}
