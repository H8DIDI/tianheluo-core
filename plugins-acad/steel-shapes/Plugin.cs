// 天河落 · 型钢与机械零件（steel-shapes）
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.SteelShapes
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "steel-shapes"; protected override string Name => "型钢与机械零件"; protected override string Note => "按公称尺寸画的示意图，加工前请按现行标准核对。做完可以按 Ctrl+Z 撤销。试用版。";
        protected override void Define()
        {
            Sketch Sec(Vals v) { bool std = v.I("k") == 0 && v.I("std") > 0; var z = std ? ShapeRules.H[v.I("std") - 1] : new[] { v.N("h"), v.N("b"), v.N("t1"), v.N("t2") }; return ShapeRules.DrawSection(v.I("k"), z[0], z[1], z[2], z[3], v.N("r"), v.N("len"), v.B("dim"), v.B("tab")); } Sketch Bo(Vals v) => ShapeRules.DrawBolt(ShapeRules.Bolt[v.I("m")], v.N("g"), v.N("len"), v.B("nut")); Sketch Fl(Vals v) => ShapeRules.DrawFlange(v.N("D"), v.N("K"), v.I("n"), v.N("L"), v.N("C"), v.N("bore"), v.N("neck"), v.B("dim")); Sketch Ge(Vals v) => ShapeRules.DrawGear(v.N("m"), v.I("z"), v.N("a"), v.N("x"), v.N("bore"), v.N("key")); Sketch Sp(Vals v) => ShapeRules.DrawSpring(v.N("d"), v.N("D"), v.N("n"), v.N("H")); Sketch Sh(Vals v) => ShapeRules.DrawShaft(v.Rows("s"), v.N("c"));
            bool H(Vals v) => v.I("k") == 0 && v.I("std") > 0;
            Add("section", "型钢截面", "画截面和侧视，附面积、重量、惯性矩。重量按 7850 kg/m³。", v => Place(Sec(v), "型钢")).Choice("k", "种类", ShapeRules.Kinds).Choice("std", "常用规格", new[] { "自己填尺寸" }.Concat(ShapeRules.H.Select(x => $"HN/HW {x[0]}×{x[1]}×{x[2]}×{x[3]}")).ToArray(), 9).If(v => v.I("k") == 0).Num("h", "高 或 外径", 300, 1).If(v => !H(v)).Num("b", "宽", 150, 1).If(v => !H(v) && v.I("k") != 5 && v.I("k") != 6).Num("t1", "腹板厚、壁厚", 6.5, 0.1).If(v => !H(v) && v.I("k") < 6).Num("t2", "翼缘厚", 9, 0.1).If(v => !H(v) && (v.I("k") == 0 || v.I("k") == 1 || v.I("k") == 3)).Num("r", "内圆角", 13, 0).If(v => v.I("k") < 5).Num("len", "侧视长度", 600, 0, 1e6, "0 = 不画").Bool("dim", "标尺寸", true).Bool("tab", "附截面特性表", true).Preview(Sec);
            Add("bolt", "螺栓连接", "六角头螺栓、平垫圈、螺母，侧视加端视。", v => Place(Bo(v), "螺栓")).Choice("m", "规格", ShapeRules.Bolt.Select(x => "M" + x[0]).ToArray(), 4).Num("g", "被夹住的总厚", 30, 1).Num("len", "螺栓长", 0, 0, 2000, "0 = 自动").Bool("nut", "带螺母", true).Preview(Bo);
            Add("flange", "法兰", "填标准里查到的尺寸，画正视和剖视。", v => Place(Fl(v), "法兰")).Num("D", "外径 D", 220, 1).Num("K", "螺栓孔中心圆 K", 180, 1).Num("n", "孔数", 8, 2, 200).Num("L", "孔径", 18, 1).Num("C", "厚", 20, 1).Num("bore", "内孔", 110, 1).Num("neck", "颈长", 32, 0, 1e5, "0 = 平焊法兰").Bool("dim", "标尺寸", true).Preview(Fl);
            Add("gear", "齿轮", "渐开线直齿轮，齿形按公式算，附参数表。没有画根切。", v => Place(Ge(v), "齿轮")).Num("m", "模数", 3, 0.1).Num("z", "齿数", 24, 6, 300).Num("a", "压力角 °", 20, 10, 30).Num("x", "变位系数", 0, -1, 1).Num("bore", "轴孔直径", 25, 0).Num("key", "键槽宽", 8, 0, 1000, "0 = 没有").Preview(Ge);
            Add("spring", "压缩弹簧", "两端并紧磨平的圆柱弹簧外形，附展开长度。", v => Place(Sp(v), "弹簧")).Num("d", "丝径", 4, 0.1).Num("D", "中径", 32, 1).Num("n", "有效圈数", 6, 1, 100).Num("H", "自由高", 80, 1).Preview(Sp);
            Add("shaft", "阶梯轴", "一行一段：直径,长度,键槽宽×键槽长（没有键槽就不写）。", v => Place(Sh(v), "轴")).Memo("s", "各段", "30,40\n40,60,12×45\n50,20\n40,50\n30,35,8×25", 7).Num("c", "两端倒角", 2, 0).Preview(Sh);
        }
    }
}
