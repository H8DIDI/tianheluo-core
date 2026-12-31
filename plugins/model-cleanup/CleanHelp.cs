using KaifaTools.Kit;

namespace KaifaTools.Cleanup;

/// <summary>「怎么用」里的动画。</summary>
internal static class CleanHelp
{
    public static readonly Clip[] Clips =
    {
        new Clip("一键清理", "打开就自动扫描，稳妥的已经勾好，直接点右下角按钮。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.62f, 0.8f); string[] n = { "重复的风管", "没用过的门族", "没用过的墙类型", "连接了但没碰到的梁" };
            for (int i = 0; i < 4; i++) if (t > 0.08f * i && k < 1 - i * 0.2f) s.Row(i, n[i], true, false);
            if (k >= 1) s.Text("清完了", 140, 50, Stage.Blue, 13);
            s.Button("删除 3 项，修正 1 项", 126, 96, 140, t > 0.52f && t < 0.58f); s.Click(t, 0.53f, 196, 107); s.Mouse(t, 0.3f, 60, 104, 0.5f, 196, 107); s.Done(t);
        }),
        new Clip("先看再删", "双击一行，图上会选中并放大它，确认多余再删。", (s, t) =>
        {
            bool on = t > 0.5f; for (int i = 0; i < 3; i++) s.Row(i, "重复的管 " + (i + 1), true, i == 1 && t > 0.35f, 10, 116, 26);
            s.Frame(Stage.Gray, 140, 14, 130, 96); float z = 1 + 0.5f * Stage.Ease(t, 0.5f, 0.7f);
            s.Pipe(Stage.Gray, 5, 150, 40, 260, 40); s.Pipe(on ? Stage.Blue : Stage.Gray, 6 * z, 205 - 40 * z, 70, 205 + 40 * z, 70);
            s.Click(t, 0.4f, 70, 56); s.Click(t, 0.46f, 70, 56); s.Mouse(t, 0.1f, 110, 110, 0.36f, 70, 56);
        }),
        new Clip("按类挑着清", "左边点一类，右边只看这一类；不想清的把勾去掉。", (s, t) =>
        {
            bool pick = t > 0.32f; string[] g = { "重复构件", "稍微歪了的墙", "未使用的族" };
            for (int i = 0; i < 3; i++) s.Row(i, g[i], null, i == (pick ? 2 : 0), 10, 96, 26);
            for (int i = 0; i < 3; i++) s.Row(i, (pick ? "门族 " : "风管 ") + (i + 1), !(pick && i == 1 && t > 0.7f), pick && i == 1 && t > 0.6f, 118, 150, 26);
            s.Click(t, 0.3f, 60, 76); s.Click(t, 0.68f, 130, 56); s.Mouse(t, 0.08f, 90, 112, 0.28f, 60, 76, 0.65f, 130, 56);
        }),
        new Clip("一次勾一片", "拖着选中几行，按一下空格，一起勾上或去掉。", (s, t) =>
        {
            for (int i = 0; i < 4; i++) { bool hot = t > 0.15f + i * 0.08f; s.Row(i, "没用过的族 " + (i + 1), t > 0.65f, hot); }
            s.Button("空格", 110, 96, 60, t > 0.6f && t < 0.68f, false); s.Mouse(t, 0.1f, 150, 18, 0.45f, 150, 80);
        }),
        new Clip("定自己的规则", "设置里写上不能删的名字、容差，能存成方案给同事用。", (s, t) =>
        {
            s.Text("名字里有这些字的不删", 20, 20, Stage.Ink, 11, -1); s.Frame(Stage.Blue, 20, 30, 240, 22); string w = "公司标准、图框"; s.Text(w.Substring(0, (int)(w.Length * Stage.Ease(t, 0.1f, 0.5f))), 28, 41, Stage.Ink, 11, -1);
            s.Row(0, "公司标准 门 900", t < 0.62f, t > 0.62f, 20, 240, 62); s.Row(1, "随手画的 门 1", true, false, 20, 240, 62); s.Done(t);
        }),
        new Clip("清错了撤回", "关掉窗口按 Ctrl+Z，这一次清理全部还原。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.55f, 0.75f); for (int i = 0; i < 3; i++) if (k > i * 0.3f) s.Pipe(Stage.Blue, 7, 40, 26 + i * 22, 40 + 200 * Math.Min(1, k * 1.2f), 26 + i * 22); else s.Dash(Stage.Gray, 1.5f, 40, 26 + i * 22, 240, 26 + i * 22);
            s.Button("Ctrl", 86, 94, 48, t > 0.4f && t < 0.55f, false); s.Button("Z", 142, 94, 34, t > 0.45f && t < 0.55f, false); s.Done(t);
        }),
    };
    public static void Show(System.Windows.Forms.IWin32Window owner) => HowTo.Show("模型清理", Clips, owner);
}
