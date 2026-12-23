// 天河落 · 钣金展开（unfold）
using System.Linq;

namespace Thl.Acad.Unfold
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "unfold"; protected override string Name => "钣金展开"; protected override string Note => "按板厚中心尺寸展开，没留咬口和焊缝余量。下料前先做一个样。试用版。";
        protected override void Define()
        {
            Sketch A(Vals v) => UnfoldRules.Elbow(v.N("D"), v.N("t"), v.N("R"), v.N("a"), v.I("n"), v.N("s"), v.I("q")); Sketch B(Vals v) => UnfoldRules.Cone(v.N("D1"), v.N("D2"), v.N("h"), v.N("t")); Sketch C(Vals v) => UnfoldRules.SquareRound(v.N("a"), v.N("b"), v.N("d"), v.N("h"), v.N("ex"), v.N("ey"), v.N("t"), v.I("q")); Sketch D(Vals v) => UnfoldRules.Offset(v.N("D1"), v.N("D2"), v.N("h"), v.N("ex"), v.N("t"), v.I("q")); Sketch E(Vals v) => UnfoldRules.Tee(v.N("D"), v.N("d"), v.N("a"), v.N("t"), v.N("tb"), v.N("len"), v.I("q")); Sketch F(Vals v) => UnfoldRules.Miter(v.N("D"), v.N("t"), v.N("len"), v.N("a"), v.I("q")); Sketch G(Vals v) => UnfoldRules.Screw(v.N("D"), v.N("d"), v.N("P")); Sketch H(Vals v) => UnfoldRules.DrawBend(v.Nums("s"), v.Nums("a"), v.N("t"), v.N("r"), v.N("k"), v.N("w"));
            Add("elbow", "圆管弯头（虾米弯）", "分节焊接弯头，画端节和中节。", v => Place(A(v), "弯头展开")).Num("D", "外径", 325, 1).Num("t", "壁厚", 8, 0).Num("R", "弯曲半径", 500, 1).Num("a", "角度 °", 90, 5, 180).Num("n", "节数", 4, 2, 30, "含两个端节").Num("s", "端节直段", 0, 0).Num("q", "等分数", 24, 8, 360).Preview(A);
            Add("cone", "圆锥台、大小头", "同心的，展开成扇形。", v => Place(B(v), "圆锥台展开")).Num("D1", "大口外径", 600, 0.1).Num("D2", "小口外径", 300, 0).Num("h", "高", 400, 1).Num("t", "板厚", 6, 0).Preview(B);
            Add("sq", "方圆头（天圆地方）", "方口在下，圆口在上，可以偏心。", v => Place(C(v), "方圆头展开")).Num("a", "方口长", 600, 1).Num("b", "方口宽", 400, 1).Num("d", "圆口外径", 300, 1).Num("h", "高", 350, 1).Num("ex", "圆心偏 X", 0).Num("ey", "圆心偏 Y", 0).Num("t", "板厚", 1, 0).Num("q", "每个角分几份", 6, 3, 60).Preview(C);
            Add("off", "偏心异径管", "两个圆口平行、中心错开。", v => Place(D(v), "偏心异径管展开")).Num("D1", "下口外径", 400, 1).Num("D2", "上口外径", 250, 1).Num("h", "高", 400, 1).Num("ex", "中心偏多少", 75).Num("t", "板厚", 4, 0).Num("q", "等分数", 36, 12, 360).Preview(D);
            Add("tee", "圆管三通、斜插管", "支管插到主管外壁，画支管展开和主管开孔。", v => Place(E(v), "三通展开")).Num("D", "主管外径", 426, 1).Num("t", "主管壁厚", 8, 0).Num("d", "支管外径", 273, 1).Num("tb", "支管壁厚", 6, 0).Num("a", "夹角 °", 60, 30, 90).Num("len", "支管长", 600, 1, 1e6, "到主管中心").Num("q", "等分数", 24, 8, 360).Preview(E);
            Add("miter", "斜截圆管", "一头平、一头斜切。", v => Place(F(v), "斜截圆管展开")).Num("D", "外径", 219, 1).Num("t", "壁厚", 6, 0).Num("len", "中心线长", 500, 1).Num("a", "斜切角 °", 45, 0, 80, "0 是平切").Num("q", "等分数", 24, 8, 360).Preview(F);
            Add("screw", "螺旋叶片", "绞龙叶片一个导程的下料圆环。", v => Place(G(v), "螺旋叶片展开")).Num("D", "外径", 300, 1).Num("d", "内径", 89, 1).Num("P", "导程", 240, 1).Preview(G);
            Add("bend", "折弯件", "边长量外皮，折弯角是转过的角度，直角写 90。", v => Place(H(v), "折弯件展开")).Text("s", "各边外尺寸", "20,60,200,60,20").Text("a", "各折弯角 °", "90,90,90,90").Num("t", "板厚", 2, 0.1).Num("r", "内圆角半径", 2, 0).Num("k", "K 因子", 0.4, 0, 0.5).Num("w", "件宽", 300, 1).Preview(H);
        }
    }
}
