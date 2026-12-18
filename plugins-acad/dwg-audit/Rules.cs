// 天河落 · DWG 规范审图（dwg-audit）的纯规则部分：不引用 AutoCAD，可离线测试（tests/AcadAuditTest）。
// 输入是图里的一段文字，输出是问题列表：实测值 + 规范阈值 + 条文号。
// 思路参考 2sellyogurt/AI-CAD-Audit-System（中国规范审图）、bim-compliance-checker（确定性规则），代码独立编写。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Thl.Acad.Audit
{
    public enum Level { Error, Data, Hint }

    public class Issue
    {
        public string Rule, Measured, Required, Clause, Note, Text;
        public Level Level;
        public string LevelText => Level == Level.Error ? "违规" : Level == Level.Data ? "缺信息" : "提示";
        public override string ToString() => $"[{LevelText}] {Rule}：{Measured}，要求 {Required}（{Clause}）{(string.IsNullOrEmpty(Note) ? "" : " " + Note)}";
    }

    public class AuditOptions
    {
        public bool FireDoor = true, Stair = true, NetHeight = true, Railing = true, Codes = true;
        public double DoorMinMm = 900, NetHeightMinM = 2.0, RailingMinMm = 1050, TreadMinMm = 260, RiserMaxMm = 175;
        public string StairProfile = "其他建筑楼梯";

        public static readonly string[][] StairProfiles =
        {
            new[] { "其他建筑楼梯", "260", "175" }, new[] { "住宅公共楼梯", "260", "175" }, new[] { "住宅套内楼梯", "220", "200" },
            new[] { "人员密集且竖向交通繁忙的建筑、大中学校", "280", "165" }, new[] { "宿舍（小学宿舍除外）", "270", "165" },
            new[] { "小学校", "260", "150" }, new[] { "托儿所、幼儿园", "260", "130" }, new[] { "老年人住宅建筑", "300", "150" },
            new[] { "老年人公共建筑", "320", "130" }, new[] { "超高层建筑核心筒内楼梯", "250", "180" }, new[] { "检修及内部服务楼梯", "220", "200" },
        };

        public void ApplyProfile(string name)
        {
            var p = StairProfiles.FirstOrDefault(x => x[0] == name) ?? StairProfiles[0];
            StairProfile = p[0];
            TreadMinMm = double.Parse(p[1], CultureInfo.InvariantCulture);
            RiserMaxMm = double.Parse(p[2], CultureInfo.InvariantCulture);
        }

        /// <summary>保存成「键=值」文本（net48 没有 System.Text.Json）。</summary>
        public string Save()
        {
            var ic = CultureInfo.InvariantCulture;
            return string.Join("\n", new[]
            {
                "fire_door=" + (FireDoor ? 1 : 0), "stair=" + (Stair ? 1 : 0), "net_height=" + (NetHeight ? 1 : 0),
                "railing=" + (Railing ? 1 : 0), "codes=" + (Codes ? 1 : 0), "door_min_mm=" + DoorMinMm.ToString(ic),
                "net_height_min_m=" + NetHeightMinM.ToString(ic), "railing_min_mm=" + RailingMinMm.ToString(ic), "stair_profile=" + StairProfile,
            }) + "\n";
        }

        public static AuditOptions Load(string text)
        {
            var o = new AuditOptions();
            if (string.IsNullOrEmpty(text)) return o;
            var d = new Dictionary<string, string>();
            foreach (var ln in text.Split('\n'))
            {
                var i = ln.IndexOf('=');
                if (i > 0) d[ln.Substring(0, i).Trim()] = ln.Substring(i + 1).Trim();
            }
            bool B(string k, bool def) => d.TryGetValue(k, out var v) ? v == "1" : def;
            double D(string k, double def) => d.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : def;
            o.FireDoor = B("fire_door", true); o.Stair = B("stair", true); o.NetHeight = B("net_height", true);
            o.Railing = B("railing", true); o.Codes = B("codes", true);
            o.DoorMinMm = D("door_min_mm", 900); o.NetHeightMinM = D("net_height_min_m", 2.0); o.RailingMinMm = D("railing_min_mm", 1050);
            o.ApplyProfile(d.TryGetValue("stair_profile", out var sp) ? sp : "其他建筑楼梯");
            return o;
        }
    }

    public static class Rules
    {
        public const string Disclaimer = "自动审图只作定位辅助：图上文字写法五花八门，认不出或误认都有可能；模糊条文机器判不了。" +
                                         "2023-06-01 起 GB 55037-2022《建筑防火通用规范》实施，GB 50016 中对应强制性条文废止，请按现行条文核对。所有结论人工复核后才能用于报审。";

        // 已被替代的常用标准：编号 → (最低有效年份, 现行版本)
        static readonly Dictionary<string, Tuple<int, string>> Superseded = new Dictionary<string, Tuple<int, string>>
        {
            { "GB50016", Tuple.Create(2014, "GB 50016-2014(2018年版)，强制条文以 GB 55037-2022 为准") },
            { "GB50045", Tuple.Create(9999, "已并入 GB 50016-2014(2018年版)") },
            { "GBJ16", Tuple.Create(9999, "已被 GB 50016-2014(2018年版) 替代") },
            { "GB50352", Tuple.Create(2019, "GB 50352-2019") },
            { "GB50096", Tuple.Create(2011, "GB 50096-2011") },
            { "GB50222", Tuple.Create(2017, "GB 50222-2017") },
            { "GB50067", Tuple.Create(2014, "GB 50067-2014") },
            { "GB50084", Tuple.Create(2017, "GB 50084-2017") },
            { "GB50116", Tuple.Create(2013, "GB 50116-2013") },
            { "GB50015", Tuple.Create(2019, "GB 50015-2019") },
            { "GB50052", Tuple.Create(2009, "GB 50052-2009") },
            { "GB50019", Tuple.Create(2015, "工业建筑 GB 50019-2015；民用建筑 GB 50736-2012") },
            { "GB50763", Tuple.Create(2012, "GB 50763-2012") },
        };

        static readonly Regex RxDoor = new Regex(@"(?<![A-Za-z])(G?FM|FHM)\s*(甲|乙|丙)?\s*[-_]?\s*(\d{4})(?!\d)", RegexOptions.IgnoreCase);
        static readonly Regex RxCode = new Regex(@"(GBJ|GB|JGJ|CJJ)\s*/?\s*T?\s*(\d{2,5})\s*[-—–－]\s*(\d{2,4})(?!\d)", RegexOptions.IgnoreCase);
        static readonly Regex RxNet = new Regex(@"净高\s*[:：=＝≥>]?\s*(\d+(?:\.\d+)?)\s*(mm|m|M|米)?");
        static readonly Regex RxNum3 = new Regex(@"(?<!\d)(\d{3})(?!\d)");
        static readonly Regex RxRail = new Regex(@"(栏杆|护栏|栏板)[^0-9]{0,8}?(\d+(?:\.\d+)?)\s*(mm|m|M|米)?");

        public static string Normalize(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                if (ch >= '０' && ch <= '９') sb.Append((char)(ch - '０' + '0'));
                else if (ch >= 'Ａ' && ch <= 'Ｚ') sb.Append((char)(ch - 'Ａ' + 'A'));
                else if (ch == '×' || ch == '*' || ch == 'Ｘ') sb.Append('x');
                else if (ch == '\u3000') sb.Append(' ');
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        static string Mm(double v) => v.ToString("0", CultureInfo.InvariantCulture) + "mm";
        static string M(double v) => v.ToString("0.00", CultureInfo.InvariantCulture) + "m";

        static Issue New(string rule, Level lv, string measured, string required, string clause, string note, string text) =>
            new Issue { Rule = rule, Level = lv, Measured = measured, Required = required, Clause = clause, Note = note, Text = text };

        /// <summary>审一段文字（单行文字、多行文字、属性值）。</summary>
        public static List<Issue> Check(string raw, AuditOptions o)
        {
            var res = new List<Issue>();
            var s = Normalize(raw);
            if (s.Trim().Length == 0) return res;
            if (o.FireDoor) Door(s, o, res);
            if (o.Stair) Stair(s, o, res);
            if (o.NetHeight) Net(s, o, res);
            if (o.Railing) Rail(s, o, res);
            if (o.Codes) Codes(s, res);
            return res;
        }

        static void Door(string s, AuditOptions o, List<Issue> res)
        {
            foreach (Match m in RxDoor.Matches(s))
            {
                var mark = m.Value.Trim();
                var grade = m.Groups[2].Value;
                var w = int.Parse(m.Groups[3].Value.Substring(0, 2), CultureInfo.InvariantCulture) * 100;
                if (grade.Length == 0)
                {
                    res.Add(New("防火门等级", Level.Data, mark, "编号注明甲/乙/丙级", "GB 50016-2014(2018年版) 第6.5.1条；GB 12955", "防火门编号看不出耐火等级", mark));
                    continue;
                }
                if (grade != "丙" && w < o.DoorMinMm)
                    res.Add(New("疏散门净宽", Level.Hint, mark + " 洞宽约 " + Mm(w), "≥" + Mm(o.DoorMinMm), "GB 50016-2014(2018年版) 第5.5.18条",
                        "按编号前两位推算洞口宽；若是疏散门需核对净宽，管井检修门可忽略", mark));
            }
        }

        static void Stair(string s, AuditOptions o, List<Issue> res)
        {
            if (s.IndexOf("踏步", StringComparison.Ordinal) < 0) return;
            var nums = RxNum3.Matches(s).Cast<Match>().Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
            var risers = nums.Where(n => n >= 100 && n < 220).ToList();
            var treads = nums.Where(n => n >= 220 && n <= 400).ToList();
            var clause = "GB 50352-2019 第6.8.10条（" + o.StairProfile + "）";
            foreach (var r in risers.Distinct())
                if (r > o.RiserMaxMm + 1e-6)
                    res.Add(New("踏步高度", Level.Error, Mm(r), "≤" + Mm(o.RiserMaxMm), clause, "", s.Trim()));
            foreach (var t in treads.Distinct())
                if (t < o.TreadMinMm - 1e-6)
                    res.Add(New("踏步宽度", Level.Error, Mm(t), "≥" + Mm(o.TreadMinMm), clause, "", s.Trim()));
        }

        static void Net(string s, AuditOptions o, List<Issue> res)
        {
            foreach (Match m in RxNet.Matches(s))
            {
                var v = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var unit = m.Groups[2].Value.ToLowerInvariant();
                var meters = unit == "mm" || (unit.Length == 0 && v > 20) ? v / 1000.0 : v;
                if (meters < o.NetHeightMinM - 1e-6)
                    res.Add(New("净高", Level.Error, M(meters), "≥" + M(o.NetHeightMinM), "GB 50352-2019 第6.3.2条",
                        "车库车道一般按 JGJ 100-2015 第4.2.5条（小型车 ≥2.20m）另核", s.Trim()));
            }
        }

        static void Rail(string s, AuditOptions o, List<Issue> res)
        {
            if (s.IndexOf("高", StringComparison.Ordinal) < 0) return;
            foreach (Match m in RxRail.Matches(s))
            {
                var v = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                var unit = m.Groups[3].Value.ToLowerInvariant();
                var mm = unit == "m" || unit == "米" || (unit.Length == 0 && v < 5) ? v * 1000 : v;
                if (mm < 300 || mm > 3000) continue;   // 不像栏杆高度
                if (mm < o.RailingMinMm - 1e-6)
                    res.Add(New("栏杆高度", Level.Error, Mm(mm), "≥" + Mm(o.RailingMinMm), "GB 50352-2019 第6.7.3条",
                        "临空高度 24m 及以上要求 1100mm；楼梯扶手另按第6.8.8条", s.Trim()));
            }
        }

        public static int FullYear(string y)
        {
            var n = int.Parse(y, CultureInfo.InvariantCulture);
            if (y.Length <= 2) return n > 50 ? 1900 + n : 2000 + n;
            return n;
        }

        static void Codes(string s, List<Issue> res)
        {
            foreach (Match m in RxCode.Matches(s))
            {
                var key = m.Groups[1].Value.ToUpperInvariant() + m.Groups[2].Value;
                if (!Superseded.TryGetValue(key, out var info)) continue;
                var year = FullYear(m.Groups[3].Value);
                if (year >= info.Item1) continue;
                res.Add(New("引用已作废规范", Level.Error, m.Value.Trim(), info.Item2, "现行标准", "设计说明里引用的版本已被替代", m.Value.Trim()));
            }
        }

        /// <summary>整张图的提示：引用了 GB 50016 但没提 GB 55037。</summary>
        public static Issue DrawingLevel(IEnumerable<string> allTexts)
        {
            bool cites16 = false, cites55037 = false;
            foreach (var t in allTexts)
            {
                var s = Normalize(t).Replace(" ", "");
                if (s.IndexOf("GB50016", StringComparison.OrdinalIgnoreCase) >= 0) cites16 = true;
                if (s.IndexOf("GB55037", StringComparison.OrdinalIgnoreCase) >= 0) cites55037 = true;
            }
            if (cites16 && !cites55037)
                return New("防火通用规范", Level.Hint, "引用了 GB 50016，未见 GB 55037", "补充引用 GB 55037-2022", "GB 55037-2022（2023-06-01 实施）",
                    "建筑防火通用规范实施后 GB 50016 的强制性条文废止", "");
            return null;
        }

        public static string Csv(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

        public static string JsonStr(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var ch in s ?? "")
            {
                if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch);
                else if (ch == '\n') sb.Append("\\n");
                else if (ch == '\r') sb.Append("\\r");
                else if (ch == '\t') sb.Append("\\t");
                else if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                else sb.Append(ch);
            }
            return sb.Append('"').ToString();
        }
    }
}
