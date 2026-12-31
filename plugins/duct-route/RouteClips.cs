using KaifaTools.Kit;

namespace KaifaTools.DuctRoute;

/// <summary>操作演示。</summary>
internal static class RouteClips
{
    private static void Jog(Stage s, float y, float k, float dy) { if (k < 0.02f) s.Pipe(Stage.Blue, 9, 16, y, 264, y); else s.Pipe(Stage.Blue, 9, 16, y, 86, y, 86 + 16 * k, y + dy * k, 194 - 16 * k, y + dy * k, 194, y, 264, y); }
    public static readonly Clip[] All =
    {
        new Clip("整体避让", "点「计算」，算出每根排管两端该放多高，躲开井、道路和别的排管。看过清单再点「写入 Revit」。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.42f, 0.68f); s.Pipe(Stage.Gray, 3, 10, 12, 270, 12); s.Dot(Stage.Mute, 140, 60, 15); s.Pipe(Stage.Blue, 13, 20, 60 + 34 * k, 260, 60 + 34 * k); s.Text(t < 0.5f ? "撞上了" : "从下面过", 140, 32, t < 0.5f ? Stage.Orange : Stage.Ink); s.Done(t);
        }),
        new Clip("标高取整", "把两端标高取到整 100 mm，好施工。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.4f, 0.6f); s.Dash(Stage.Mute, 1, 20, 72, 260, 72); s.Pipe(Stage.Blue, 13, 30, 58 + 6 * k, 250, 58 + 6 * k); s.Text(t < 0.5f ? "2.537" : "2.500", 140, 98, Stage.Ink); s.Done(t);
        }),
        new Clip("接头对齐", "首尾相接的排管，接头高度差一点的调成一样高。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.4f, 0.65f); s.Pipe(Stage.Mute, 13, 24, 50, 136, 50); s.Pipe(Stage.Blue, 13, 144, 66 - 16 * k, 256, 66 - 16 * k); s.Done(t);
        }),
        new Clip("在井处断开", "一整根从井里穿过去的排管，在井壁处断成两根；断错了可以「还原断开」。", (s, t) =>
        {
            float g = 24 * Stage.Ease(t, 0.42f, 0.62f); s.Box(Stage.Mute, 108, 20, 64, 84); s.Box(Stage.White, 116, 28, 48, 68); s.Box(Stage.Blue, 14, 54, 126 - g, 16); s.Box(Stage.Blue, 140 + g, 54, 126 - g, 16); s.Done(t);
        }),
        new Clip("点一根，上下绕", "点一根管线，从障碍上面或下面绕过去，自动配 45° 弯头。不满意点「还原绕行」。", (s, t) => { s.Box(Stage.Mute, 122, 40, 36, 40); Jog(s, 58, Stage.Ease(t, 0.42f, 0.7f), 36); s.Done(t); }),
        new Clip("点一根，左右绕", "平面上向左或向右绕开柱子这类障碍，会改平面位置。", (s, t) => { s.Frame(Stage.Ink, 124, 44, 32, 32, 2); Jog(s, 60, Stage.Ease(t, 0.42f, 0.7f), -34); s.Done(t); }),
        new Clip("选中的一束一起左右绕", "先在图上选好平行的几根，一起平移绕开，绕完还是平行的。", (s, t) => { float k = Stage.Ease(t, 0.42f, 0.7f); s.Frame(Stage.Ink, 124, 70, 32, 32, 2); Jog(s, 62, k, -34); Jog(s, 78, k, -34); Jog(s, 94, k, -34); s.Done(t); }),
        new Clip("走廊里互相错开", "选走廊里的一堆管线，哪根上下让、哪根左右让，自动协调。", (s, t) => { s.Pipe(Stage.Mute, 11, 140, 10, 140, 48); s.Pipe(Stage.Mute, 11, 140, 72, 140, 114); s.Dot(Stage.Mute, 140, 60, 12); Jog(s, 60, Stage.Ease(t, 0.42f, 0.7f), 30); s.Done(t); }),
        new Clip("沿障碍外沿绕", "障碍是任意形状时，贴着外沿走最短的路，每个转折配弯头。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.42f, 0.7f); s.Box(Stage.Mute, 104, 50, 40, 46); s.Box(Stage.Mute, 144, 34, 36, 62); s.Pipe(Stage.Blue, 8, 16, 70, 84, 70, 100, 70 - 32 * k, 132, 70 - 32 * k, 146, 70 - 50 * k, 186, 70 - 50 * k, 200, 70, 264, 70); s.Done(t);
        }),
    };
}
