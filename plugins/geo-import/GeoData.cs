using System.Globalization;
using System.Text;
using System.Xml.Linq;
using KaifaTools.Kit;

namespace KaifaTools.GeoImport;

/// <summary>够用的 JSON 读取：对象、数组、文字、数字、真假。不引第三方库，各年份 Revit 都能用。</summary>
internal sealed class JsonText
{
    private readonly string _s; private int _i;
    private JsonText(string s) { _s = s; }
    public static object? Parse(string s) { var p = new JsonText(s); var v = p.Value(0); p.Ws(); if (p._i < s.Length) throw p.Bad(); return v; }
    private KitException Bad() => new KitException($"JSON 格式不对（第 {_i} 个字附近）。");
    private void Ws() { while (_i < _s.Length && (char.IsWhiteSpace(_s[_i]) || _s[_i] == '\uFEFF')) _i++; }
    private object? Value(int depth)
    {
        if (depth > 200) throw Bad();
        Ws(); if (_i >= _s.Length) throw Bad();
        char ch = _s[_i];
        if (ch == '"') return Str();
        if (ch == '{')
        {
            var d = new Dictionary<string, object?>(); _i++; Ws(); if (Eat('}')) return d;
            do { Ws(); if (_i >= _s.Length || _s[_i] != '"') throw Bad(); string k = Str(); Ws(); if (!Eat(':')) throw Bad(); d[k] = Value(depth + 1); Ws(); } while (Eat(','));
            if (!Eat('}')) throw Bad(); return d;
        }
        if (ch == '[')
        {
            var l = new List<object?>(); _i++; Ws(); if (Eat(']')) return l;
            do { l.Add(Value(depth + 1)); Ws(); } while (Eat(','));
            if (!Eat(']')) throw Bad(); return l;
        }
        foreach (var (w, v) in new (string, object?)[] { ("true", true), ("false", false), ("null", null) }) if (string.CompareOrdinal(_s, _i, w, 0, w.Length) == 0) { _i += w.Length; return v; }
        int st = _i; while (_i < _s.Length && "+-.eE0123456789".IndexOf(_s[_i]) >= 0) _i++;
        return double.TryParse(_s.Substring(st, _i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : throw Bad();
    }
    private bool Eat(char c) { if (_i < _s.Length && _s[_i] == c) { _i++; return true; } return false; }
    private string Str()
    {
        var b = new StringBuilder(); _i++;
        for (; _i < _s.Length; _i++)
        {
            char c = _s[_i];
            if (c == '"') { _i++; return b.ToString(); }
            if (c != '\\') { b.Append(c); continue; }
            if (++_i >= _s.Length) break;
            c = _s[_i];
            if (c == 'u') { if (_i + 4 >= _s.Length || !ushort.TryParse(_s.Substring(_i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort u)) throw Bad(); b.Append((char)u); _i += 4; }
            else b.Append(c switch { 'n' => '\n', 't' => '\t', 'r' => '\r', 'b' => '\b', 'f' => '\f', _ => c });
        }
        throw Bad();
    }
}

internal enum GeoKind { Building, Road, Water, Green, Rail, Other }

/// <summary>一个地物。坐标单位是米；面有 Loops（第一圈是外轮廓），线只有一条。</summary>
internal sealed class Feature
{
    public GeoKind Kind; public string Name = ""; public bool Area; public List<List<P2>> Loops = new List<List<P2>>();
    public double Height, Base, Width;
    /// <summary>CityJSON 自带的空间面（米），每个面若干圈。</summary>
    public List<List<List<(double X, double Y, double Z)>>>? Faces;
}

/// <summary>读地理数据文件，换算成米。不碰 Revit，可离线测试。</summary>
internal static class GeoData
{
    public static double DefaultHeight = 9, FloorHeight = 3;

    public static List<Feature> Load(string text, string ext, out (double Lon, double Lat)? center)
    {
        center = null; string t = text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (t.StartsWith("<", StringComparison.Ordinal))
        {
            XDocument x;
            try { using var r = System.Xml.XmlReader.Create(new System.IO.StringReader(t), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null }); x = XDocument.Load(r); }
            catch (System.Xml.XmlException ex) { throw new KitException("文件内容不完整或格式不对：" + ex.Message); }
            var raw = x.Root!.Name.LocalName == "osm" ? Osm(x) : x.Root.Name.LocalName == "kml" ? Kml(x) : throw new KitException("认不出这种 XML 文件。支持 OSM 和 KML。");
            return Project(raw, out center);
        }
        if (JsonText.Parse(t) is not Dictionary<string, object?> o) throw new KitException("认不出这个 JSON 文件。支持 GeoJSON 和 CityJSON。");
        if (S(o, "type") == "CityJSON") return City(o);
        var g = GeoJson(o); if (g.Count == 0) throw new KitException("文件里没有面或线。");
        bool degrees = g.SelectMany(f => f.Loops).SelectMany(l => l).All(p => Math.Abs(p.X) <= 180 && Math.Abs(p.Y) <= 90);
        return degrees ? Project(g, out center) : Local(g);
    }

    // ───────── 坐标 ─────────
    /// <summary>经纬度换成以数据中心为原点的米（东、北）。用椭球半径，十公里内误差在分米级。</summary>
    private static List<Feature> Project(List<Feature> fs, out (double Lon, double Lat)? center)
    {
        center = null; var all = fs.SelectMany(f => f.Loops).SelectMany(l => l).ToList(); if (all.Count == 0) throw new KitException("文件里没有面或线。");
        double lon = (all.Min(p => p.X) + all.Max(p => p.X)) / 2, lat = (all.Min(p => p.Y) + all.Max(p => p.Y)) / 2; center = (lon, lat);
        var (kx, ky) = PerDegree(lat);
        foreach (var f in fs) f.Loops = f.Loops.Select(l => l.Select(p => new P2((p.X - lon) * kx, (p.Y - lat) * ky)).ToList()).ToList();
        return fs;
    }
    /// <summary>某纬度上经度、纬度每度多少米（CGCS2000 / WGS84 椭球）。</summary>
    public static (double Lon, double Lat) PerDegree(double lat)
    {
        const double a = 6378137, e2 = 0.00669437999; double r = lat * Math.PI / 180, w = Math.Sqrt(1 - e2 * Math.Sin(r) * Math.Sin(r)), d = Math.PI / 180;
        return (a / w * Math.Cos(r) * d, a * (1 - e2) / (w * w * w) * d);
    }
    private static List<Feature> Local(List<Feature> fs)
    {
        var all = fs.SelectMany(f => f.Loops).SelectMany(l => l).ToList(); double x = (all.Min(p => p.X) + all.Max(p => p.X)) / 2, y = (all.Min(p => p.Y) + all.Max(p => p.Y)) / 2;
        foreach (var f in fs) f.Loops = f.Loops.Select(l => l.Select(p => new P2(p.X - x, p.Y - y)).ToList()).ToList(); return fs;
    }

    // ───────── 分类 ─────────
    /// <summary>按标签定类别、名称、高度、路宽。返回 null 表示不要。</summary>
    private static Feature? Make(Func<string, string?> tag, List<List<P2>> loops, bool closed)
    {
        loops = loops.Select(l => closed ? Geo.Clean(l, 1e-9) : l).Where(l => l.Count >= (closed ? 3 : 2)).ToList(); if (loops.Count == 0) return null;
        string? b = tag("building") ?? tag("building:part"), h = tag("highway"), n = tag("natural"), u = tag("landuse"), le = tag("leisure"), w = tag("waterway"), ra = tag("railway");
        var f = new Feature { Loops = loops, Name = tag("name") ?? tag("Name") ?? tag("名称") ?? "" };
        double? height = Num(tag("height") ?? tag("Height") ?? tag("高度")), floors = Num(tag("building:levels") ?? tag("levels") ?? tag("floors") ?? tag("Floor") ?? tag("层数"));
        if (b is not null and not "no" || closed && h is null && (height ?? floors) is not null)
        { f.Kind = GeoKind.Building; f.Height = height ?? floors * FloorHeight ?? DefaultHeight; f.Base = Num(tag("min_height")) ?? Num(tag("building:min_level")) * FloorHeight ?? 0; if (f.Height <= f.Base) f.Height = f.Base + FloorHeight; }
        else if (h != null)
        {
            if (h is "proposed" or "construction" or "bus_stop" or "platform") return null;
            f.Kind = GeoKind.Road; double lanes = Num(tag("lanes")) ?? 0;
            f.Width = Num(tag("width")) ?? (lanes > 0 ? lanes * 3.5 : h switch { "motorway" or "trunk" => 15, "primary" => 14, "secondary" => 12, "tertiary" => 9, "footway" or "path" or "steps" or "cycleway" => 2, "pedestrian" => 4, "service" or "track" => 4, _ => 6 });
            if (tag("area") != "yes") closed = false;
        }
        else if (ra != null) { f.Kind = GeoKind.Rail; f.Width = 3; closed = false; }
        else if (n == "water" || w != null || u is "reservoir" or "basin") { f.Kind = GeoKind.Water; f.Width = Num(tag("width")) ?? (w == "river" ? 20 : 4); if (n != "water" && w != null && w != "riverbank") closed = false; }
        else if (u is "grass" or "forest" or "meadow" or "recreation_ground" or "village_green" || le is "park" or "garden" or "pitch" || n is "wood" or "scrub" or "grassland") f.Kind = GeoKind.Green;
        else f.Kind = GeoKind.Other;
        f.Area = closed; if (!closed && f.Width <= 0) f.Width = 1; return f;
    }
    /// <summary>「12.5 m」「3层」这类文字里的数。</summary>
    private static double? Num(string? s)
    {
        if (s is null) return null; int i = 0; s = s.Trim(); while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || i == 0 && s[i] == '-')) i++;
        return double.TryParse(s.Substring(0, i), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? s.EndsWith("ft", StringComparison.Ordinal) || s.EndsWith("'", StringComparison.Ordinal) ? v * 0.3048 : v : null;
    }

    // ───────── OSM ─────────
    private static List<Feature> Osm(XDocument x)
    {
        var nodes = new Dictionary<string, P2>(); var ways = new Dictionary<string, List<string>>(); var used = new HashSet<string>(); var res = new List<Feature>();
        foreach (var n in x.Root!.Elements("node")) if (D((string?)n.Attribute("lon"), out double lon) && D((string?)n.Attribute("lat"), out double lat)) nodes[(string)n.Attribute("id")!] = new P2(lon, lat);
        foreach (var w in x.Root.Elements("way")) ways[(string)w.Attribute("id")!] = w.Elements("nd").Select(n => (string)n.Attribute("ref")!).ToList();
        static Func<string, string?> Tags(XElement e) { var d = e.Elements("tag").GroupBy(t => (string)t.Attribute("k")!).ToDictionary(g => g.Key, g => (string?)g.First().Attribute("v")); return k => d.TryGetValue(k, out var v) ? v : null; }
        List<P2> Pts(IEnumerable<string> ids) => ids.Where(nodes.ContainsKey).Select(i => nodes[i]).ToList();
        foreach (var r in x.Root.Elements("relation"))
        {
            var tag = Tags(r); if (tag("type") != "multipolygon") continue;
            var outer = Rings(r.Elements("member").Where(m => (string?)m.Attribute("type") == "way" && (string?)m.Attribute("role") != "inner").Select(m => (string)m.Attribute("ref")!), ways, used);
            var inner = Rings(r.Elements("member").Where(m => (string?)m.Attribute("type") == "way" && (string?)m.Attribute("role") == "inner").Select(m => (string)m.Attribute("ref")!), ways, used).Select(Pts).Where(p => p.Count > 3).ToList();
            foreach (var o in outer.Select(Pts).Where(p => p.Count > 3)) if (Make(tag, new[] { o }.Concat(inner.Where(i => Geo.Inside(i[0], o))).ToList(), true) is { } f) res.Add(f);
        }
        foreach (var w in x.Root.Elements("way"))
        {
            string id = (string)w.Attribute("id")!; var tag = Tags(w); if (!w.Elements("tag").Any() || used.Contains(id) && tag("building") is null && tag("highway") is null) continue;
            var ids = ways[id]; bool closed = ids.Count > 3 && ids[0] == ids[ids.Count - 1]; if (Make(tag, new List<List<P2>> { Pts(ids) }, closed) is { } f && (f.Kind != GeoKind.Other || f.Area)) res.Add(f);
        }
        return res;
    }
    /// <summary>把关系里零散的路段首尾相接拼成圈。</summary>
    private static List<List<string>> Rings(IEnumerable<string> refs, Dictionary<string, List<string>> ways, HashSet<string> used)
    {
        var rest = new List<List<string>>(); foreach (var r in refs) if (ways.TryGetValue(r, out var w) && w.Count > 1) { rest.Add(w.ToList()); used.Add(r); }
        var res = new List<List<string>>();
        while (rest.Count > 0)
        {
            var c = rest[0]; rest.RemoveAt(0);
            while (c[0] != c[c.Count - 1])
            {
                int i = rest.FindIndex(w => w[0] == c[c.Count - 1] || w[w.Count - 1] == c[c.Count - 1]); if (i < 0) break;
                var w = rest[i]; rest.RemoveAt(i); if (w[0] != c[c.Count - 1]) w.Reverse(); c.AddRange(w.Skip(1));
            }
            if (c.Count > 3 && c[0] == c[c.Count - 1]) res.Add(c);
        }
        return res;
    }

    // ───────── KML ─────────
    private static List<Feature> Kml(XDocument x)
    {
        var res = new List<Feature>();
        static List<P2> Co(XElement? e) => (e is null ? "" : e.Value).Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(',')).Where(s => s.Length > 1 && D(s[0], out _) && D(s[1], out _)).Select(s => { D(s[0], out double a); D(s[1], out double b); return new P2(a, b); }).ToList();
        static XElement? One(XElement e, string n) => e.Descendants().FirstOrDefault(q => q.Name.LocalName == n);
        foreach (var p in x.Descendants().Where(e => e.Name.LocalName == "Placemark"))
        {
            var data = p.Descendants().Where(e => e.Name.LocalName is "Data" or "SimpleData").GroupBy(e => (string?)e.Attribute("name") ?? "").ToDictionary(g => g.Key, g => g.First().Value.Trim()); string? name = p.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value.Trim();
            string? Tag(string k) => data.TryGetValue(k, out var v) ? v : k == "name" ? name : null;
            foreach (var g in p.Descendants().Where(e => e.Name.LocalName is "Polygon" or "LineString"))
            {
                if (g.Name.LocalName == "LineString") { if (Make(Tag, new List<List<P2>> { Co(One(g, "coordinates")) }, false) is { } l) res.Add(l); continue; }
                var loops = g.Elements().Where(e => e.Name.LocalName == "outerBoundaryIs").Concat(g.Elements().Where(e => e.Name.LocalName == "innerBoundaryIs")).Select(b => Co(One(b, "coordinates"))).ToList();
                if (Make(Tag, loops, true) is { } f)
                {
                    // 拉伸面：高度直接写在坐标第三个数里
                    var z = (One(g, "coordinates")?.Value ?? "").Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(',')).Where(s => s.Length > 2).Select(s => D(s[2], out double v) ? v : 0).DefaultIfEmpty(0).Max();
                    if (g.Elements().Any(e => e.Name.LocalName == "extrude" && e.Value.Trim() == "1") && z > 0) { f.Kind = GeoKind.Building; f.Height = z; }
                    res.Add(f);
                }
            }
        }
        return res;
    }

    // ───────── GeoJSON ─────────
    private static string? S(Dictionary<string, object?> o, string k) => o.TryGetValue(k, out var v) ? v is double d ? d.ToString("R", CultureInfo.InvariantCulture) : v?.ToString() : null;
    private static List<object?> L(object? o) => o as List<object?> ?? new List<object?>();
    private static bool D(string? s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    private static List<P2> Line(object? o) => L(o).Select(L).Where(p => p.Count > 1 && p[0] is double && p[1] is double).Select(p => new P2((double)p[0]!, (double)p[1]!)).ToList();
    private static List<Feature> GeoJson(Dictionary<string, object?> root)
    {
        var res = new List<Feature>();
        void Geom(Dictionary<string, object?> g, Func<string, string?> tag)
        {
            g.TryGetValue("coordinates", out var co);
            switch (S(g, "type"))
            {
                case "Polygon": Add(Make(tag, L(co).Select(Line).ToList(), true)); break;
                case "MultiPolygon": foreach (var p in L(co)) Add(Make(tag, L(p).Select(Line).ToList(), true)); break;
                case "LineString": Add(Make(tag, new List<List<P2>> { Line(co) }, false)); break;
                case "MultiLineString": foreach (var l in L(co)) Add(Make(tag, new List<List<P2>> { Line(l) }, false)); break;
                case "GeometryCollection": if (g.TryGetValue("geometries", out var gs)) foreach (var q in L(gs).OfType<Dictionary<string, object?>>()) Geom(q, tag); break;
            }
        }
        void Add(Feature? f) { if (f != null) res.Add(f); }
        void Feat(Dictionary<string, object?> o)
        {
            var p = o.TryGetValue("properties", out var q) && q is Dictionary<string, object?> d ? d : new Dictionary<string, object?>();
            if (o.TryGetValue("geometry", out var g) && g is Dictionary<string, object?> gd) Geom(gd, k => S(p, k));
        }
        switch (S(root, "type"))
        {
            case "FeatureCollection": if (root.TryGetValue("features", out var fs)) foreach (var f in L(fs).OfType<Dictionary<string, object?>>()) Feat(f); break;
            case "Feature": Feat(root); break;
            default: Geom(root, _ => null); break;
        }
        return res;
    }

    // ───────── CityJSON ─────────
    private static List<Feature> City(Dictionary<string, object?> o)
    {
        double[] V(Dictionary<string, object?>? t, string k, double def) => t != null && t.TryGetValue(k, out var v) && L(v).Count == 3 ? L(v).Select(q => q is double d ? d : def).ToArray() : new[] { def, def, def };
        var tr = o.TryGetValue("transform", out var to) ? to as Dictionary<string, object?> : null; double[] sc = V(tr, "scale", 1), mv = V(tr, "translate", 0);
        var vs = L(o.TryGetValue("vertices", out var vo) ? vo : null).Select(L).Where(v => v.Count > 2).Select(v => (X: (double)v[0]! * sc[0] + mv[0], Y: (double)v[1]! * sc[1] + mv[1], Z: (double)v[2]! * sc[2] + mv[2])).ToList(); if (vs.Count == 0) throw new KitException("CityJSON 里没有顶点。");
        double cx = (vs.Min(v => v.X) + vs.Max(v => v.X)) / 2, cy = (vs.Min(v => v.Y) + vs.Max(v => v.Y)) / 2, cz = vs.Min(v => v.Z); var res = new List<Feature>();
        if (!o.TryGetValue("CityObjects", out var co) || co is not Dictionary<string, object?> objs) throw new KitException("CityJSON 里没有城市构件。");
        foreach (var kv in objs)
        {
            if (kv.Value is not Dictionary<string, object?> c || !c.TryGetValue("geometry", out var go)) continue; string type = S(c, "type") ?? "";
            // 同一构件有几种精细程度时，用最细的
            var g = L(go).OfType<Dictionary<string, object?>>().Where(q => S(q, "type") is "Solid" or "MultiSurface" or "CompositeSurface").OrderByDescending(q => D(S(q, "lod"), out double l) ? l : 0).FirstOrDefault(); if (g is null) continue;
            var surf = S(g, "type") == "Solid" ? L(g["boundaries"]).SelectMany(L) : L(g["boundaries"]);
            var faces = surf.Select(f => L(f).Select(r => L(r).Where(i => i is double d && d >= 0 && d < vs.Count).Select(i => vs[(int)(double)i!]).Select(v => (v.X - cx, v.Y - cy, v.Z - cz)).ToList()).Where(r => r.Count > 2).ToList()).Where(f => f.Count > 0).ToList(); if (faces.Count == 0) continue;
            var at = c.TryGetValue("attributes", out var ao) ? ao as Dictionary<string, object?> : null; var kind = type.StartsWith("Building", StringComparison.Ordinal) ? GeoKind.Building : type switch { "Road" => GeoKind.Road, "Railway" => GeoKind.Rail, "WaterBody" => GeoKind.Water, "PlantCover" or "SolitaryVegetationObject" => GeoKind.Green, _ => GeoKind.Other };
            res.Add(new Feature { Kind = kind, Name = (at != null ? S(at, "name") : null) ?? kv.Key, Area = true, Faces = faces });
        }
        return res;
    }
}
