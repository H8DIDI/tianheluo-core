// 天河落 · DWG 规范审图：云线形状和旁注文字的纯计算部分，不引用 AutoCAD，可离线测试（tests/AcadAuditTest）。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.Audit
{
    public struct CloudVertex { public double X, Y, Bulge; }

    /// <summary>图上要画的一处标记：同一个对象上的多条问题合成一处。</summary>
    public class Mark
    {
        public int No;
        public List<int> Issues = new List<int>();   // 对应结果列表里的下标
    }

    public static class Cloud
    {
        /// <summary>外凸圆弧的弓高比：0.5 左右和 AutoCAD 自带云线接近。</summary>
        public const double Bulge = 0.5;

        /// <summary>矩形外扩 margin 后，沿边等分成长度约 arc 的圆弧。逆时针走，弧朝外凸。</summary>
        public static List<CloudVertex> Rect(double x0, double y0, double x1, double y1, double margin, double arc)
        {
            if (x1 < x0) { var t = x0; x0 = x1; x1 = t; }
            if (y1 < y0) { var t = y0; y0 = y1; y1 = t; }
            x0 -= margin; y0 -= margin; x1 += margin; y1 += margin;
            double w = x1 - x0, h = y1 - y0;
            if (!(arc > 0)) arc = Math.Max(w, h) / 8;
            // 很长的文字不要画出成百上千个弧
            arc = Math.Max(arc, 2 * (w + h) / 200);
            int nx = Math.Max(2, (int)Math.Round(w / arc)), ny = Math.Max(2, (int)Math.Round(h / arc));
            var res = new List<CloudVertex>();
            // 逆时针走时，正的 bulge 让圆弧落在前进方向的右侧，也就是矩形外侧
            void Side(double ax, double ay, double bx, double by, int n)
            {
                for (int i = 0; i < n; i++)
                    res.Add(new CloudVertex { X = ax + (bx - ax) * i / n, Y = ay + (by - ay) * i / n, Bulge = Bulge });
            }
            Side(x0, y0, x1, y0, nx); Side(x1, y0, x1, y1, ny); Side(x1, y1, x0, y1, nx); Side(x0, y1, x0, y0, ny);
            return res;
        }

        /// <summary>按对象句柄合并：同一段文字查出几条问题，只画一个云线。整张图级别的问题（没有句柄）不画。</summary>
        public static List<Mark> Merge(IList<string> handles)
        {
            var res = new List<Mark>();
            var by = new Dictionary<string, Mark>();
            for (int i = 0; i < handles.Count; i++)
            {
                if (string.IsNullOrEmpty(handles[i])) continue;
                if (!by.TryGetValue(handles[i], out var m))
                {
                    by[handles[i]] = m = new Mark { No = res.Count + 1 };
                    res.Add(m);
                }
                m.Issues.Add(i);
            }
            return res;
        }

        /// <summary>写在云线旁边的文字，每条问题一行。</summary>
        public static List<string> NoteLines(int no, IEnumerable<Issue> issues, bool clause)
        {
            var list = issues.ToList();
            var res = new List<string>();
            for (int i = 0; i < list.Count; i++)
            {
                var x = list[i];
                var s = (i == 0 ? "审" + no + " " : "    ") + x.LevelText + "：" + x.Rule + " " + x.Measured;
                if (!string.IsNullOrEmpty(x.Required)) s += "，要求 " + x.Required;
                if (clause && !string.IsNullOrEmpty(x.Clause)) s += "（" + x.Clause + "）";
                res.Add(s);
            }
            return res;
        }

        /// <summary>多行文字里的特殊字符转义。</summary>
        public static string MTextEscape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("{", "\\{").Replace("}", "\\}");
    }
}
