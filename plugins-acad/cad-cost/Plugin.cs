// 天河落 · 图上算量套价（cad-cost）
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using KaifaTools.QuotaPrice;

namespace Thl.Acad.CadCost
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "cad-cost"; protected override string Name => "图上算量套价"; protected override string Note => "单价要自己填，结果要造价人员复核。";
        static string F(double v, int d = 2) => Math.Round(v, d).ToString("0." + new string('#', d), Args.IC); static double M(Vals v) => new[] { .001, 1, .01 }[v.I("u")];
        const string Sample = "# 编号,名称,单位,从哪算,怎么算,单价（或 人工费,材料费,机械费）\nA1,砌体墙 200 厚,m³,图层:WALL*,长度*3*0.2,620\nA2,楼地面铺砖,m²,图层:地面|FLOOR,面积*1.02,45,110,2\nB1,单开门,樘,图块:M0921*,个数,980";

        static List<Rule> Rules(Vals v) => CostRules.Read(v.I("src") == 0 ? v.Rows("m") : Excel(v.S("f"), 8, 0));
        static Act R(Act a) => a.Choice("src", "算量规则", new[] { "下面写", "Excel 第一张表" }).Memo("m", "一行一条：编号,名称,单位,从哪算,怎么算,单价", Sample, 8, "长度、面积按米算。图层、图块名可以用 *，多个用 | 隔开").If(v => v.I("src") == 0).Open("f", "Excel，列和上面一样", "Excel|*.xlsx;*.xlsm;*.csv").If(v => v.I("src") == 1).Choice("u", "图纸单位", new[] { "毫米", "米", "厘米" });

        List<Got> Read(Vals v, out Dictionary<ObjectId, Got> by)
        {
            var ids = Quiet || v.I("r") == 1 ? null : Pick("选要算的范围"); double m = M(v); var o = new Dictionary<ObjectId, Got>(); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) foreach (ObjectId id in ids ?? ((BlockTableRecord)tr.GetObject(Db.CurrentSpaceId, OpenMode.ForRead)).Cast<ObjectId>().ToArray())
            {
                if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue; var g = new Got { Layer = e.Layer }; if (e is BlockReference b) { g.Block = ((BlockTableRecord)tr.GetObject(b.IsDynamicBlock ? b.DynamicBlockTableRecord : b.BlockTableRecord, OpenMode.ForRead)).Name; if (g.Block.Contains("|")) g.Block = g.Block.Substring(g.Block.IndexOf('|') + 1); }
                else if (e is Hatch h) { try { g.A = Math.Abs(h.Area) * m * m; } catch (Autodesk.AutoCAD.Runtime.Exception) { continue; } }
                else if (e is Curve c && !(e is Ray) && !(e is Xline)) { g.L = Math.Abs(c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam)) * m; g.Closed = c.Closed; if (c.Closed) try { g.A = Math.Abs(c.Area) * m * m; } catch (Autodesk.AutoCAD.Runtime.Exception) { } } else if (!(e is DBPoint)) continue; o[id] = g;
            }
            by = o; return o.Values.ToList();
        }

        protected override void Define()
        {
            R(Add("boq", "算工程量、套单价", "按图层和图块名统计长度、面积、个数，套上自己的单价，出工程量计价表。", v =>
            {
                var rs = Rules(v); var got = Read(v, out _); var rows = new List<string[]> { new[] { "编号", "名称", "单位", "工程量", "单价", "合价", "对象数" } }; double lab = 0, mat = 0, mac = 0; var none = new List<string>(); foreach (var r in rs) { var (q, n) = CostRules.Take(r, got); if (n == 0) none.Add(r.Code + " " + r.Name); rows.Add(new[] { r.Code, r.Name, r.Unit, F(q, v.I("dg")), F(r.Price), F(Math.Round(q, v.I("dg")) * r.Price), n.ToString() }); q = Math.Round(q, v.I("dg")); lab += q * r.Lab; mat += q * r.Mat; mac += q * r.Mac; } rows.Add(new[] { "", "合计", "", "", "", F(lab + mat + mac), "" });
                if (v.B("fee")) foreach (var (n, x) in PriceMath.Fees(lab, mat, mac, v.N("mg"), v.N("pf"), v.N("gf"), v.N("ms"), v.N("tax")).Skip(3)) rows.Add(new[] { "", n, "", "", "", F(x), "" }); return (none.Count > 0 ? "图上没找到，工程量是 0：" + string.Join("、", none) + "\n" : "") + Table(v, "工程量计价表", rows);
            })).Choice("r", "范围", new[] { "框选", "整个当前空间" }).Num("dg", "工程量小数位", 2, 0, 6).Bool("fee", "再算管理费、利润、规费、税金", false).Num("ms", "措施费 %", 5, 0, 100, "按人材机合计").If(v => v.B("fee")).Num("mg", "管理费 %", 15, 0, 200, "按人工加机械").If(v => v.B("fee")).Num("pf", "利润 %", 8, 0, 200, "按人工加机械").If(v => v.B("fee")).Num("gf", "规费 %", 20, 0, 200, "按人工费").If(v => v.B("fee")).Num("tax", "税金 %", 9, 0, 100).If(v => v.B("fee")).Out(250)
                .Preview(v => { var g = new[] { new Got { Layer = "WALL", L = 86.4 }, new Got { Layer = "地面", A = 212.5 }, new Got { Layer = "0", Block = "M0921" }, new Got { Layer = "0", Block = "M0921" } }; return TablePic(new[] { new[] { "编号", "名称", "单位", "工程量", "合价" } }.Concat(Rules(v).Select(r => { var q = CostRules.Take(r, g).Q; return new[] { r.Code, r.Name, r.Unit, F(q), F(q * r.Price) }; })).ToList()); });
            R(Add("left", "查漏算、重复算", "对照规则，列出哪些图层、图块没有算到，哪些被算了两遍。", v =>
            {
                var rs = Rules(v); var got = Read(v, out _); var rows = new List<string[]> { new[] { "图层或图块", "对象数", "长度 m", "面积 m²", "情况" } }; foreach (var g in got.GroupBy(x => x.Block.Length > 0 ? "图块:" + x.Block : "图层:" + x.Layer).OrderBy(g => g.Key)) { var hit = rs.Where(r => CostRules.Take(r, g).N > 0).Select(r => r.Code).ToList(); if (hit.Count == 1) continue; rows.Add(new[] { g.Key, g.Count().ToString(), F(g.Sum(x => x.L)), F(g.Sum(x => x.A)), hit.Count == 0 ? "没有算" : "算了几遍：" + string.Join("、", hit) }); }
                return rows.Count == 1 ? "全都算到了，也没有重复。" : Table(v, "漏算重算", rows);
            })).Choice("r", "范围", new[] { "框选", "整个当前空间" }).Out(250);
            Add("fee", "只算取费", "已经有人工、材料、机械费时，直接算到工程造价。", v => Table(v, "工程取费表", Fee(v))).Num("a", "人工费", 100000, 0).Num("b", "材料费", 300000, 0).Num("c", "机械费", 50000, 0).Num("ms", "措施费 %", 5, 0, 100, "按人材机合计").Num("mg", "管理费 %", 15, 0, 200, "按人工加机械").Num("pf", "利润 %", 8, 0, 200, "按人工加机械").Num("gf", "规费 %", 20, 0, 200, "按人工费").Num("tax", "税金 %", 9, 0, 100).Out(250).Preview(v => TablePic(Fee(v)));
        }
        static List<string[]> Fee(Vals v) => new[] { new[] { "费用", "金额" } }.Concat(PriceMath.Fees(v.N("a"), v.N("b"), v.N("c"), v.N("mg"), v.N("pf"), v.N("gf"), v.N("ms"), v.N("tax")).Select(x => new[] { x.Name, F(x.V) })).ToList();
    }
}
