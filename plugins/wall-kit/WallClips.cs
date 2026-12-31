using KaifaTools.Kit;

namespace KaifaTools.WallKit;

/// <summary>操作演示，标题就是按钮上的字。</summary>
internal static class WallClips
{
    private static void Beam(Stage s, float x1, float x2) => s.Box(Stage.Mute, x1, 50, x2 - x1, 22);
    private static void Col(Stage s, float x, float y, float a) => s.Box(Stage.Mute, x, y, a, a);

    public static readonly Clip[] All =
    {
        new Clip("墙角切角或倒圆（点两道墙）", "填好尺寸，依次点相交的两道直墙。可以连着点几组，按 Esc 结束。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.6f, 0.76f) * 36; s.Pipe(t > 0.24f ? Stage.Blue : Stage.Mute, 10, 60 + k, 28, 220, 28); s.Pipe(t > 0.5f ? Stage.Blue : Stage.Mute, 10, 60, 28 + k, 60, 112);
            if (k > 1) s.Pipe(Stage.Blue, 10, 60 + k, 28, 60, 28 + k); s.Click(t, 0.24f, 150, 28); s.Click(t, 0.5f, 60, 90); s.Mouse(t, 0.04f, 210, 100, 0.22f, 150, 28, 0.48f, 60, 90); s.Done(t);
        }),
        new Clip("墙面对齐到柱、梁的边", "选墙，墙会平移，墙面和旁边柱子或梁的侧面齐平。", (s, t) =>
        {
            float y = 72 - 14 * Stage.Ease(t, 0.4f, 0.65f); Col(s, 50, 34, 34); Col(s, 196, 34, 34); s.Pipe(Stage.Blue, 12, 90, y, 190, y); s.Dash(Stage.Mute, 1, 20, 34 + 34, 260, 34 + 34); s.Done(t);
        }),
        new Clip("墙端、梁端允许或禁止连接", "选一批墙和梁，一次把端头的自动连接打开或关掉。", (s, t) =>
        {
            float g = 10 * Stage.Ease(t, 0.45f, 0.6f); s.Pipe(Stage.Mute, 12, 140, 16, 140, 108); s.Box(Stage.Blue, 30, 56, 104 - g, 12); s.Box(Stage.Blue, 146 + g, 56, 104 - g, 12); s.Text(t < 0.5f ? "连着" : "断开了", 70, 90, Stage.Ink); s.Done(t);
        }),
        new Clip("门窗位置在贴着的平行墙上也开洞", "选门窗。旁边的面层墙、保温墙会在同样位置开洞。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.45f, 0.65f) * 25; s.Pipe(Stage.Mute, 14, 30, 48, 110, 48); s.Pipe(Stage.Mute, 14, 170, 48, 250, 48); s.Frame(Stage.Blue, 117, 41, 46, 14, 2);
            s.Box(Stage.Blue, 24, 64, 116 - k - 1, 8); s.Box(Stage.Blue, 140 + k, 64, 116 - k, 8); s.Text("面层墙", 210, 88); s.Click(t, 0.3f, 140, 48); s.Mouse(t, 0.04f, 220, 108, 0.28f, 140, 48); s.Done(t);
        }),
        new Clip("梁端缩进（留缝）", "选梁，填每端缩多少，常用于钢梁、预制梁留安装缝。", (s, t) =>
        {
            float g = 14 * Stage.Ease(t, 0.45f, 0.65f); Col(s, 30, 40, 42); Col(s, 208, 40, 42); s.Box(Stage.Blue, 72 + g, 52, 136 - g * 2, 18); if (g > 12) { s.Text("缝", 79, 88, Stage.Ink); s.Text("缝", 201, 88, Stage.Ink); } s.Done(t);
        }),
        new Clip("柱到最近轴线的距离写进参数", "选柱子，算出离两根最近轴线多远，核对后写进你选的参数。", (s, t) =>
        {
            s.Dash(Stage.Mute, 1, 90, 8, 90, 116); s.Dash(Stage.Mute, 1, 20, 90, 190, 90); s.Text("3", 90, 6); s.Text("B", 12, 90); Col(s, 112, 38, 26); float k = Stage.Ease(t, 0.25f, 0.5f);
            s.Pipe(Stage.Blue, 2, 90, 51, 90 + 35 * k, 51); s.Pipe(Stage.Blue, 2, 125, 90, 125, 90 - 39 * k); if (t > 0.6f) s.Text("3轴+200，B轴+150", 206, 51, Stage.Ink); s.Done(t);
        }),
    };
}
