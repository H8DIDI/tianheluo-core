using KaifaTools.MepOpening;

int fail = 0;
void Check(string name, bool ok, object? got = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  得到：" + got)); if (!ok) fail++; }
bool Near(double a, double b, double e = 0.01) => Math.Abs(a - b) < e;

// ───────────── 开洞与套管 ─────────────
{
    Check("套管 DN100 管选 DN150", OpeningMath.PickSleeve(114.3, 10).Dn == 150, OpeningMath.PickSleeve(114.3, 10));
    Check("套管 DN50 管选 DN80", OpeningMath.PickSleeve(60.3, 10).Dn == 80);
    var big = OpeningMath.PickSleeve(820, 25);
    Check("套管 超大管按实际尺寸", big.Dn == 0 && Near(big.Od, 890), big);
    Check("取整", OpeningMath.RoundUp(168.3, 10) == 170 && OpeningMath.RoundUp(170, 10) == 170 && OpeningMath.RoundUp(170.0000001, 10) == 170);

    V3 X = new(1, 0, 0), Y = new(0, 1, 0), Z = new(0, 0, 1);
    // 沿 Y 方向的风管 500×300 垂直穿过沿 X 方向的墙
    var sec = OpeningMath.Section(false, 500, 300, X, Z);
    Check("垂直穿墙", OpeningMath.Footprint(new V3(1000, 0, 3000), new V3(1000, 200, 3000), sec, X, Z, 0.34, out var b)
        && Near(b.U0, 750) && Near(b.U1, 1250) && Near(b.V0, 2850) && Near(b.V1, 3150), (b.U0, b.U1, b.V0, b.V1));
    // 平面里斜 45° 穿 200 厚墙：宽 = 500/cos45 + 200
    V3 t = new V3(1, 1, 0).Unit(), side = new V3(1, -1, 0).Unit();
    OpeningMath.Footprint(new V3(0, 0, 3000), new V3(200, 200, 3000), OpeningMath.Section(false, 500, 300, side, Z), X, Z, 0.34, out var d);
    Check("斜穿墙变宽", Near(d.Width, 500 * Math.Sqrt(2) + 200) && Near(d.Height, 300), (d.Width, d.Height));
    Check("贴着墙走的不算", !OpeningMath.Footprint(new V3(0, 0, 0), new V3(5000, 100, 0), sec, X, Z, 0.34, out _));
    // 圆的外切多边形不能比圆小
    OpeningMath.Footprint(new V3(0, 0, 0), new V3(0, 200, 0), OpeningMath.Section(true, 100, 100, X, Z), X, Z, 0.34, out var r);
    Check("圆截面不小于直径", r.Width >= 100 && r.Width < 103, r.Width);
    var g = OpeningMath.Grow(b, 50, 10);
    Check("四周加间隙", Near(g.Width, 600) && Near(g.Height, 400) && Near((g.U0 + g.U1) / 2, 1000), (g.Width, g.Height));

    UvBox Box(double u, double v) => new() { U0 = u, U1 = u + 100, V0 = v, V1 = v + 100 };
    var gr = OpeningMath.Group(new[] { Box(0, 0), Box(150, 0), Box(300, 0), Box(1000, 0) }, 60);
    Check("相近的洞连成一组", gr.Count == 2 && gr[0].Count == 3 && gr[1].SequenceEqual(new[] { 3 }), string.Join("/", gr.Select(x => string.Join(",", x))));
    Check("间距 0 不合并", OpeningMath.Group(new[] { Box(0, 0), Box(50, 0) }, 0).Count == 2);
    Check("斜向净距", Near(Box(0, 0).Gap(Box(130, 140)), 50));
}

Console.WriteLine(fail == 0 ? "\n全部通过" : $"\n{fail} 项失败");
return fail == 0 ? 0 : 1;
