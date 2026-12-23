namespace KaifaTools.PrecastRate;

/// <summary>装配率评分：GB/T 51129-2017 表 4.0.1。</summary>
internal static class RateMath
{
    /// <summary>name 项目，lo hi 比例区间 %，a b 对应分值；lo = hi 表示达到就给 a 分。</summary>
    internal sealed class Item { public string Part = "", Name = "", Key = ""; public double Lo, Hi, A, B; }
    public static readonly Item[] Items =
    {
        new Item { Part = "主体结构", Name = "柱、支撑、承重墙、延性墙板等竖向构件", Key = "q1a", Lo = 35, Hi = 80, A = 20, B = 30 }, new Item { Part = "主体结构", Name = "梁、板、楼梯、阳台、空调板等构件", Key = "q1b", Lo = 70, Hi = 80, A = 10, B = 20 },
        new Item { Part = "围护墙和内隔墙", Name = "非承重围护墙非砌筑", Key = "q2a", Lo = 80, Hi = 80, A = 5, B = 5 }, new Item { Part = "围护墙和内隔墙", Name = "围护墙与保温、隔热、装饰一体化", Key = "q2b", Lo = 50, Hi = 80, A = 2, B = 5 }, new Item { Part = "围护墙和内隔墙", Name = "内隔墙非砌筑", Key = "q2c", Lo = 50, Hi = 50, A = 5, B = 5 }, new Item { Part = "围护墙和内隔墙", Name = "内隔墙与管线、装修一体化", Key = "q2d", Lo = 50, Hi = 80, A = 2, B = 5 },
        new Item { Part = "装修和设备管线", Name = "全装修", Key = "q3", Lo = 100, Hi = 100, A = 6, B = 6 }, new Item { Part = "装修和设备管线", Name = "干式工法楼面、地面", Key = "q3a", Lo = 70, Hi = 70, A = 6, B = 6 }, new Item { Part = "装修和设备管线", Name = "集成厨房", Key = "q3b", Lo = 70, Hi = 90, A = 3, B = 6 }, new Item { Part = "装修和设备管线", Name = "集成卫生间", Key = "q3c", Lo = 70, Hi = 90, A = 3, B = 6 }, new Item { Part = "装修和设备管线", Name = "管线分离", Key = "q3d", Lo = 50, Hi = 70, A = 4, B = 6 }
    };
    /// <summary>比例（%）对应的分，区间内按线性内插，低于下限 0 分。</summary>
    public static double Score(Item i, double q) => q < i.Lo - 1e-9 ? 0 : q >= i.Hi ? i.B : i.A + (i.B - i.A) * (q - i.Lo) / (i.Hi - i.Lo);
    /// <summary>装配率 %：P = (Q1 + Q2 + Q3) / (100 − Q4)。miss 是项目里没有的评价项（不参评，扣掉它的满分）。</summary>
    public static double Rate(IEnumerable<(Item I, double Q, bool Miss)> l) { double s = l.Where(x => !x.Miss).Sum(x => Score(x.I, x.Q)), q4 = l.Where(x => x.Miss).Sum(x => x.I.B); return s / (100 - q4) * 100; }
    public static string Grade(double p) => p >= 91 ? "AAA 级" : p >= 76 ? "AA 级" : p >= 60 ? "A 级" : "没达到 60%";
}
