// 天河落 · 图纸集：从布局名里拆编号和图名。
using System.Linq;

namespace Thl.Acad.SheetSet
{
    public static class SheetRules
    {
        /// <summary>「建施-01 一层平面图」→ (建施-01, 一层平面图)；前一段没有数字的不当编号。</summary>
        public static (string No, string Title) Cut(string s) { s = s.Trim(); int k = s.IndexOfAny(new[] { ' ', '　', '_' }); return k <= 0 || !s.Substring(0, k).Any(char.IsDigit) ? ("", s) : (s.Substring(0, k), s.Substring(k + 1).Trim() is var t && t.Length > 0 ? t : s); }
    }
}
