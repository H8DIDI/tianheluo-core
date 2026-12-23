using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace KaifaTools.MeshExport;

/// <summary>三角网格写成 PLY、DAE、3MF、OFF、USDZ、STEP（小平面）、DXF（3DFACE）、VRML、X3D、CSV 顶点。坐标 mm，Z 向上。</summary>
internal static class MeshOut
{
    internal sealed class Part { public string Name = ""; public int Rgb = 0xB0B0B0; public double Alpha = 1; public List<double> V = new List<double>(); public List<int> T = new List<int>(); public int Nv => V.Count / 3; public int Nt => T.Count / 3; }
    public static readonly (string Ext, string Name)[] Formats = { ("ply", "PLY（带颜色，点云和扫描软件常用）"), ("dae", "DAE Collada（SketchUp、Blender、Cinema 4D）"), ("3mf", "3MF（三维打印）"), ("usdz", "USDZ（iPhone、iPad 直接看 AR）"), ("stp", "STEP（小平面实体，机械软件）"), ("wrl", "VRML（老软件通用）"), ("x3d", "X3D（网页和科研软件）"), ("dxf", "DXF（三维面，CAD）"), ("off", "OFF（几何处理）") };
    private static string F(double v) => (Math.Abs(v) < 1e-9 ? 0 : v).ToString("0.######", CultureInfo.InvariantCulture);
    private static string X(string s) { var b = new StringBuilder(); foreach (char c in s) if (c >= 32) b.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", _ => c.ToString() }); return b.ToString(); }
    private static (double R, double G, double B) C(int c) => ((c >> 16 & 255) / 255.0, (c >> 8 & 255) / 255.0, (c & 255) / 255.0);
    private static string C3(int c) { var (r, g, b) = C(c); return $"{F(r)} {F(g)} {F(b)}"; }
    private static StreamWriter W(string f) => new StreamWriter(f, false, new UTF8Encoding(false)) { NewLine = "\n" };

    /// <summary>把顶点合并（同一零件里坐标完全一样的点），去掉退化三角形。</summary>
    public static Part Weld(Part p)
    {
        var r = new Part { Name = p.Name, Rgb = p.Rgb, Alpha = p.Alpha }; var d = new Dictionary<(long, long, long), int>(); var map = new int[p.Nv]; for (int i = 0; i < p.Nv; i++) { var k = ((long)Math.Round(p.V[3 * i] * 1000), (long)Math.Round(p.V[3 * i + 1] * 1000), (long)Math.Round(p.V[3 * i + 2] * 1000)); if (!d.TryGetValue(k, out int j)) { j = r.Nv; d[k] = j; r.V.Add(p.V[3 * i]); r.V.Add(p.V[3 * i + 1]); r.V.Add(p.V[3 * i + 2]); } map[i] = j; }
        for (int i = 0; i < p.Nt; i++) { int a = map[p.T[3 * i]], b = map[p.T[3 * i + 1]], c = map[p.T[3 * i + 2]]; if (a != b && b != c && a != c) { r.T.Add(a); r.T.Add(b); r.T.Add(c); } } return r;
    }

    public static void Write(string file, IList<Part> ps, double scale)
    {
        ps = ps.Where(p => p.Nt > 0).ToList(); switch (Path.GetExtension(file).ToLowerInvariant()) { case ".ply": Ply(file, ps, scale); break; case ".dae": Dae(file, ps, scale); break; case ".3mf": Mf3(file, ps); break; case ".usdz": Usdz(file, ps); break; case ".stp": Step(file, ps); break; case ".wrl": Vrml(file, ps, scale); break; case ".x3d": X3d(file, ps, scale); break; case ".dxf": Dxf(file, ps, scale); break; case ".off": Off(file, ps, scale); break; default: throw new NotSupportedException(file); }
    }

    private static void Ply(string f, IList<Part> ps, double s)
    {
        using var fs = File.Create(f); var h = $"ply\nformat binary_little_endian 1.0\nelement vertex {ps.Sum(p => p.Nv)}\nproperty float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nproperty uchar alpha\nelement face {ps.Sum(p => p.Nt)}\nproperty list uchar int vertex_indices\nend_header\n"; var b = Encoding.ASCII.GetBytes(h); fs.Write(b, 0, b.Length); using var w = new BinaryWriter(fs);
        foreach (var p in ps) for (int i = 0; i < p.Nv; i++) { for (int k = 0; k < 3; k++) w.Write((float)(p.V[3 * i + k] * s)); w.Write((byte)(p.Rgb >> 16)); w.Write((byte)(p.Rgb >> 8)); w.Write((byte)p.Rgb); w.Write((byte)Math.Round(p.Alpha * 255)); } int o = 0; foreach (var p in ps) { for (int i = 0; i < p.Nt; i++) { w.Write((byte)3); for (int k = 0; k < 3; k++) w.Write(p.T[3 * i + k] + o); } o += p.Nv; }
    }
    private static void Off(string f, IList<Part> ps, double s) { using var w = W(f); w.WriteLine("OFF"); w.WriteLine($"{ps.Sum(p => p.Nv)} {ps.Sum(p => p.Nt)} 0"); foreach (var p in ps) for (int i = 0; i < p.Nv; i++) w.WriteLine($"{F(p.V[3 * i] * s)} {F(p.V[3 * i + 1] * s)} {F(p.V[3 * i + 2] * s)}"); int o = 0; foreach (var p in ps) { for (int i = 0; i < p.Nt; i++) w.WriteLine($"3 {p.T[3 * i] + o} {p.T[3 * i + 1] + o} {p.T[3 * i + 2] + o} {p.Rgb >> 16 & 255} {p.Rgb >> 8 & 255} {p.Rgb & 255}"); o += p.Nv; } }

    private static void Dae(string f, IList<Part> ps, double s)
    {
        using var w = W(f); var ms = ps.Select(p => (p.Rgb, A: Math.Round(p.Alpha, 2))).Distinct().ToList(); int M(Part p) => ms.IndexOf((p.Rgb, Math.Round(p.Alpha, 2))); string t = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        w.Write($"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<COLLADA xmlns=\"http://www.collada.org/2005/11/COLLADASchema\" version=\"1.4.1\"><asset><created>{t}</created><modified>{t}</modified><unit name=\"unit\" meter=\"{F(0.001 / s)}\"/><up_axis>Z_UP</up_axis></asset><library_effects>"); for (int i = 0; i < ms.Count; i++) w.Write($"<effect id=\"e{i}\"><profile_COMMON><technique sid=\"common\"><lambert><diffuse><color>{C3(ms[i].Rgb)} 1</color></diffuse>" + (ms[i].A < 1 ? $"<transparent opaque=\"A_ONE\"><color>1 1 1 {F(ms[i].A)}</color></transparent><transparency><float>1</float></transparency>" : "") + "</lambert></technique></profile_COMMON></effect>"); w.Write("</library_effects><library_materials>"); for (int i = 0; i < ms.Count; i++) w.Write($"<material id=\"m{i}\" name=\"m{i}\"><instance_effect url=\"#e{i}\"/></material>"); w.Write("</library_materials><library_geometries>");
        for (int g = 0; g < ps.Count; g++) { var p = ps[g]; w.Write($"<geometry id=\"g{g}\" name=\"{X(p.Name)}\"><mesh><source id=\"g{g}p\"><float_array id=\"g{g}a\" count=\"{p.V.Count}\">"); for (int i = 0; i < p.V.Count; i++) { if (i > 0) w.Write(' '); w.Write(F(p.V[i] * s)); } w.Write($"</float_array><technique_common><accessor source=\"#g{g}a\" count=\"{p.Nv}\" stride=\"3\"><param name=\"X\" type=\"float\"/><param name=\"Y\" type=\"float\"/><param name=\"Z\" type=\"float\"/></accessor></technique_common></source><vertices id=\"g{g}v\"><input semantic=\"POSITION\" source=\"#g{g}p\"/></vertices><triangles material=\"m\" count=\"{p.Nt}\"><input semantic=\"VERTEX\" source=\"#g{g}v\" offset=\"0\"/><p>{string.Join(" ", p.T)}</p></triangles></mesh></geometry>"); }
        w.Write("</library_geometries><library_visual_scenes><visual_scene id=\"s\">"); for (int g = 0; g < ps.Count; g++) w.Write($"<node id=\"n{g}\" name=\"{X(ps[g].Name)}\"><instance_geometry url=\"#g{g}\"><bind_material><technique_common><instance_material symbol=\"m\" target=\"#m{M(ps[g])}\"/></technique_common></bind_material></instance_geometry></node>"); w.Write("</visual_scene></library_visual_scenes><scene><instance_visual_scene url=\"#s\"/></scene></COLLADA>");
    }

    private static void Mf3(string f, IList<Part> ps)
    {
        if (File.Exists(f)) File.Delete(f); using var z = ZipFile.Open(f, ZipArchiveMode.Create); void Put(string n, Action<StreamWriter> a) { using var w = new StreamWriter(z.CreateEntry(n).Open(), new UTF8Encoding(false)); w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>"); a(w); }
        Put("[Content_Types].xml", w => w.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"model\" ContentType=\"application/vnd.ms-package.3dmanufacturing-3dmodel+xml\"/></Types>")); Put("_rels/.rels", w => w.Write("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Target=\"/3D/3dmodel.model\" Id=\"rel0\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/></Relationships>"));
        Put("3D/3dmodel.model", w => { var ms = ps.Select(p => p.Rgb).Distinct().ToList(); w.Write("<model unit=\"millimeter\" xml:lang=\"zh-CN\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\"><resources><basematerials id=\"1\">"); foreach (int c in ms) w.Write($"<base name=\"#{c:X6}\" displaycolor=\"#{c:X6}\"/>"); w.Write("</basematerials>"); for (int g = 0; g < ps.Count; g++) { var p = ps[g]; w.Write($"<object id=\"{g + 2}\" name=\"{X(p.Name)}\" pid=\"1\" pindex=\"{ms.IndexOf(p.Rgb)}\" type=\"model\"><mesh><vertices>"); for (int i = 0; i < p.Nv; i++) w.Write($"<vertex x=\"{F(p.V[3 * i])}\" y=\"{F(p.V[3 * i + 1])}\" z=\"{F(p.V[3 * i + 2])}\"/>"); w.Write("</vertices><triangles>"); for (int i = 0; i < p.Nt; i++) w.Write($"<triangle v1=\"{p.T[3 * i]}\" v2=\"{p.T[3 * i + 1]}\" v3=\"{p.T[3 * i + 2]}\"/>"); w.Write("</triangles></mesh></object>"); } w.Write("</resources><build>"); for (int g = 0; g < ps.Count; g++) w.Write($"<item objectid=\"{g + 2}\"/>"); w.Write("</build></model>"); });
    }

    private static void Usdz(string f, IList<Part> ps)
    {
        // AR 查看器按米、Y 向上最稳妥，这里把坐标转好
        var b = new StringBuilder("#usda 1.0\n(\n    defaultPrim = \"Root\"\n    metersPerUnit = 1\n    upAxis = \"Y\"\n)\n\ndef Xform \"Root\" (\n    kind = \"component\"\n)\n{\n"); var ms = ps.Select(p => (p.Rgb, A: Math.Round(p.Alpha, 2))).Distinct().ToList(); b.Append("    def Scope \"Mat\"\n    {\n"); for (int i = 0; i < ms.Count; i++) { var (r, g, l) = C(ms[i].Rgb); b.Append($"        def Material \"M{i}\"\n        {{\n            token outputs:surface.connect = </Root/Mat/M{i}/S.outputs:surface>\n            def Shader \"S\"\n            {{\n                uniform token info:id = \"UsdPreviewSurface\"\n                color3f inputs:diffuseColor = ({F(r)}, {F(g)}, {F(l)})\n                float inputs:roughness = 0.8\n                float inputs:opacity = {F(ms[i].A)}\n                token outputs:surface\n            }}\n        }}\n"); } b.Append("    }\n");
        for (int g = 0; g < ps.Count; g++) { var p = ps[g]; b.Append($"    def Mesh \"P{g}\" (\n        prepend apiSchemas = [\"MaterialBindingAPI\"]\n    )\n    {{\n        uniform bool doubleSided = 1\n        uniform token subdivisionScheme = \"none\"\n        int[] faceVertexCounts = [").Append(string.Join(", ", Enumerable.Repeat("3", p.Nt))).Append("]\n        int[] faceVertexIndices = [").Append(string.Join(", ", p.T)).Append("]\n        point3f[] points = ["); for (int i = 0; i < p.Nv; i++) { if (i > 0) b.Append(", "); b.Append($"({F(p.V[3 * i] / 1000)}, {F(p.V[3 * i + 2] / 1000)}, {F(-p.V[3 * i + 1] / 1000)})"); } b.Append($"]\n        rel material:binding = </Root/Mat/M{ms.IndexOf((p.Rgb, Math.Round(p.Alpha, 2)))}>\n    }}\n"); } b.Append("}\n"); StoreZip(f, "model.usda", new UTF8Encoding(false).GetBytes(b.ToString()));
    }
    /// <summary>USDZ 要求不压缩、数据从 64 字节的整数倍开始。</summary>
    private static void StoreZip(string f, string name, byte[] d)
    {
        uint crc = 0xFFFFFFFF; foreach (byte x in d) { crc ^= x; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; } crc = ~crc; var n = Encoding.ASCII.GetBytes(name); int pad = (64 - (30 + n.Length) % 64) % 64; if (pad is > 0 and < 4) pad += 64; using var w = new BinaryWriter(File.Create(f)); void Head(bool c) { if (c) w.Write((ushort)20); w.Write((ushort)20); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0x5A21); w.Write(crc); w.Write((uint)d.Length); w.Write((uint)d.Length); w.Write((ushort)n.Length); }
        w.Write(0x04034b50u); Head(false); w.Write((ushort)pad); w.Write(n); if (pad > 0) { w.Write((ushort)0x1986); w.Write((ushort)(pad - 4)); w.Write(new byte[pad - 4]); } w.Write(d); long cd = w.BaseStream.Position; w.Write(0x02014b50u); Head(true); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write(0u); w.Write(0u); w.Write(n); long end = w.BaseStream.Position; w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)1); w.Write((uint)(end - cd)); w.Write((uint)cd); w.Write((ushort)0);
    }

    private static string S21(string s) { var b = new StringBuilder(); foreach (char c in s) if (c == '\'') b.Append("''"); else if (c == '\\') b.Append("\\\\"); else if (c is >= ' ' and < (char)127) b.Append(c); else if (c >= 127) b.Append($"\\X2\\{(int)c:X4}\\X0\\"); return b.ToString(); }
    private static void Step(string f, IList<Part> ps)
    {
        using var w = W(f); int n = 0; int E(string s) { w.WriteLine($"#{++n}={s};"); return n; } string R(double v) { string s = F(v); return s.Contains(".") ? s : s + "."; } w.WriteLine("ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION(('faceted brep'),'2;1');\nFILE_NAME('model','" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss") + "',(''),(''),'','Tianheluo','');\nFILE_SCHEMA(('AUTOMOTIVE_DESIGN { 1 0 10303 214 1 1 1 1 }'));\nENDSEC;\nDATA;");
        int ac = E("APPLICATION_CONTEXT('automotive design')"); E($"APPLICATION_PROTOCOL_DEFINITION('international standard','automotive_design',2000,#{ac})"); int pc = E($"PRODUCT_CONTEXT('',#{ac},'mechanical')"), pd = E($"PRODUCT_DEFINITION_CONTEXT('part definition',#{ac},'design')"), mm = E("(LENGTH_UNIT()NAMED_UNIT(*)SI_UNIT(.MILLI.,.METRE.))"), ra = E("(NAMED_UNIT(*)PLANE_ANGLE_UNIT()SI_UNIT($,.RADIAN.))"), sr = E("(NAMED_UNIT(*)SI_UNIT($,.STERADIAN.)SOLID_ANGLE_UNIT())"), un = E($"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(0.01),#{mm},'distance_accuracy_value','')"), gc = E($"(GEOMETRIC_REPRESENTATION_CONTEXT(3)GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT((#{un}))GLOBAL_UNIT_ASSIGNED_CONTEXT((#{mm},#{ra},#{sr}))REPRESENTATION_CONTEXT('',''))"); int o = E("CARTESIAN_POINT('',(0.,0.,0.))"), dz = E("DIRECTION('',(0.,0.,1.))"), dx = E("DIRECTION('',(1.,0.,0.))"), ax = E($"AXIS2_PLACEMENT_3D('',#{o},#{dz},#{dx})"); var items = new List<int> { ax }; var styles = new List<int>(); var col = new Dictionary<int, int>();
        foreach (var p in ps)
        {
            var pt = new int[p.Nv]; for (int i = 0; i < p.Nv; i++) pt[i] = E($"CARTESIAN_POINT('',({R(p.V[3 * i])},{R(p.V[3 * i + 1])},{R(p.V[3 * i + 2])}))"); var fs = new List<int>(); for (int i = 0; i < p.Nt; i++) { int lp = E($"POLY_LOOP('',(#{pt[p.T[3 * i]]},#{pt[p.T[3 * i + 1]]},#{pt[p.T[3 * i + 2]]}))"), bd = E($"FACE_OUTER_BOUND('',#{lp},.T.)"); V3n(p, i, out var nn, out var uu); int dn = E($"DIRECTION('',({R(nn[0])},{R(nn[1])},{R(nn[2])}))"), du = E($"DIRECTION('',({R(uu[0])},{R(uu[1])},{R(uu[2])}))"), ap = E($"AXIS2_PLACEMENT_3D('',#{pt[p.T[3 * i]]},#{dn},#{du})"), pl = E($"PLANE('',#{ap})"); fs.Add(E($"FACE_SURFACE('',(#{bd}),#{pl},.T.)")); } int sh = E($"CLOSED_SHELL('',({string.Join(",", fs.Select(x => "#" + x))}))"), br = E($"FACETED_BREP('{S21(p.Name)}',#{sh})"); items.Add(br);
            if (!col.TryGetValue(p.Rgb, out int st)) { var (r, g, b) = C(p.Rgb); int c = E($"COLOUR_RGB('',{R(r)},{R(g)},{R(b)})"), fc = E($"FILL_AREA_STYLE_COLOUR('',#{c})"), fa = E($"FILL_AREA_STYLE('',(#{fc}))"), sf = E($"SURFACE_STYLE_FILL_AREA(#{fa})"), ss = E($"SURFACE_SIDE_STYLE('',(#{sf}))"), su = E($"SURFACE_STYLE_USAGE(.BOTH.,#{ss})"); st = E($"PRESENTATION_STYLE_ASSIGNMENT((#{su}))"); col[p.Rgb] = st; } styles.Add(E($"STYLED_ITEM('color',(#{st}),#{br})"));
        }
        int rep = E($"FACETED_BREP_SHAPE_REPRESENTATION('',({string.Join(",", items.Select(x => "#" + x))}),#{gc})"), pr = E($"PRODUCT('model','model','',(#{pc}))"), pf = E($"PRODUCT_DEFINITION_FORMATION('','',#{pr})"), pdn = E($"PRODUCT_DEFINITION('design','',#{pf},#{pd})"), pds = E($"PRODUCT_DEFINITION_SHAPE('','',#{pdn})"); E($"SHAPE_DEFINITION_REPRESENTATION(#{pds},#{rep})"); if (styles.Count > 0) E($"MECHANICAL_DESIGN_GEOMETRIC_PRESENTATION_REPRESENTATION('',({string.Join(",", styles.Select(x => "#" + x))}),#{gc})"); w.WriteLine("ENDSEC;\nEND-ISO-10303-21;");
    }

    /// <summary>三角面的单位法向和第一条边的方向。</summary>
    private static void V3n(Part p, int i, out double[] n, out double[] u)
    {
        double[] A(int k) => new[] { p.V[3 * p.T[3 * i + k]], p.V[3 * p.T[3 * i + k] + 1], p.V[3 * p.T[3 * i + k] + 2] }; double[] a = A(0), b = A(1), c = A(2), v = { c[0] - a[0], c[1] - a[1], c[2] - a[2] }; u = new[] { b[0] - a[0], b[1] - a[1], b[2] - a[2] }; n = new[] { u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0] }; void N(double[] x) { double l = Math.Sqrt(x[0] * x[0] + x[1] * x[1] + x[2] * x[2]); if (l > 0) for (int k = 0; k < 3; k++) x[k] /= l; } N(u); N(n);
    }

    private static string Pts(Part p, double s) => string.Join(" ", Enumerable.Range(0, p.Nv).Select(i => $"{F(p.V[3 * i] * s)} {F(p.V[3 * i + 1] * s)} {F(p.V[3 * i + 2] * s)}" + (i < p.Nv - 1 ? "," : ""))); private static string Idx(Part p) => string.Join(" ", Enumerable.Range(0, p.Nt).Select(i => $"{p.T[3 * i]} {p.T[3 * i + 1]} {p.T[3 * i + 2]} -1"));
    private static void Vrml(string f, IList<Part> ps, double s) { using var w = W(f); w.WriteLine("#VRML V2.0 utf8"); foreach (var p in ps) w.WriteLine($"Shape {{ appearance Appearance {{ material Material {{ diffuseColor {C3(p.Rgb)} transparency {F(1 - p.Alpha)} }} }} geometry IndexedFaceSet {{ solid FALSE coord Coordinate {{ point [ {Pts(p, s)} ] }} coordIndex [ {Idx(p)} ] }} }}"); }
    private static void X3d(string f, IList<Part> ps, double s) { using var w = W(f); w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<X3D profile=\"Interchange\" version=\"3.3\"><Scene>"); foreach (var p in ps) w.Write($"<Shape><Appearance><Material diffuseColor=\"{C3(p.Rgb)}\" transparency=\"{F(1 - p.Alpha)}\"/></Appearance><IndexedFaceSet solid=\"false\" coordIndex=\"{Idx(p)}\"><Coordinate point=\"{Pts(p, s)}\"/></IndexedFaceSet></Shape>"); w.Write("</Scene></X3D>"); }
    private static void Dxf(string f, IList<Part> ps, double s)
    {
        // R12 文字用系统代码页，图层名里不能写的字符换掉；中文按 GBK 写
#if !NETFRAMEWORK
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
        Encoding e; try { e = Encoding.GetEncoding(936); } catch (Exception ex) when (ex is NotSupportedException or ArgumentException) { e = new UTF8Encoding(false); } using var w = new StreamWriter(f, false, e) { NewLine = "\r\n" }; void G(int c, string v) { w.WriteLine(c); w.WriteLine(v); } string L(string n) { foreach (char ch in "<>/\\\":;?*|=`,") n = n.Replace(ch, '_'); return n.Length > 0 ? n : "0"; } var ls = ps.Select(p => L(p.Name)).Distinct().ToList(); G(0, "SECTION"); G(2, "HEADER"); G(9, "$ACADVER"); G(1, "AC1009"); G(9, "$DWGCODEPAGE"); G(3, "ANSI_936"); G(0, "ENDSEC"); G(0, "SECTION"); G(2, "TABLES"); G(0, "TABLE"); G(2, "LAYER"); G(70, ls.Count.ToString()); foreach (var l in ls) { G(0, "LAYER"); G(2, l); G(70, "0"); G(62, "7"); G(6, "CONTINUOUS"); } G(0, "ENDTAB"); G(0, "ENDSEC"); G(0, "SECTION"); G(2, "ENTITIES");
        foreach (var p in ps) { string l = L(p.Name), col = Aci(p.Rgb).ToString(); for (int i = 0; i < p.Nt; i++) { G(0, "3DFACE"); G(8, l); G(62, col); for (int k = 0; k < 4; k++) { int v = p.T[3 * i + Math.Min(k, 2)]; for (int a = 0; a < 3; a++) G(10 * (a + 1) + k, F(p.V[3 * v + a] * s)); } } } G(0, "ENDSEC"); G(0, "EOF");
    }
    /// <summary>最接近的 CAD 索引色（只用 1–9 和 250–255）。</summary>
    public static int Aci(int c) { (int I, int C)[] t = { (1, 0xFF0000), (2, 0xFFFF00), (3, 0x00FF00), (4, 0x00FFFF), (5, 0x0000FF), (6, 0xFF00FF), (7, 0xFFFFFF), (8, 0x808080), (9, 0xC0C0C0), (250, 0x333333), (251, 0x505050), (252, 0x696969), (253, 0x828282), (254, 0xBEBEBE), (30, 0xFF7F00), (40, 0xFFBF00), (90, 0x00FF00), (150, 0x007FFF), (42, 0xA57C00), (33, 0x7F3F3F) }; int D(int a, int b) { int r = (a >> 16 & 255) - (b >> 16 & 255), g = (a >> 8 & 255) - (b >> 8 & 255), l = (a & 255) - (b & 255); return r * r + g * g + l * l; } return t.OrderBy(x => D(x.C, c)).First().I; }
}
