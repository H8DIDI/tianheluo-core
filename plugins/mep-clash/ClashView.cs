using System.Drawing;
using System.Windows.Forms;
using KaifaTools.Kit;

namespace KaifaTools.MepClash;

/// <summary>查什么。</summary>
internal sealed class ClashOpt
{
    public bool Mep = true, Frame = true, Wall, Link = true, Fitting = true, Bank = true, SameSystem = true; public string Words = "排管 管块 电缆沟 bank"; public double Tol = 5; public int Most = 3000, Pad = 500;
    private const string Id = "mep-clash-set";

    public static ClashOpt Load()
    {
        var m = new Memo(Id); double N(string k, double d) => double.TryParse(m[k], out var v) ? v : d;
        return new ClashOpt { Tol = N("tol", 5), Fitting = m["fit"] != "0", Bank = m["bank"] != "0", Words = m["words"] ?? new ClashOpt().Words, SameSystem = m["same"] != "0", Most = (int)N("most", 3000), Pad = (int)N("pad", 500) };
    }
    public static bool Edit() => Window().Show();
    public static Ask Window() => new Ask("管线碰撞检查设置", "", Id) { OkText = "保存" }
        .Num("tol", "重叠不到多少的不算 mm", 5, 0, 500, "按外框估的，用来滤掉只是贴着的。")
        .Bool("fit", "弯头、三通、阀门也查", true).Bool("bank", "排管也查", true).Text("words", "名称里有这些字的结构框架当排管", new ClashOpt().Words, false, "用空格隔开。别的结构框架当梁。图上先选中的结构框架不看名称，都会查。")
        .Bool("same", "同一个系统自己碰自己也算", true, "不勾就只看不同系统之间的。")
        .Num("most", "最多列多少处", 3000, 10, 50000).Num("pad", "去图上看时四周多留 mm", 500, 0, 20000);
}

/// <summary>清单里的一处碰撞。只有文字和编号，不引用 Revit。</summary>
internal sealed class ClashRow
{
    /// <summary>A、B 是编号；B 在链接里时 Link 是链接文件名，LinkId 是那个链接实例的编号。</summary>
    public long A, B, LinkId; public string AText = "", BText = "", Level = "", Kind = "", Link = ""; public double Deep; public bool Done;
    /// <summary>两个构件外框重叠的那一块（英尺）：最小 XYZ、最大 XYZ。</summary>
    public double[] Box = new double[6];
    public string Key => $"{Math.Min(A, B)}-{Math.Max(A, B)}-{LinkId}";
}

/// <summary>管线碰撞检查的界面：上面一行选查什么，中间清单，下面按钮。只管长相，不碰 Revit。</summary>
internal sealed class ClashView : Panel
{
    public const int W = 960, H = 560;
    public static readonly string[] Scopes = { "图上选中的", "当前视图里的", "整个模型" };
    public readonly ComboBox Scope = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    public readonly CheckBox Mep = new CheckBox { Text = "别的管线", Checked = true }, Frame = new CheckBox { Text = "梁柱基础", Checked = true }, Wall = new CheckBox { Text = "墙和楼板" }, Link = new CheckBox { Text = "链接模型", Checked = true };
    public readonly Button Go = new Button { Text = "开始检查" }, Prev = new Button { Text = "上一处" }, Next = new Button { Text = "下一处" }, Again = new Button { Text = "改完复查" }, Pick = new Button { Text = "选中相撞的" }, Save = new Button { Text = "导出表格" }, Set = new Button { Text = "设置…" }, Help = new Button { Text = "怎么用" };
    public readonly KitTable<ClashRow> Table = new KitTable<ClashRow>(("管线", 235), ("碰到", 235), ("楼层", 60), ("重叠 mm", 74), ("链接文件", 84))
    {
        Cell = (r, c) => c switch { 0 => r.AText, 1 => r.BText, 2 => r.Level, 3 => r.Deep.ToString("0"), _ => r.Link }, SortKey = (r, c) => c == 3 ? r.Deep : null,
        Match = (r, q) => (r.AText + r.BText + r.Level + r.Link).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0,
        GetOn = r => r.Done, SetOn = (r, v) => r.Done = v, GroupOf = r => r.Kind, Empty = "选好查哪些，点「开始检查」。", Hint = "搜索名称、编号、楼层", Dock = DockStyle.Fill,
    };

    public ClashView()
    {
        ClientSize = new Size(W, H); Dock = DockStyle.Fill;
        var top = new Panel { Dock = DockStyle.Top, Width = W, Height = 48 }; var foot = new Panel { Dock = DockStyle.Bottom, Width = W, Height = 46 };
        int x = 12; void Lab(string s, int w) { top.Controls.Add(new Label { Text = s, Left = x, Top = 16, Width = w, Height = 20 }); x += w; }
        void Put(Control c, int w, int y = 12, int h = 24) { c.SetBounds(x, y, w, h); top.Controls.Add(c); x += w + 8; }
        Lab("查", 22); Scope.Items.AddRange(Scopes); Scope.SelectedIndex = 1; Put(Scope, 130); Lab("和谁碰", 52); Put(Mep, 82); Put(Frame, 82); Put(Wall, 82); Put(Link, 82);
        Go.SetBounds(W - 124, 8, 112, 32); Go.Anchor = AnchorStyles.Top | AnchorStyles.Right; Look.Main(Go); top.Controls.Add(Go);
        x = 12; foreach (var b in new[] { Prev, Next, Again, Pick, Save }) { b.SetBounds(x, 8, 88, 30); x += 96; foot.Controls.Add(b); }
        x = W - 164; foreach (var b in new[] { Set, Help }) { b.SetBounds(x, 8, 72, 30); b.Anchor = AnchorStyles.Top | AnchorStyles.Right; Look.Link(b); x += 80; foot.Controls.Add(b); }
        const string Tip = "勾上表示处理过了，或者不用管，下次打开还记得。双击一行去图上看。";
        Table.Groups(("mep", "碰管线和设备", Tip), ("frame", "碰梁柱基础", Tip), ("wall", "碰墙和楼板", Tip));
        Controls.Add(Table); Controls.Add(foot); Controls.Add(top); Ready(false);
    }

    /// <summary>有没有清单：没有时，用不上的按钮是灰的。</summary>
    public void Ready(bool rows) { foreach (var b in new[] { Prev, Next, Again, Pick, Save }) b.Enabled = rows; }
    /// <summary>检查中：主按钮变成「停止」，查的范围不能改。</summary>
    public void Running(bool on) { Go.Text = on ? "停止" : "开始检查"; foreach (var c in new Control[] { Scope, Mep, Frame, Wall, Link, Set }) c.Enabled = !on; if (on) Again.Enabled = false; }
}

/// <summary>操作演示。</summary>
internal static class ClashClips
{
    private static readonly Color Idle = Color.FromArgb(148, 158, 172);
    private static void Net(Stage s, bool hit, float dx = 0) { s.Pipe(Idle, 9, 24 + dx, 34, 150 + dx, 34); s.Pipe(hit ? Stage.Orange : Idle, 9, 24 + dx, 72, 150 + dx, 72); s.Pipe(hit ? Stage.Orange : Idle, 9, 88 + dx, 54, 88 + dx, 106); }
    private static void List(Stage s, float t, float from) { string[] r = { "喷淋 DN100 ↔ 风管", "桥架 ↔ 梁 300×700", "消防 DN65 ↔ 风管", "给水 DN50 ↔ 桥架" }; for (int i = 0; i < 4; i++) if (t > from + i * 0.06f) s.Row(i, r[i], null, false, 20, 240, 30); }

    public static readonly Clip[] All =
    {
        new Clip("开始检查", "选查哪些、和谁碰，点「开始检查」。查到一处列一处，不用等全查完，随时能停。", (s, t) =>
        {
            s.Button("开始检查", 176, 4, 84, t is > 0.2f and < 0.28f); List(s, t, 0.34f); s.Click(t, 0.2f, 216, 16); s.Mouse(t, 0.02f, 130, 90, 0.18f, 216, 16); s.Done(t, 0.9f);
        }),
        new Clip("去图上看", "双击一行，图上选中相撞的两个并放大到那里。也可以点「下一处」一个个看。", (s, t) =>
        {
            bool go = t > 0.4f; float k = Stage.Ease(t, 0.4f, 0.6f); s.Row(0, "喷淋 ↔ 风管", null, t > 0.24f, 6, 104); s.Row(1, "桥架 ↔ 梁", null, false, 6, 104); s.Row(2, "消防 ↔ 风管", null, false, 6, 104);
            s.Frame(Stage.Gray, 118, 8, 156, 108); Net(s, go, 108); if (go) s.Frame(Stage.Blue, 196 - 22 - 40 * (1 - k), 72 - 22 - 24 * (1 - k), 44 + 80 * (1 - k), 44 + 48 * (1 - k), 2);
            s.Click(t, 0.24f, 60, 20); s.Click(t, 0.32f, 60, 20); s.Mouse(t, 0.02f, 90, 100, 0.22f, 60, 20);
        }),
        new Clip("改完复查", "改了管以后点「改完复查」，只重查清单里这些，已经好了的自动去掉。", (s, t) =>
        {
            float k = Stage.Ease(t, 0.5f, 0.66f); string[] r = { "喷淋 DN100 ↔ 风管", "桥架 ↔ 梁 300×700", "消防 DN65 ↔ 风管" }; int n = 0; for (int i = 0; i < 3; i++) if (i != 1 || k < 1) { s.Row(n++, r[i], null, i == 1, 20, 240, 8); }
            s.Button("改完复查", 98, 90, 84, t is > 0.34f and < 0.42f, false); s.Click(t, 0.34f, 140, 102); s.Mouse(t, 0.02f, 230, 60, 0.3f, 140, 102); s.Done(t);
        }),
        new Clip("记下处理过的", "处理过的、不用管的打上勾。换天再查，勾还在，不会重复看。", (s, t) =>
        {
            string[] r = { "喷淋 DN100 ↔ 风管", "桥架 ↔ 梁 300×700", "消防 DN65 ↔ 风管", "给水 DN50 ↔ 桥架" }; for (int i = 0; i < 4; i++) s.Row(i, r[i], i < 2 && t > 0.3f + i * 0.2f, false, 20, 240, 26); s.Click(t, 0.3f, 32, 36); s.Click(t, 0.5f, 32, 56); s.Mouse(t, 0.04f, 200, 100, 0.28f, 32, 36, 0.48f, 32, 56); s.Done(t);
        }),
    };
}
