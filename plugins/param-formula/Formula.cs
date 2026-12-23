using System.Globalization;
using System.Text;
using KaifaTools.Kit;

namespace KaifaTools.ParamFormula;

/// <summary>小公式：{参数名}、数字、"文字"、+ - * / % ^、&amp; 连接、比较、and or not、函数。值是 double、string 或 bool。</summary>
internal sealed class Formula
{
    private readonly string _s; private int _i; private readonly Func<string, object> _get; private Formula(string s, Func<string, object> get) { _s = s; _get = get; }
    public static readonly string[] Functions = { "round(数,位数)", "ceil(数,模数)", "floor(数,模数)", "abs()", "sqrt()", "min()", "max()", "if(条件,是,否)", "left(文,n)", "right(文,n)", "mid(文,从1起,n)", "len()", "upper()", "lower()", "trim()", "replace(文,旧,新)", "contains(文,词)", "text(数,\"0.00\")", "num(文)", "pad(数,位数)" };
    /// <summary>算一个构件。get 取参数值：数字返回 double，文字返回 string。</summary>
    public static object Eval(string f, Func<string, object> get) { var p = new Formula(f.Replace('（', '(').Replace('）', ')').Replace('，', ',').Replace('“', '"').Replace('”', '"'), get); var v = p.Or(); p.Ws(); if (p._i < p._s.Length) throw new KitException($"公式里「{p._s.Substring(p._i)}」看不懂"); return v; }
    public static IEnumerable<string> Names(string f) => System.Text.RegularExpressions.Regex.Matches(f, @"\{([^{}]+)\}").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value.Trim()).Distinct();
    public static string Txt(object v) => v switch { double d => Math.Round(d, 6).ToString("0.######", CultureInfo.InvariantCulture), bool b => b ? "是" : "否", _ => v.ToString() ?? "" };
    public static double Num(object v) => v switch { double d => d, bool b => b ? 1 : 0, string s when Csv.Num(s.Trim(), out double d) => d, string s => throw new KitException(s.Length == 0 ? "有空值，不能当数字算" : $"「{s}」不是数字"), _ => 0 };
    private static bool B(object v) => v switch { bool b => b, double d => d != 0, string s => s.Length > 0, _ => false };

    private void Ws() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
    private bool Op(string o) { Ws(); if (string.CompareOrdinal(_s, _i, o, 0, o.Length) != 0) return false; _i += o.Length; return true; }
    private bool Word(string w) { Ws(); if (_i + w.Length > _s.Length || !string.Equals(_s.Substring(_i, w.Length), w, StringComparison.OrdinalIgnoreCase) || _i + w.Length < _s.Length && char.IsLetterOrDigit(_s[_i + w.Length])) return false; _i += w.Length; return true; }
    private object Or() { var v = And(); while (Word("or")) { var r = And(); v = B(v) | B(r); } return v; }
    private object And() { var v = Cmp(); while (Word("and")) { var r = Cmp(); v = B(v) & B(r); } return v; }
    private object Cmp()
    {
        if (Word("not")) return !B(Cmp()); var a = Cat(); foreach (var o in new[] { "<=", ">=", "<>", "!=", "==", "=", "<", ">" }) if (Op(o)) { var b = Cat(); int c = a is string || b is string ? (Csv.Num(Txt(a), out double x) && Csv.Num(Txt(b), out double y) ? x.CompareTo(y) : string.Compare(Txt(a), Txt(b), StringComparison.CurrentCulture)) : Math.Abs(Num(a) - Num(b)) < 1e-9 ? 0 : Num(a).CompareTo(Num(b)); return o switch { "<=" => c <= 0, ">=" => c >= 0, "<>" or "!=" => c != 0, "<" => c < 0, ">" => c > 0, _ => c == 0 }; } return a;
    }
    private object Cat() { var v = Add(); while (Op("&")) v = Txt(v) + Txt(Add()); return v; }
    private object Add() { var v = Mul(); while (true) if (Op("+")) { var r = Mul(); v = v is string s && !Csv.Num(s, out _) || r is string t && !Csv.Num(t, out _) ? Txt(v) + Txt(r) : (object)(Num(v) + Num(r)); } else if (Op("-")) v = Num(v) - Num(Mul()); else return v; }
    private object Mul() { var v = Una(); while (true) if (Op("*") || Op("×")) v = Num(v) * Num(Una()); else if (Op("/") || Op("÷")) { double d = Num(Una()); if (d == 0) throw new KitException("除数是 0"); v = Num(v) / d; } else if (Op("%")) { double d = Num(Una()); if (d == 0) throw new KitException("除数是 0"); v = Num(v) % d; } else return v; }
    private object Una() { if (Op("-")) return -Num(Una()); Op("+"); var v = Atom(); return Op("^") ? Math.Pow(Num(v), Num(Una())) : v; }
    private object Atom()
    {
        Ws(); if (_i >= _s.Length) throw new KitException("公式没写完"); char c = _s[_i]; if (c == '(') { _i++; var v = Or(); if (!Op(")")) throw new KitException("公式少了右括号"); return v; } if (c == '{') { int e = _s.IndexOf('}', _i); if (e < 0) throw new KitException("公式少了 }"); string n = _s.Substring(_i + 1, e - _i - 1).Trim(); _i = e + 1; return _get(n); } if (c == '"') { var b = new StringBuilder(); _i++; while (_i < _s.Length && _s[_i] != '"') b.Append(_s[_i++]); if (_i++ >= _s.Length) throw new KitException("公式少了引号"); return b.ToString(); }
        int a = _i; if (char.IsDigit(c) || c == '.') { while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.')) _i++; return Csv.Num(_s.Substring(a, _i - a), out double d) ? d : throw new KitException("数字写法不对"); } while (_i < _s.Length && char.IsLetter(_s[_i])) _i++; string f = _s.Substring(a, _i - a).ToLowerInvariant(); if (f.Length == 0 || !Op("(")) throw new KitException($"「{(f.Length > 0 ? f : c.ToString())}」看不懂。文字要加引号，参数要加大括号"); var g = new List<object>(); if (f == "if") { return If(); } if (!Op(")")) { do g.Add(Or()); while (Op(",")); if (!Op(")")) throw new KitException("函数少了右括号"); } return Fn(f, g);
    }
    /// <summary>if 只在用到的那一支报错，免得空值参数把另一支也带坏。</summary>
    private object If()
    {
        bool q = B(Or()); if (!Op(",")) throw new KitException("if 要写成 if(条件, 是, 否)"); object? r = null; KitException? er = null; object? Try() { int a = _i; try { return Or(); } catch (KitException ex) { er = ex; _i = a; int d = 0; bool t = false; for (; _i < _s.Length; _i++) { char c = _s[_i]; if (c == '"') t = !t; if (t) continue; if (c == '(') d++; else if (c == ')') { if (d-- == 0) break; } else if (c == ',' && d == 0) break; } return null; } } var x = Try(); var ex1 = er; er = null; if (!Op(",")) throw new KitException("if 要写成 if(条件, 是, 否)"); var y = Try(); var ex2 = er; if (!Op(")")) throw new KitException("if 少了右括号"); r = q ? x : y; return r ?? throw (q ? ex1 : ex2)!;
    }
    private static object Fn(string f, List<object> g)
    {
        void N(int a, int b) { if (g.Count < a || g.Count > b) throw new KitException($"{f}() 的参数个数不对"); } double D(int i, double def = 0) => i < g.Count ? Num(g[i]) : def; string S(int i) => Txt(g[i]); int I(int i) => (int)Math.Round(D(i)); switch (f)
        {
            case "round": N(1, 2); { int k = (int)D(1); double p = Math.Pow(10, k); return Math.Round(D(0) * p + (D(0) >= 0 ? 1e-9 : -1e-9), MidpointRounding.AwayFromZero) / p; } case "ceil": N(1, 2); return Math.Ceiling(D(0) / D(1, 1) - 1e-9) * D(1, 1); case "floor": N(1, 2); return Math.Floor(D(0) / D(1, 1) + 1e-9) * D(1, 1); case "abs": N(1, 1); return Math.Abs(D(0)); case "sqrt": N(1, 1); return D(0) < 0 ? throw new KitException("负数不能开方") : Math.Sqrt(D(0)); case "min": N(1, 99); return g.Min(Num); case "max": N(1, 99); return g.Max(Num);
            case "left": N(2, 2); return S(0).Substring(0, Math.Max(0, Math.Min(I(1), S(0).Length))); case "right": N(2, 2); { int n = Math.Max(0, Math.Min(I(1), S(0).Length)); return S(0).Substring(S(0).Length - n); } case "mid": N(2, 3); { int a = Math.Max(0, I(1) - 1); return a >= S(0).Length ? "" : g.Count > 2 ? S(0).Substring(a, Math.Max(0, Math.Min(I(2), S(0).Length - a))) : S(0).Substring(a); } case "len": N(1, 1); return (double)S(0).Length; case "upper": N(1, 1); return S(0).ToUpperInvariant(); case "lower": N(1, 1); return S(0).ToLowerInvariant(); case "trim": N(1, 1); return S(0).Trim(); case "replace": N(3, 3); return S(1).Length == 0 ? S(0) : S(0).Replace(S(1), S(2)); case "contains": N(2, 2); return S(0).IndexOf(S(1), StringComparison.OrdinalIgnoreCase) >= 0; case "num": N(1, 1); { var m = System.Text.RegularExpressions.Regex.Match(S(0), @"-?\d+(\.\d+)?"); return m.Success ? Num(m.Value) : throw new KitException($"「{S(0)}」里没有数字"); } case "pad": N(2, 2); return I(0).ToString("D" + Math.Max(1, Math.Min(20, I(1)))); case "text": N(2, 2); try { return D(0).ToString(S(1), CultureInfo.InvariantCulture); } catch (FormatException) { throw new KitException("text() 的格式不对"); }
            default: throw new KitException($"没有 {f}() 这个函数");
        }
    }
}
