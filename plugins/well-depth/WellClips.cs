using KaifaTools.Kit;

namespace KaifaTools.WellDepth;

/// <summary>操作演示：井的剖面。</summary>
internal static class WellClips
{
    private static void Well(Stage s, float bottom)
    {
        s.Pipe(Stage.Gray, 3, 10, 14, 270, 14); s.Box(Stage.Mute, 100, 14, 8, bottom - 14); s.Box(Stage.Mute, 172, 14, 8, bottom - 14); s.Box(Stage.Mute, 100, bottom, 80, 8);
    }
    public static readonly Clip[] All =
    {
        new Clip("井底跟着最低的排管走", "找到接进这口井最低的排管，井底放到它下面一段距离，井深跟着改。", (s, t) =>
        {
            float b = 66 + 40 * Stage.Ease(t, 0.4f, 0.66f); Well(s, b); s.Box(Stage.Blue, 14, 40, 86, 14); s.Box(Stage.Blue, 180, 76, 86, 14); s.Done(t);
        }),
        new Clip("勾好再写入", "默认勾上要改的，点「写入」一次改完，一次撤销就能退回。", (s, t) =>
        {
            s.Row(0, "J-12　井深 1800 → 2300", true); s.Row(1, "J-13　井深 2100 → 2250", t < 0.36f); s.Row(2, "J-14　需复核", false); s.Button(t < 0.36f ? "写入 2 口井" : "写入 1 口井", 90, 90, 100, t is > 0.68f and < 0.76f);
            s.Click(t, 0.34f, 32, 40); s.Click(t, 0.68f, 140, 101); s.Mouse(t, 0.04f, 200, 80, 0.32f, 32, 40, 0.64f, 140, 101); s.Done(t);
        }),
        new Clip("自己填一个数", "在「手动井底」或「手动井深」里填，就按你填的写。", (s, t) =>
        {
            s.Text("手动井深", 60, 30); s.Frame(Stage.Blue, 110, 18, 80, 24); if (t > 0.35f) s.Text(t > 0.45f ? "2400" : "24", 150, 30, Stage.Ink); if (t > 0.6f) s.Row(0, "J-14　井深 2000 → 2400", true, true, 20, 240, 62); s.Click(t, 0.24f, 150, 30); s.Mouse(t, 0.02f, 230, 100, 0.22f, 150, 30); s.Done(t);
        }),
        new Clip("拿不准的会标出来", "橙色的要你看一眼：双击一行去图上看，右边写着为什么拿不准。", (s, t) =>
        {
            s.Row(0, "J-14　需复核　最低管比别的低很多", null, t > 0.35f); s.Frame(Stage.Gray, 20, 38, 240, 80); if (t > 0.45f) { s.Box(Stage.Mute, 116, 48, 6, 50); s.Box(Stage.Mute, 160, 48, 6, 50); s.Box(Stage.Mute, 116, 98, 50, 6); s.Box(Stage.Orange, 40, 84, 76, 10); s.Box(Stage.Blue, 166, 56, 76, 10); }
            s.Click(t, 0.32f, 120, 20); s.Click(t, 0.38f, 120, 20); s.Mouse(t, 0.02f, 220, 100, 0.3f, 120, 20);
        }),
    };
}
