using KaifaTools.Kit;

namespace KaifaTools.MepOpening;

/// <summary>操作演示。</summary>
internal static class OpenClips
{
    private static void Wall(Stage s, float gap) { s.Box(Stage.Mute, 122, 10, 36, 52 - gap); s.Box(Stage.Mute, 122, 62 + gap, 36, 52 - gap); }
    public static readonly Clip[] All =
    {
        new Clip("查找", "选好管线和穿过的构件，点「查找」。只列清单，不改模型；双击一行去图上看。", (s, t) =>
        {
            s.Button("查找", 20, 6, 60, t is > 0.24f and < 0.32f); string[] r = { "给水 DN100　穿过 内墙 200", "风管 800×320　穿过 楼板", "桥架 300×100　穿过 梁" };
            for (int i = 0; i < 3; i++) if (t > 0.38f + i * 0.08f) s.Row(i, r[i], true, false, 20, 240, 38); s.Click(t, 0.24f, 50, 17); s.Mouse(t, 0.02f, 180, 90, 0.22f, 50, 17); s.Done(t);
        }),
        new Clip("开洞、放套管", "勾好要做的，点「生成」。洞口按管径加间隙取整，一次撤销就能全退回去。", (s, t) =>
        {
            float g = 17 * Stage.Ease(t, 0.4f, 0.55f), k = Stage.Ease(t, 0.6f, 0.75f); Wall(s, g); s.Pipe(Stage.Blue, 18, 20, 62, 260, 62);
            if (k > 0) { s.Box(Stage.Ink, 116, 46, 48 * k, 3); s.Box(Stage.Ink, 116, 75, 48 * k, 3); } s.Done(t);
        }),
        new Clip("挨得近的合并成一个洞", "填一个净距，比它近的几根管合成一个大洞；填 0 就各开各的。", (s, t) =>
        {
            bool on = t > 0.5f; s.Box(Stage.Mute, 30, 14, 220, 96); if (on) s.Box(Stage.White, 78, 40, 124, 44); else foreach (float x in new[] { 100f, 140f, 180f }) s.Dot(Stage.White, x, 62, 17);
            foreach (float x in new[] { 100f, 140f, 180f }) s.Dot(Stage.Blue, x, 62, 11); s.Done(t);
        }),
        new Clip("链接里的也能算", "管线或墙板在链接模型里也能查。链接里的墙不能开洞，可以放套管、导出清单给土建。", (s, t) =>
        {
            s.Frame(Stage.Mute, 112, 4, 56, 116); s.Text("链接模型", 200, 14); Wall(s, 0); s.Pipe(Stage.Blue, 18, 20, 62, 260, 62); if (t > 0.5f) { s.Box(Stage.Ink, 116, 46, 48, 3); s.Box(Stage.Ink, 116, 75, 48, 3); s.Text("放了套管", 62, 100, Stage.Ink); } s.Done(t);
        }),
    };
}
