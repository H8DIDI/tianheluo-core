using System.Globalization;
using System.Text;
using KaifaTools.Kit;

namespace KaifaTools.MepIso;

internal readonly struct P3 { public readonly double X, Y, Z; public P3(double x, double y, double z) { X = x; Y = y; Z = z; } public double To(P3 b) => Math.Sqrt((X - b.X) * (X - b.X) + (Y - b.Y) * (Y - b.Y) + (Z - b.Z) * (Z - b.Z)); }

/// <summary>PCF 里的一个部件：种类、端点（坐标 mm、公称直径 mm）、中心点、编码和名称。</summary>
internal sealed class PcfPart { public string Kind = "PIPE", Code = "", Name = ""; public List<(P3 P, double Dn)> Ends = new List<(P3, double)>(); public P3? Center; public (P3 P, double Dn)? Branch; public double Angle; }

internal static class IsoMath
{
    /// <summary>轴测投影：0 正等测（30°），1 国内系统图常用的 45° 斜轴测。</summary>
    public static P2 Project(P3 p, int kind) => kind == 0 ? new P2((p.X - p.Y) * Math.Cos(Math.PI / 6), p.Z + (p.X + p.Y) * 0.5) : new P2(p.X + p.Y * Math.Sqrt(0.5), p.Z + p.Y * Math.Sqrt(0.5));

    public static string Pcf(string line, IEnumerable<PcfPart> parts)
    {
        var s = new StringBuilder(); string N(double v) => v.ToString("0.0###", CultureInfo.InvariantCulture); string P(P3 p, double dn) => $"{N(p.X)} {N(p.Y)} {N(p.Z)} {N(dn)}"; var codes = new Dictionary<string, string>();
        s.Append("ISOGEN-FILES ISOGEN.FLS\r\nUNITS-BORE MM\r\nUNITS-CO-ORDS MM\r\nUNITS-WEIGHT KGS\r\nUNITS-BOLT-DIA MM\r\nUNITS-BOLT-LENGTH MM\r\n").Append("PIPELINE-REFERENCE ").Append(line).Append("\r\n");
        foreach (var p in parts)
        {
            if (!codes.TryGetValue(p.Name, out var c)) codes[p.Name] = c = p.Code != "" ? p.Code : "ITEM-" + (codes.Count + 1).ToString("000"); s.Append(p.Kind).Append("\r\n"); foreach (var e in p.Ends) s.Append("    END-POINT ").Append(P(e.P, e.Dn)).Append("\r\n"); if (p.Center is { } m) s.Append("    CENTRE-POINT ").Append($"{N(m.X)} {N(m.Y)} {N(m.Z)}").Append("\r\n"); if (p.Branch is { } b) s.Append("    BRANCH1-POINT ").Append(P(b.P, b.Dn)).Append("\r\n"); if (p.Kind == "ELBOW") s.Append("    ANGLE ").Append(((int)Math.Round(p.Angle * 100)).ToString()).Append("\r\n"); s.Append("    ITEM-CODE ").Append(c).Append("\r\n");
        }
        s.Append("MATERIALS\r\n"); foreach (var c in codes) s.Append("ITEM-CODE ").Append(c.Value).Append("\r\n    DESCRIPTION ").Append(c.Key).Append("\r\n"); return s.ToString();
    }
}
