using KaifaTools.Kit;

namespace KaifaTools.ElemSplit;

/// <summary>操作演示，标题就是按钮上的字。</summary>
internal static class SplitClips
{
    public static readonly Clip[] All =
    {
        new Clip("墙、柱、立管按标高分段", "选墙、柱、立管，勾好在哪些标高断，一次分成一层一段。", (s, t) =>
        {
            for (int i = 0; i < 3; i++) { s.Dash(Stage.Mute, 1, 20, 24 + i * 36, 236, 24 + i * 36); s.Text("F" + (3 - i), 252, 24 + i * 36); }
            float g = 3 * Stage.Ease(t, 0.45f, 0.6f); foreach (var (x, w) in new[] { (50f, 60f), (150f, 16f), (200f, 9f) }) for (int i = 0; i < 2; i++) s.Box(g > 0 ? Stage.Blue : Stage.Mute, x, 24 + i * 36 + (i > 0 ? g : 0), w, 36 - (i == 0 ? g : 0)); s.Done(t);
        }),
        new Clip("梁在柱、墙处断开", "选通长的梁，在柱中心或结构墙中心线断成几段。", (s, t) => Line(s, t, false)),
        new Clip("墙在柱、相交墙处断开", "选通长的墙。可以断到柱边，让开柱子；门窗跟着自己那一段走。", (s, t) => Line(s, t, true)),
        new Clip("楼板按互不相连的区域拆开", "一块楼板画了几圈互不相连的轮廓，拆成几块独立的楼板。", (s, t) =>
        {
            bool on = t > 0.5f; s.Box(on ? Stage.Blue : Stage.Mute, 30, 26, 90, 72); s.Box(on ? Stage.Ink : Stage.Mute, 160, 26, 90, 72); s.Text(on ? "第 1 块" : "同一块", 75, 62, Stage.White); s.Text(on ? "第 2 块" : "同一块", 205, 62, Stage.White); s.Done(t);
        }),
        new Clip("楼板沿选中的线、轴网切开", "选楼板，再选线或轴网。线按无限长切。", (s, t) =>
        {
            float g = 5 * Stage.Ease(t, 0.55f, 0.7f); s.Box(g > 0 ? Stage.Blue : Stage.Mute, 40, 26, 96 - g, 72); s.Box(g > 0 ? Stage.Blue : Stage.Mute, 136 + g, 26, 104 - g, 72); if (t > 0.3f) s.Dash(Stage.Ink, 2, 136, 8, 136, 116);
            s.Click(t, 0.3f, 136, 14); s.Mouse(t, 0.04f, 220, 108, 0.28f, 136, 14); s.Done(t);
        }),
        new Clip("多层墙、楼板拆成单层构件", "原来的构件留作结构层，面层、保温等各建成一个新构件。", (s, t) =>
        {
            float g = 14 * Stage.Ease(t, 0.4f, 0.65f); s.Box(Stage.Blue, 84 - g, 16, 12, 92); s.Box(Stage.Mute, 98, 16, 60, 92); s.Box(Stage.Ink, 160 + g, 16, 20, 92); if (g > 12) { s.Text("面层", 50, 62); s.Text("结构", 128, 62, Stage.White); s.Text("保温", 216, 62); } s.Done(t);
        }),
    };

    private static void Line(Stage s, float t, bool gap)
    {
        float g = (gap ? 13 : 2) * Stage.Ease(t, 0.45f, 0.62f); var c = g > 0 ? Stage.Blue : Stage.Mute; float[] at = { 16, 100, 184, 264 };
        void Cols() { for (int i = 1; i < 3; i++) s.Frame(Stage.Ink, at[i] - 13, 49, 26, 26, 2); }
        for (int i = 0; i < 3; i++) { float a = at[i] + (i > 0 ? g : 0), b = at[i + 1] - (i < 2 ? g : 0); s.Box(c, a, 55, b - a, 14); }
        Cols(); s.Text(t < 0.5f ? "一整根" : "断成 3 段", 140, 98, Stage.Ink); s.Done(t);
    }
}
