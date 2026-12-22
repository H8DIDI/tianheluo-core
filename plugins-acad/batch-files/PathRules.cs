// 天河落 · 图纸批量处理：参照路径怎么改。不引用 AutoCAD，可以离线测试。路径按 Windows 写法处理。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.Batch
{
    public class RefItem
    {
        public string Kind = "", Name = "", Path = "", New = ""; public bool Found;
        public object Ref;
    }

    public class PathOptions
    {
        public bool Relative;                       // 改成相对路径
        public string From = "", To = "";           // 路径里的一段换成另一段
        public string SearchDir = "";               // 找不到的，到这个文件夹（含子文件夹）里按文件名找
        public bool Any => Relative || From.Length > 0 || SearchDir.Length > 0;
    }

    public static class PathRules
    {
        static bool Rooted(string p) => p.Length > 1 && (p[1] == ':' || p.StartsWith("\\\\", StringComparison.Ordinal));
        public static string Norm(string p) => (p ?? "").Trim().Replace('/', '\\');
        public static string FileName(string p) { p = Norm(p); return p.Substring(p.LastIndexOf('\\') + 1); }

        /// <summary>按图纸所在文件夹算出完整路径。</summary>
        public static string Full(string dwgDir, string p)
        {
            p = Norm(p); if (!Rooted(p)) p = Norm(dwgDir).TrimEnd('\\') + "\\" + p;
            var unc = p.StartsWith("\\\\", StringComparison.Ordinal); var res = new List<string>();
            foreach (var s in p.Split('\\')) { if (s.Length == 0 || s == ".") continue; if (s == "..") { if (res.Count > (unc ? 2 : 1)) res.RemoveAt(res.Count - 1); } else res.Add(s); }
            return (unc ? "\\\\" : "") + string.Join("\\", res);
        }

        /// <summary>相对路径。不在同一个盘就没法相对，返回原来的完整路径。同一文件夹写成 .\名字。</summary>
        public static string Rel(string dwgDir, string full)
        {
            var a = Full(dwgDir, "").Split('\\').ToList(); var b = Full(dwgDir, full).Split('\\').ToList(); int n = 0;
            while (n < a.Count && n < b.Count - 1 && a[n].Equals(b[n], StringComparison.OrdinalIgnoreCase)) n++;
            var unc = Norm(dwgDir).StartsWith("\\\\", StringComparison.Ordinal); if (n < (unc ? 4 : 1)) return Full(dwgDir, full);     // \\服务器\共享 前面有两个空段
            return (n == a.Count ? ".\\" : string.Concat(Enumerable.Repeat("..\\", a.Count - n))) + string.Join("\\", b.Skip(n));
        }

        /// <summary>算出新路径；不用改或者没办法时返回 null，why 说明原因。exists：文件在不在；find：按文件名到指定文件夹里找。</summary>
        public static string Fix(string dwgDir, string path, PathOptions o, Func<string, bool> exists, Func<string, List<string>> find, out string why)
        {
            why = null; var old = Norm(path); var p = old;
            if (o.From.Length > 0) { var f = Norm(o.From); var i = p.IndexOf(f, StringComparison.OrdinalIgnoreCase); if (i >= 0) p = p.Substring(0, i) + Norm(o.To) + p.Substring(i + f.Length); }
            var full = Full(dwgDir, p); var ok = exists(full);
            if (!ok && p.IndexOf('\\') >= 0 && exists(Full(dwgDir, FileName(p)))) { full = Full(dwgDir, FileName(p)); p = o.Relative ? p : full; ok = true; }      // AutoCAD 自己也会到图纸旁边找
            if (!ok && o.SearchDir.Length > 0)
            {
                var hits = find(FileName(p));
                if (hits.Count == 1) { full = p = Norm(hits[0]); ok = true; }
                else { why = hits.Count == 0 ? "文件夹里没找到同名文件" : $"文件夹里有 {hits.Count} 个同名文件，不知道该用哪个"; }
            }
            if (!ok && why == null) why = p == old ? "找不到这个文件" : "换了以后还是找不到文件";
            if (ok && o.Relative) p = Rel(dwgDir, full);
            if (!ok && p != old) return p;                              // 按规则换了，但文件现在不在：照样列出来，由人决定
            return p == old ? null : p;
        }
    }
}
