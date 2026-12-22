// 天河落 · 规范审图：手动批注的编号、标记和常用意见。不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.Audit
{
    /// <summary>一条手动批注。云线和文字用同一个 Id 连在一起。</summary>
    public class Note
    {
        public static readonly string[] States = { "待改", "已改", "不改" };
        public string Id = "", State = "待改", Major = "", By = "", Date = "", Text = ""; public int No;

        static string C(string s, int n) { s = Regex.Replace(s ?? "", @"[|\r\n]", " ").Trim(); return s.Length > n ? s.Substring(0, n) : s; }
        /// <summary>写进图里对象上的标记。意见本身就是图上的文字，不重复存，图上改了字清单也跟着变。</summary>
        public string Tag => string.Join("|", Id, No.ToString(System.Globalization.CultureInfo.InvariantCulture), State, C(Major, 20), C(By, 30), C(Date, 20));
        public static Note Parse(string tag, string text)
        {
            var p = (tag ?? "").Split('|'); if (p.Length < 6 || !int.TryParse(p[1], out var n)) return null;
            return new Note { Id = p[0], No = n, State = States.Contains(p[2]) ? p[2] : States[0], Major = p[3], By = p[4], Date = p[5], Text = Strip(text) };
        }
        public string Shown => $"批{No} {Text}" + (State == States[0] ? "" : $"（{State}）");
        static string Strip(string s) { s = Regex.Replace((s ?? "").Replace("\r\n", "\n").Trim(), @"^批\d+\s*", ""); return Regex.Replace(s, @"（(?:已改|不改)）$", "").Trim(); }
        public static int Next(IEnumerable<Note> all) => all.Select(n => n.No).DefaultIfEmpty(0).Max() + 1;
    }

    /// <summary>常用意见：一行一条，写成「专业：意见」，没有冒号的算通用。</summary>
    public static class Phrases
    {
        public static readonly string[] Default =
        {
            "通用：此处标注与平面图不一致，请核对。", "通用：缺少标高，请补充。", "通用：缺少定位尺寸，请补充。", "通用：图名或图号与目录不一致，请核对。", "通用：文字重叠，请调整。", "通用：索引的详图找不到，请核对图号。",
            "建筑：门窗编号与门窗表不一致，请核对。", "建筑：房间名称缺漏，请补充。", "建筑：请注明做法或引用的图集页码。", "结构：洞口未注明尺寸和标高，请补充。", "结构：梁编号与配筋图不一致，请核对。", "结构：预留洞与设备图不一致，请核对。",
            "给排水：管径未标注，请补充。", "给排水：管道标高与剖面不一致，请核对。", "给排水：穿墙处未注明套管，请补充。", "暖通：风管尺寸未标注，请补充。", "暖通：风口与吊顶灯具位置冲突，请协调。", "电气：回路编号缺漏，请补充。", "电气：桥架与风管交叉，请注明标高。",
        };
        public static List<(string major, string text)> Parse(IEnumerable<string> lines) => lines.Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal)).Select(l => { var m = Regex.Match(l, @"^([^：:，。,\s]{1,8})[：:]\s*(.+)$"); return m.Success ? (m.Groups[1].Value, m.Groups[2].Value.Trim()) : ("通用", l); }).ToList();
        public static List<(string major, string text)> Find(IEnumerable<(string major, string text)> all, string major, string key) => all.Where(p => (string.IsNullOrEmpty(major) || p.major == major || p.major == "通用") && (key ?? "").Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries).All(k => p.text.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
    }
}
