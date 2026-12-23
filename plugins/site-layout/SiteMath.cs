using KaifaTools.Kit;

namespace KaifaTools.SiteLayout;

/// <summary>施工场地临时设施的外形，mm。z 是地面高。</summary>
internal static class SiteMath
{
    public static int Col(string k) => k switch { "围挡面板" => 0x2E75B6, "活动房墙" => 0xF2F2EE, "活动房屋面" => 0x2E75B6, "门窗" => Scene.Glass, "道路" => 0x8C8C88, "道牙" => Scene.Concrete, "棚顶" => 0xC0392B, "堆场地面" => Scene.Concrete, "大门门扇" => 0x1F6FB2, "水池" => Scene.Concrete, _ => Scene.Steel };
    private static V3 V(P2 p, double z) => new V3(p.X, p.Y, z);

    /// <summary>沿折线的围挡：立柱加面板。</summary>
    public static BarList Fence(IList<P2> path, double z, double h, double gap, double w)
    {
        var l = new BarList(); for (int i = 0; i + 1 < path.Count; i++) { P2 a = path[i], b = path[i + 1], u = (b - a).Unit(); double len = (b - a).Len; foreach (double t in Geo.Divide(0, len, gap)) if (i == 0 || t > 1) l.Bar("围挡立柱", V(a + u * t, z), V(a + u * t, z + h), 80, 80); l.Bar("围挡面板", V(a, z + h / 2 + 100), V(b, z + h / 2 + 100), w, h - 200); l.Bar("围挡基座", V(a, z + 100), V(b, z + 100), 200, 200); } return l;
    }
    /// <summary>临时道路：路面加两侧道牙。</summary>
    public static BarList Road(IList<P2> path, double z, double w, double t)
    {
        var l = new BarList(); var a = Geo.OffsetLine(path, w / 2 + 60); var b = Geo.OffsetLine(path, -w / 2 - 60); for (int i = 0; i + 1 < path.Count; i++) { P2 u = (path[i + 1] - path[i]).Unit() * (i + 2 < path.Count ? w / 2 : 0), v = (path[i + 1] - path[i]).Unit() * (i > 0 ? w / 2 : 0); l.Bar("道路", V(path[i] - v, z + t / 2 + i % 2), V(path[i + 1] + u, z + t / 2 + i % 2), w, t); l.Bar("道牙", V(a[i], z + 100), V(a[i + 1], z + 100), 120, 200); l.Bar("道牙", V(b[i], z + 100), V(b[i + 1], z + 100), 120, 200); } return l;
    }
    /// <summary>K 式活动房：每间开间 bay、进深 dep，floors 层，正面朝 -Y（局部坐标），外廊在正面。</summary>
    public static BarList House(P2 o, double ang, double z, int bays, int floors, double bay, double dep, double fh)
    {
        var l = new BarList(); double w = bays * bay, H = floors * fh, c = 1000; P2 P(double x, double y) => o + new P2(x, y).Rot(ang); void B(string k, double x0, double y0, double x1, double y1, double z0, double z1, double t) { P2 a = P(x0, y0), b = P(x1, y1); l.Bar(k, V(a, (z0 + z1) / 2), V(b, (z0 + z1) / 2), t, z1 - z0); }
        void Slab(string k, double y0, double y1, double z0, double t) => l.Bar(k, V(P(0, (y0 + y1) / 2), z0), V(P(w, (y0 + y1) / 2), z0), y1 - y0, t);
        for (int f = 0; f < floors; f++)
        {
            double z0 = z + f * fh, z1 = z0 + fh; Slab("活动房楼板", 0, dep, z0 + 50, 100); if (f > 0) Slab("活动房楼板", -c, 0, z0 + 50, 100); B("活动房墙", 0, dep, w, dep, z0 + 100, z1, 60); for (int i = 0; i <= bays; i++) B("活动房墙", i * bay, 0, i * bay, dep, z0 + 100, z1, 60);
            for (int i = 0; i < bays; i++) { double x = i * bay, dr = x + 250, wn = x + bay / 2 + 150; B("活动房墙", x, 0, x + bay, 0, z0 + 2200, z1, 60); B("活动房墙", x, 0, dr, 0, z0 + 100, z0 + 2200, 60); B("门窗", dr, 0, dr + 850, 0, z0 + 100, z0 + 2200, 40); B("活动房墙", dr + 850, 0, wn, 0, z0 + 100, z0 + 2200, 60); B("活动房墙", wn, 0, x + bay, 0, z0 + 100, z0 + 1000, 60); B("门窗", wn, 0, x + bay - 150, 0, z0 + 1000, z0 + 2200, 40); B("活动房墙", x + bay - 150, 0, x + bay, 0, z0 + 1000, z0 + 2200, 60); }
            if (f > 0) { l.Rod("栏杆", V(P(0, -c), z0 + 1100), V(P(w, -c), z0 + 1100), 48); l.Rod("栏杆", V(P(0, -c), z0 + 600), V(P(w, -c), z0 + 600), 32); } for (int i = 0; floors > 1 && i <= bays; i++) l.Bar("活动房柱", V(P(i * bay, -c), z0), V(P(i * bay, -c), z1), 80, 80);
        }
        l.Bar("活动房屋面", V(P(-300, dep * 0.25 - 150), z + H + 250), V(P(w + 300, dep * 0.25 - 150), z + H + 250), dep / 2 + 700, 80); l.Bar("活动房屋面", V(P(-300, dep * 0.75 + 150), z + H + 250), V(P(w + 300, dep * 0.75 + 150), z + H + 250), dep / 2 + 700, 80); return l;
    }
    /// <summary>加工棚：四角立柱加双层顶。</summary>
    public static BarList Shed(P2 o, double ang, double z, double w, double dep, double h, double gap)
    {
        var l = new BarList(); P2 P(double x, double y) => o + new P2(x, y).Rot(ang); foreach (double x in Geo.Divide(0, w, gap)) foreach (double y in new[] { 0, dep }) { l.Bar("棚柱", V(P(x, y), z), V(P(x, y), z + h), 150, 150); l.Bar("棚柱", V(P(x, 0), z + h), V(P(x, dep), z + h), 120, 180); } foreach (double k in new[] { 100.0, 800 }) l.Bar("棚顶", V(P(-500, dep / 2), z + h + k), V(P(w + 500, dep / 2), z + h + k), dep + 1000, 50); foreach (double x in new[] { 0, w }) foreach (double y in new[] { 0, dep }) l.Bar("棚柱", V(P(x, y), z + h), V(P(x, y), z + h + 800), 80, 80); return l;
    }
    /// <summary>材料堆场：硬化地面加四周道牙。</summary>
    public static BarList Yard(P2 o, double ang, double z, double w, double dep, double t)
    { var l = new BarList(); P2 P(double x, double y) => o + new P2(x, y).Rot(ang); l.Bar("堆场地面", V(P(0, dep / 2), z + t / 2), V(P(w, dep / 2), z + t / 2), dep, t); foreach (var (a, b) in new[] { (P(0, 0), P(w, 0)), (P(w, 0), P(w, dep)), (P(w, dep), P(0, dep)), (P(0, dep), P(0, 0)) }) l.Bar("道牙", V(a, z + t), V(b, z + t), 120, 200); return l; }
    /// <summary>大门：两根门柱、门楣、两扇门。</summary>
    public static BarList Gate(P2 o, double ang, double z, double w, double h)
    { var l = new BarList(); P2 P(double x, double y) => o + new P2(x, y).Rot(ang); foreach (double x in new[] { -400, w + 400 }) l.Bar("门柱", V(P(x, 0), z), V(P(x, 0), z + h + 1000), 800, 800); l.Bar("门柱", V(P(-800, 0), z + h + 600), V(P(w + 800, 0), z + h + 600), 600, 800); foreach (var (a, b) in new[] { (0.0, w / 2 - 20), (w / 2 + 20, w) }) l.Bar("大门门扇", V(P(a, 0), z + 1050), V(P(b, 0), z + 1050), 60, 2000); return l; }
    /// <summary>洗车台：两侧水沟和中间沉淀池。</summary>
    public static BarList Wash(P2 o, double ang, double z, double w, double len)
    { var l = new BarList(); P2 P(double x, double y) => o + new P2(x, y).Rot(ang); l.Bar("水池", V(P(0, w / 2), z + 50), V(P(len, w / 2), z + 50), w, 100); foreach (double y in new[] { -200, w + 200 }) { l.Bar("水池", V(P(0, y), z + 150), V(P(len, y), z + 150), 100, 300); for (double x = 300; x < len; x += 500) l.Rod("喷水管", V(P(x, y), z + 300), V(P(x, y), z + 900), 32); } l.Box("水池", P(len / 2, w + 1500).X - 1000, P(len / 2, w + 1500).Y - 1000, z - 1200, P(len / 2, w + 1500).X + 1000, P(len / 2, w + 1500).Y + 1000, z); return l; }
}
