using KaifaTools.Kit;

namespace KaifaTools.TopoFit;

/// <summary>操作演示，标题就是按钮上的字。</summary>
internal static class TopoClips
{
    private static float G(float x) => 84 - 18 * (float)Math.Sin((x - 10) / 260 * Math.PI * 1.5);
    private static float[] Curve(Func<float, float> f, float a = 10, float b = 270) => Enumerable.Range(0, 27).SelectMany(i => { float x = a + (b - a) * i / 26; return new[] { x, f(x) }; }).ToArray();
    private static void Land(Stage s, Func<float, float>? f = null) => s.Pipe(Stage.Mute, 3, Curve(f ?? G));

    public static readonly Clip[] All =
    {
        new Clip("构件落到地面上（树、灯、井、车位等）", "选构件，按插入点上下移到地面。先列清单，核对了再动。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.35f, 0.65f); Land(s); foreach (float x in new[] { 50f, 110f, 170f, 230f }) { float y = 26 + (G(x) - 26) * k; s.Pipe(Stage.Blue, 3, x, y, x, y - 14); s.Dot(Stage.Blue, x, y - 18, 7); } s.Done(t);
        }),
        new Clip("楼板、道路面跟着地形起伏", "选楼板，按间距取点，板面贴着地形走。点越密越贴合，也越慢。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.35f, 0.65f); Land(s); s.Pipe(Stage.Blue, 5, Curve(x => 34 + (G(x) - 6 - 34) * k, 50, 230)); s.Done(t);
        }),
        new Clip("线投影到地形上", "选线，另外生成贴着地面的模型线，还会报总长。原来的线不动。", (s, t) =>
        {
            Land(s); s.Dash(Stage.Mute, 2, 40, 22, 240, 22); float k = Stage.Ease(t, 0.3f, 0.75f); if (k > 0.02f) s.Pipe(Stage.Blue, 4, Curve(x => G(x) - 3, 40, 40 + 200 * k)); s.Done(t);
        }),
        new Clip("按场地轮廓平整地形，算挖填方", "点地形，再选楼板或闭合线。生成一块新地形，报出挖方、填方。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.35f, 0.65f); s.Dash(Stage.Mute, 1, 10, G(10), 11, G(11)); Land(s, x => { float d = Math.Max(0, Math.Max(90 - x, x - 190)), z = Math.Max(Math.Min(G(x), 78 + d * 0.8f), 78 - d * 0.8f); return G(x) + (z - G(x)) * k; });
            if (k > 0.9f) { s.Pipe(Stage.Blue, 5, 90, 78, 190, 78); s.Text("挖方 320 m³　填方 280 m³", 140, 24, Stage.Ink); } s.Done(t);
        }),
    };
}
