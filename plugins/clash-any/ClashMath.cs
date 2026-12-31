using System.IO;
using System.IO.Compression;
using System.Text;

namespace KaifaTools.ClashAny;

/// <summary>不碰 Revit 的部分：粗筛、键、BCF。盒子是 (x0,y0,z0,x1,y1,z1)。</summary>
internal static class ClashMath
{
    /// <summary>两个构件的标识拼成键，和先后无关。</summary>
    public static string Key(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
    public static bool Near(double[] a, double[] b, double gap) { for (int i = 0; i < 3; i++) if (a[i] - gap > b[i + 3] || b[i] - gap > a[i + 3]) return false; return true; }
    /// <summary>外框最浅的那个方向重叠多少；没挨上是负数。</summary>
    public static double Deep(double[] a, double[] b) => Enumerable.Range(0, 3).Min(i => Math.Min(a[i + 3], b[i + 3]) - Math.Max(a[i], b[i]));
    /// <summary>相交部分的盒子；差一点没碰上时取两者之间的缝。</summary>
    public static double[] Overlap(double[] a, double[] b)
    {
        var r = new double[6]; for (int i = 0; i < 3; i++) { double l = Math.Max(a[i], b[i]), h = Math.Min(a[i + 3], b[i + 3]); r[i] = Math.Min(l, h); r[i + 3] = Math.Max(l, h); }
        return r;
    }

    /// <summary>按平面网格粗筛可能相碰的下标对。</summary>
    public static IEnumerable<(int, int)> Pairs(IList<double[]> A, IList<double[]> B, double gap, double cell)
    {
        var g = new Dictionary<(int, int), List<int>>();
        IEnumerable<(int, int)> Cells(double[] x) { for (int i = (int)Math.Floor((x[0] - gap) / cell); i <= (int)Math.Floor((x[3] + gap) / cell); i++) for (int j = (int)Math.Floor((x[1] - gap) / cell); j <= (int)Math.Floor((x[4] + gap) / cell); j++) yield return (i, j); }
        for (int k = 0; k < B.Count; k++) foreach (var c in Cells(B[k])) { if (!g.TryGetValue(c, out var l)) g[c] = l = new List<int>(); l.Add(k); }
        var seen = new HashSet<int>();
        for (int i = 0; i < A.Count; i++) { seen.Clear(); foreach (var c in Cells(A[i])) if (g.TryGetValue(c, out var l)) foreach (int k in l) if (seen.Add(k) && Near(A[i], B[k], gap)) yield return (i, k); }
    }

    /// <summary>GUID → 22 位 IFC GlobalId（和 Revit 导出 IFC 时一致）。</summary>
    public static string IfcGuid(Guid g)
    {
        const string C = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$"; string bits = string.Concat(g.ToString("N").Select(c => Convert.ToString(Convert.ToInt32(c.ToString(), 16), 2).PadLeft(4, '0'))).PadLeft(132, '0');
        return string.Concat(Enumerable.Range(0, 22).Select(i => C[Convert.ToInt32(bits.Substring(i * 6, 6), 2)]));
    }

    public sealed class Topic { public string Title = "", Desc = "", Label = ""; public List<(string Guid, string Id)> Parts = new List<(string, string)>(); public double[] Box = new double[6]; }

    private static string X(string s) => System.Security.SecurityElement.Escape(new string(s.Where(c => c >= ' ' || c == '\n').ToArray())) ?? "";

    /// <summary>写 BCF 2.1，Navisworks、Solibri、BIMcollab 都能打开。Box 单位是米。</summary>
    public static void Bcf(string path, IEnumerable<Topic> topics, string project, DateTime utc)
    {
        const string H = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"; if (File.Exists(path)) File.Delete(path);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create); void Add(string n, string s) { using var w = new StreamWriter(z.CreateEntry(n).Open(), new UTF8Encoding(false)); w.Write(s); }
        string P(string tag, double x, double y, double q) => FormattableString.Invariant($"<{tag}><X>{x:0.0000}</X><Y>{y:0.0000}</Y><Z>{q:0.0000}</Z></{tag}>"); string date = utc.ToString("yyyy-MM-ddTHH:mm:ssZ");
        Add("bcf.version", H + "<Version VersionId=\"2.1\"><DetailedVersion>2.1</DetailedVersion></Version>");
        Add("project.bcfp", H + $"<ProjectExtension><Project ProjectId=\"{Guid.NewGuid()}\"><Name>{X(project)}</Name></Project><ExtensionSchema></ExtensionSchema></ProjectExtension>");
        foreach (var t in topics)
        {
            var id = Guid.NewGuid(); var b = t.Box; double r = Math.Max(1.5, Enumerable.Range(0, 3).Max(i => b[i + 3] - b[i]) * 1.5), cx = (b[0] + b[3]) / 2, cy = (b[1] + b[4]) / 2, cz = (b[2] + b[5]) / 2, n = 1 / Math.Sqrt(3);
            Add(id + "/markup.bcf", H + $"<Markup><Topic Guid=\"{id}\" TopicType=\"Issue\" TopicStatus=\"Open\"><Title>{X(t.Title)}</Title><Priority>Normal</Priority><Labels>碰撞</Labels><Labels>{X(t.Label)}</Labels><CreationDate>{date}</CreationDate><CreationAuthor>天河落</CreationAuthor><Description>{X(t.Desc)}</Description></Topic><Viewpoints Guid=\"{Guid.NewGuid()}\"><Viewpoint>viewpoint.bcfv</Viewpoint></Viewpoints></Markup>");
            Add(id + "/viewpoint.bcfv", H + $"<VisualizationInfo Guid=\"{Guid.NewGuid()}\"><Components><Selection>{string.Concat(t.Parts.Select(p => $"<Component IfcGuid=\"{p.Guid}\" OriginatingSystem=\"Revit\" AuthoringToolId=\"{p.Id}\"/>"))}</Selection><Visibility DefaultVisibility=\"true\"/></Components><PerspectiveCamera>{P("CameraViewPoint", cx - r, cy - r, cz + r)}{P("CameraDirection", n, n, -n)}{P("CameraUpVector", 0.408248, 0.408248, 0.816497)}<FieldOfView>60</FieldOfView></PerspectiveCamera></VisualizationInfo>");
        }
    }
}
