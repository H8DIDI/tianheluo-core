using KaifaTools.Kit;

namespace KaifaTools.ConcFace;

/// <summary>一个面：0 顶面、1 底面、2 侧面。面积都是 m²，Net 已扣掉和别的构件贴着的部分。</summary>
internal struct FaceArea { public int Kind; public double Gross, Net; public bool Curved, Bad; }
internal sealed class Piece { public long Id; public string Level = "", Cat = "", Type = "", Mark = ""; public int LevelNo; public readonly List<FaceArea> Faces = new List<FaceArea>(); }

/// <summary>窗口和汇总，不碰 Revit。</summary>
internal static class ConcBoard
{
    /// <summary>load(只扣混凝土, 往里加)：算每个构件的面。同一种扣法只算一次，改别的参数不用重算。</summary>
    public static KitBoard Make(string title, string scope, Func<bool, List<Piece>, IEnumerable<string>> load, IList<string> ps)
    {
        var b = new KitBoard(title, "conc-face", ("楼层", 80), ("类别", 90), ("类型", 170), ("个数", 50), ("合计 m²", 90), ("侧面 m²", 80), ("底面 m²", 80), ("顶面 m²", 80), ("已扣贴合 m²", 90)) { Empty = "没有柱、梁、墙、板、基础。点「去图上框选」换一批构件" };
        b.Choice("use", "算什么", new[] { "模板：侧面 + 底面", "抹灰、涂料：侧面 + 底面", "只算侧面", "侧面 + 底面 + 顶面" })
            .Choice("by", "怎么列", new[] { "同楼层同类型合成一行", "一个构件一行" })
            .Part("扣减").Choice("nb", "贴着哪些构件要扣", new[] { "柱、梁、墙、板、基础都扣", "只扣混凝土构件" }, 0, "混凝土按材质名里的「混凝土、砼、Concrete」判断。").Num("min", "小于多少 m² 的面不算", 0.005, 0).Num("k", "损耗系数", 1, 1, 2)
            .Part("写回模型").Combo("p", "面积写进参数", ps, "", "可以空着，只看结果。").Num("t", "模板面板厚 mm", 15, 1, 100, "点「生成面板」后，在模型里直接看哪些面算进去了。");
        var cache = new Dictionary<bool, List<Piece>>(); b.Calc = x => Go(x, scope, load, cache); b.Help(Clips); return b;
    }

    public static bool Uses(int use, int kind) => kind == 2 || kind == 1 && use != 2 || kind == 0 && use == 3;

    private static IEnumerable<string> Go(KitBoard b, string scope, Func<bool, List<Piece>, IEnumerable<string>> load, Dictionary<bool, List<Piece>> cache)
    {
        bool conc = b.I("nb") == 1; if (!cache.TryGetValue(conc, out var ps)) { ps = new List<Piece>(); foreach (var s in load(conc, ps)) yield return s; cache[conc] = ps; }
        int use = b.I("use"); double min = b.N("min"), k = b.N("k"), all = 0; int curved = 0, bad = 0;
        double Sum(IEnumerable<Piece> g, int kind) => !Uses(use, kind) ? 0 : g.Sum(p => p.Faces.Where(f => f.Kind == kind && f.Net >= min).Sum(f => f.Net));
        foreach (var g in ps.GroupBy(p => b.I("by") == 1 ? p.Id + "" : p.Level + "\n" + p.Cat + "\n" + p.Type).OrderBy(g => g.First().LevelNo).ThenBy(g => g.First().Cat, StringComparer.CurrentCulture).ThenBy(g => g.First().Type, StringComparer.CurrentCulture))
        {
            var f0 = g.First(); double side = Sum(g, 2), bottom = Sum(g, 1), top = Sum(g, 0), sum = side + bottom + top; all += sum;
            var fs = g.SelectMany(p => p.Faces).Where(f => Uses(use, f.Kind)).ToList(); curved += fs.Count(f => f.Curved); int nb = fs.Count(f => f.Bad); bad += nb;
            b.Rows.Add(new BoardRow(g.Select(p => p.Id).ToList(), f0.Level, f0.Cat, f0.Type + (b.I("by") == 1 && f0.Mark.Length > 0 ? "　" + f0.Mark : ""), g.Count(), sum, side, bottom, top, fs.Sum(f => f.Gross - f.Net)) { Group = f0.Level, Warn = nb > 0 });
        }
        b.Head = $"{scope}　{ps.Count} 个构件　　合计 {all:0.00} m²" + (k > 1 ? $"　　乘损耗后 {all * k:0.00} m²" : "");
        b.Note = (curved > 0 ? $"{curved} 个曲面按全面积算，没扣贴着的部分。" : "") + (bad > 0 ? $"{bad} 个面扣减没算成，按全面积算（橙色行）。" : "");
    }

    /// <summary>某个构件在当前参数下的合计 m²。</summary>
    public static double Total(Piece p, int use, double min) => p.Faces.Where(f => Uses(use, f.Kind) && f.Net >= min).Sum(f => f.Net);

    public static readonly Clip[] Clips =
    {
        new Clip("打开就有结果", "先算当前视图里的；要换一批，点「去图上框选」。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.1f, 0.6f); string[] n = { "柱 500×500    12 m²", "梁 300×600    26 m²", "板 120           88 m²" }; for (int i = 0; i < 3; i++) if (k > i * 0.33f) s.Row(i, n[i], null, false); if (t > 0.65f) s.Text("合计 126 m²", 140, 100, Stage.Blue, 13);
        }),
        new Clip("贴着的面自动扣", "梁插进柱子的那块不用支模，自动不算。", (s, t) =>
        {
            s.Box(Stage.Gray, 50, 20, 46, 90); s.Box(Stage.Gray, 96, 36, 150, 34); float k = Stage.Ease(t, 0.25f, 0.6f); s.Pipe(Stage.Blue, 3, 96, 71, 96 + 150 * k, 71); if (t > 0.6f) { s.Dash(Stage.Orange, 3, 96, 36, 96, 70); s.Text("这里扣掉", 128, 24, Stage.Orange, 10); }
        }),
        new Clip("直接在模型里看", "点「生成面板」，算进去的面会贴上一层薄板；看完点「删除面板」。", (s, t) =>
        {
            s.Box(Stage.Gray, 90, 24, 100, 56); if (t > 0.5f) { s.Pipe(Stage.Blue, 5, 87, 24, 87, 83); s.Pipe(Stage.Blue, 5, 87, 83, 193, 83); s.Pipe(Stage.Blue, 5, 193, 24, 193, 83); } s.Button("生成面板", 96, 96, 88, t is > 0.42f and < 0.5f, false); s.Click(t, 0.42f, 140, 107); s.Mouse(t, 0.1f, 240, 60, 0.4f, 140, 107);
        }),
    };
}
