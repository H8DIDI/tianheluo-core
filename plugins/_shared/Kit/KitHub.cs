using System.Drawing;
using System.Windows.Forms;

namespace KaifaTools.Kit;

/// <summary>
/// 一个插件有几个动作时的主窗口：左边一排按钮，右边演示，下面写结果。做完一个动作会回到这里，接着做下一个。
/// 不直接用它，用 Ctx.Loop。这里不引用 Revit，方便出样图。
/// </summary>
internal sealed class HubForm : Form
{
    public int Pick = -1; public readonly DemoBox Demo;
    /// <param name="picked">图上已经选中的个数；clear 是点「清空选择」做什么。</param>
    public HubForm(string title, string intro, IReadOnlyList<Clip> items, string say, int last, int picked, Action? clear)
    {
        const int L = 380, R = 312, W = L + R + 36; Text = title; Font = Ui.Font; FormBorderStyle = FormBorderStyle.FixedDialog; StartPosition = FormStartPosition.CenterScreen; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; KeyPreview = true;
        int y = 10; if (intro.Length > 0) { int h = Ui.TextHeight(intro, W - 24); Controls.Add(new Label { Text = intro, Left = 12, Top = y, Width = W - 24, Height = h }); y += h + 2; }
        int top = y; Demo = new DemoBox(items) { Left = L + 24, Top = top, Width = R, Height = 252 };
        for (int i = 0; i < items.Count; i++)
        {
            int k = i; var b = new Button { Text = items[i].Title, Left = 12, Top = y, Width = L, Height = 36, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
            b.Click += (_, _) => { Pick = k; DialogResult = DialogResult.OK; }; Controls.Add(b); Demo.Follow(b, items[i].Title); y += 41; if (i == last) ActiveControl = b;
        }
        if (last >= 0) Demo.Index = last;
        Controls.Add(Demo); y = Math.Max(y, top + 258) + 4;
        var sel = new Label { Left = 12, Top = y + 6, Width = L - 90, Height = 22, AutoEllipsis = true, Text = picked > 0 ? $"图上选中了 {picked} 个，点动作就处理它们。" : "图上没有选中，点动作后再去选。" }; Controls.Add(sel);
        if (picked > 0 && clear != null) { var c = new Button { Text = "清空选择", Left = L - 74, Top = y, Width = 86, Height = 30 }; c.Click += (_, _) => { clear(); c.Visible = false; sel.Text = "图上没有选中，点动作后再去选。"; }; Look.Link(c); Controls.Add(c); }
        var help = HowTo.Button(title, items); help.Left = W - 176; help.Top = y; Look.Link(help); Controls.Add(help);
        var close = new Button { Text = "关闭", Left = W - 100, Top = y, Width = 88, Height = 30, DialogResult = DialogResult.Cancel }; Controls.Add(close); CancelButton = close; y += 36;
        if (say.Length > 0)
        {
            var ls = say.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList(); string one = string.Join(" ", ls); bool cut = Ui.TextHeight(one, W - 100) > 42;
            Controls.Add(new Label { Text = one, Left = 12, Top = y + 2, Width = W - (cut ? 100 : 24), Height = 38, AutoEllipsis = true });
            if (cut) { var more = new Button { Text = "全部内容", Left = W - 88, Top = y + 2, Width = 78, Height = 28 }; more.Click += (_, _) => MessageBox.Show(this, say, title); Look.Link(more); Controls.Add(more); }
            y += 42;
        }
        ClientSize = new Size(W, y + 6); Look.Apply(this); DpiFit.Apply(this);
    }
}
