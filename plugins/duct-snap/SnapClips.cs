using KaifaTools.Kit;

namespace KaifaTools.DuctSnap;

/// <summary>操作演示：井的平面，排管从左边来。</summary>
internal static class SnapClips
{
    private static void Well(Stage s) { s.Box(Stage.Mute, 150, 14, 100, 96); s.Box(Stage.White, 162, 26, 76, 72); }
    private static void Bank(Stage s, float to) => s.Box(Stage.Blue, 14, 50, to - 14, 24);
    public static readonly Clip[] All =
    {
        new Clip("差一截的，延伸到内壁", "排管端头没到井的内壁，自动沿原方向接长。只动平面，标高不变。", (s, t) => { Well(s); Bank(s, 118 + 46 * Stage.Ease(t, 0.35f, 0.65f)); s.Done(t); }),
        new Clip("伸太长的，剪回来", "端头伸进井里一大截，自动剪到内壁。", (s, t) => { Well(s); Bank(s, 222 - 58 * Stage.Ease(t, 0.35f, 0.65f)); s.Done(t); }),
        new Clip("要伸进内壁一点", "「端头伸进井内壁」填多少，就越过内壁多少；填 0 就是贴平。", (s, t) =>
        {
            float k = 16 * Stage.Ease(t, 0.35f, 0.6f); Well(s); Bank(s, 162 + k); s.Dash(Stage.Ink, 1, 162, 8, 162, 116); if (t > 0.6f) s.Text("50", 196, 40, Stage.Ink); s.Done(t);
        }),
        new Clip("勾好再点「贴合」", "橙色的「需人工」不会动。不想改的把勾去掉，双击一行去图上看。", (s, t) =>
        {
            s.Row(0, "TELCO 排管　起点　延伸 320", true); s.Row(1, "LV 排管　终点　修剪 180", t < 0.36f); s.Row(2, "ELV 排管　需人工", false); s.Button("贴合", 100, 90, 80, t is > 0.68f and < 0.76f);
            s.Click(t, 0.34f, 32, 40); s.Click(t, 0.68f, 140, 101); s.Mouse(t, 0.04f, 200, 80, 0.32f, 32, 40, 0.64f, 140, 101); s.Done(t);
        }),
    };
}
