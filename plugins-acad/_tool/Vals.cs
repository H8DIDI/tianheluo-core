// 天河落 · AutoCAD 工具框架：填好的参数和给用户看的提示。不引用窗口和 AutoCAD，测试里也用。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Thl.Acad
{
    /// <summary>给用户看的话，不是程序错误。</summary>
    public sealed class ToolMsg : Exception { public ToolMsg(string m) : base(m) { } }

    /// <summary>一个功能填好的参数。</summary>
    public sealed class Vals
    {
        public readonly Dictionary<string, string> D = new Dictionary<string, string>();
        public string S(string k) => D.TryGetValue(k, out var v) ? v : "";
        public double N(string k) => double.TryParse(S(k).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        public int I(string k) => (int)Math.Round(N(k));
        public bool B(string k) => S(k) == "1";
        public string[] Lines(string k) => S(k).Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        /// <summary>逗号、空格、分号隔开的一串数。</summary>
        public List<double> Nums(string k) => Split(S(k)).Select(x => double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : throw new ToolMsg($"「{x}」不是数字。")).ToList();
        public static string[] Split(string s) => (s ?? "").Split(new[] { ',', '，', ' ', '\t', ';', '；', '、' }, StringSplitOptions.RemoveEmptyEntries);
        /// <summary>表格一样的多行文字：一行一条，按制表符或逗号分列。</summary>
        public List<string[]> Rows(string k) => Lines(k).Where(l => !l.StartsWith("#")).Select(l => (l.Contains('\t') ? l.Split('\t') : l.Split(',', '，')).Select(x => x.Trim()).ToArray()).ToList();
        public static double Num(string s, string what) => double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : throw new ToolMsg($"{what}「{s}」不是数字。");
    }
}
