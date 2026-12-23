// 天河落 · 批量改文件名的规则。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.FileKit
{
    public static class NameRules
    {
        /// <summary>{名} 原名、{号} 序号、{日期}、{文件夹}，其余从 more 里取；取不到就把名字记进 miss。</summary>
        public static string Fill(string t, string file, string no, Func<string, string> more, ICollection<string> miss) => Regex.Replace(t, @"\{([^{}]+)\}", m =>
        {
            var k = m.Groups[1].Value.Trim(); switch (k) { case "名": return Path.GetFileNameWithoutExtension(file); case "号": return no; case "日期": return DateTime.Now.ToString("yyyyMMdd"); case "文件夹": return Path.GetFileName(Path.GetDirectoryName(file) ?? ""); }
            var v = more?.Invoke(k); if (string.IsNullOrWhiteSpace(v)) { miss?.Add(k); return ""; } return v.Trim();
        });
        /// <summary>一行一条「原来=换成」，按先后替换。</summary>
        public static string Swap(string name, IEnumerable<string> rules, bool regex) { foreach (var r in rules) { int k = r.IndexOf('='); if (k <= 0) throw new ToolMsg($"替换规则「{r}」要写成 原来=换成。"); string a = r.Substring(0, k), b = r.Substring(k + 1); try { name = regex ? Regex.Replace(name, a, b) : name.Replace(a, b); } catch (ArgumentException) { throw new ToolMsg($"「{a}」不是正确的正则表达式。"); } } return name; }
        public static string Clean(string s) { foreach (var c in Path.GetInvalidFileNameChars().Concat("\\/:*?\"<>|\r\n\t")) s = s.Replace(c, '_'); return s.Trim().TrimEnd('.'); }

        /// <summary>检查新名字：空的、重复的、和不改名的文件撞车的都给出原因。互相对调名字没问题。</summary>
        public static string[] Check(IList<(string Old, string New)> l, Func<string, bool> exists)
        {
            var olds = new HashSet<string>(l.Select(x => x.Old), StringComparer.OrdinalIgnoreCase); var n = l.GroupBy(x => x.New, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            return l.Select(x => Path.GetFileNameWithoutExtension(x.New).Length == 0 ? "新名字是空的" : x.Old == x.New ? "不用改" : n[x.New] > 1 ? "和别的新名字重复" : !olds.Contains(x.New) && exists(x.New) ? "已经有这个文件" : "").ToArray();
        }
        /// <summary>先全部改成临时名再改成新名，对调名字也不会冲突。中途失败就全部改回去。</summary>
        public static void Move(IList<(string Old, string New)> l)
        {
            var tag = ".thl" + Guid.NewGuid().ToString("N").Substring(0, 6); var done = new Stack<(string From, string To)>(); void Go(string a, string b) { File.Move(a, b); done.Push((a, b)); }
            try { foreach (var x in l) Go(x.Old, x.Old + tag); foreach (var x in l) Go(x.Old + tag, x.New); } catch { while (done.Count > 0) { var (a, b) = done.Pop(); try { File.Move(b, a); } catch (IOException) { } } throw; }
        }
    }
}
