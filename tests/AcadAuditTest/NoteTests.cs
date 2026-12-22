// 规范审图（dwg-audit）手动批注的测试
using System;
using System.Linq;
using Thl.Acad.Audit;

static class NoteTests
{
    static int _fail;
    static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + "批注 " + name + (ok ? "" : "  " + extra)); if (!ok) _fail++; }

    public static int Run()
    {
        _fail = 0; var n = new Note { Id = "ab12", No = 12, State = "已改", Major = "给|排水", By = "张工", Date = "2026-12-22", Text = "管径未标注\n请补充（见说明）" }; var m = Note.Parse(n.Tag, n.Shown);
        Check("标记存取", m.Id == "ab12" && m.No == 12 && m.State == "已改" && m.Major == "给 排水" && m.By == "张工" && m.Text == n.Text, n.Tag + " / " + m.Text);
        n.State = "待改"; Check("改回待改去掉尾巴", n.Shown == "批12 " + n.Text && Note.Parse(n.Tag, n.Shown).Text == n.Text); Check("图上改过字", Note.Parse(n.Tag, "自己重写的").Text == "自己重写的");
        Check("标记长度够用", new Note { Id = new string('a', 12), No = 9999, Major = new string('专', 99), By = new string('人', 99), Date = new string('9', 99) }.Tag.Length < 120); Check("不是批注", Note.Parse("x", "") == null && Note.Parse("a|b|c|d|e|f", "") == null);
        Check("编号", Note.Next(new Note[0]) == 1 && Note.Next(new[] { n, m, new Note { No = 3 } }) == 13);
        var p = Phrases.Parse(new[] { "给排水：管径未标注", "# 注释", "", "请补充标高：见 3-3 剖面", "没有冒号的一条" }); Check("常用意见", p.Count == 3 && p[0].major == "给排水" && p[2] == ("通用", "没有冒号的一条"), string.Join("|", p));
        var all = Phrases.Parse(Phrases.Default); Check("自带的都分好了", all.Count == Phrases.Default.Length && all.All(x => x.major.Length > 0 && x.text.EndsWith("。"))); Check("按专业和字找", Phrases.Find(all, "结构", "").All(x => x.major == "结构" || x.major == "通用") && Phrases.Find(all, "", "标高 请补充").Count == 2, Phrases.Find(all, "", "标高 请补充").Count);
        return _fail;
    }
}
