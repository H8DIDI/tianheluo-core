using System.Drawing;
using System.Windows.Forms;

namespace KaifaTools.DimSplitMerge;

internal enum DimAction { SplitAt, SplitAll, Merge, Total }

/// <summary>四个大按钮选一个动作。</summary>
internal sealed class ActionForm : Form
{
    public DimAction Action { get; private set; }

    public ActionForm(int selected)
    {
        Text = "尺寸拆分合并";
        Font = new Font("Microsoft YaHei UI", 9F);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        ClientSize = new Size(420, 262);
        int y = 12;
        string sel = selected > 0 ? $"（用已选中的 {selected} 条）" : "";
        foreach (var (a, t) in new[]
        {
            (DimAction.SplitAt, "在点选的界线处断成两条"),
            (DimAction.SplitAll, "全部拆成单段" + sel),
            (DimAction.Merge, "几条合并成一条" + (selected > 1 ? sel : "")),
            (DimAction.Total, "加一条总尺寸"),
        })
        {
            var b = new Button { Text = t, Left = 12, Top = y, Width = 396, Height = 44, FlatStyle = FlatStyle.System };
            b.Click += (_, _) => { Action = a; DialogResult = DialogResult.OK; };
            Controls.Add(b);
            y += 50;
        }
        Controls.Add(new Label { Text = "合并后放在其中第一条的位置。有锁定、等分约束的尺寸不动。", Left = 12, Top = y + 4, Width = 396, Height = 36, ForeColor = Color.Gray });
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel; };
        DpiFit.Apply(this);
    }
}
