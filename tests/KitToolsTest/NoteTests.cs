using System.Text;
using KaifaTools.Kit;
using KaifaTools.StructLink;

/// <summary>第 4 批：导出、参数、标注、图纸、协同、日志类插件的纯计算。</summary>
static class NoteTests
{
    static int _fail;
    static void Check(string n, bool ok, object? got = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + n + (ok ? "" : "  得到：" + got)); if (!ok) _fail++; }
    static bool Throws(Action a) { try { a(); return false; } catch (KitException) { return true; } }

    public static int Run()
    {
        Formulas(); Texts(); Boxes(); Export(); Struct(); Journal(); Ai(); Misc(); return _fail;
    }

    static void Formulas()
    {
        object Get(string n) => n switch { "长度" => 3456.0, "宽" => 200.0, "名" => "KL-12a", "空" => "", "数字文" => "42", _ => throw new KitException("没有 " + n) };
        void F(string f, object want) { object v; try { v = KaifaTools.ParamFormula.Formula.Eval(f, Get); } catch (KitException ex) { v = "错：" + ex.Message; } string a = KaifaTools.ParamFormula.Formula.Txt(v), b = KaifaTools.ParamFormula.Formula.Txt(want is int i ? (double)i : want); Check("公式 " + f, a == b, a + " 应为 " + b); }
        F("1+2*3", 7); F("(1+2)*3", 9); F("-2^2", -4); F("2^3^2", 512); F("10-3-2", 5); F("7%4", 3); F("{长度}/1000", 3.456); F("round({长度}/1000, 2)", 3.46); F("round(2.5,0)", 3); F("round(-2.5,0)", -3); F("ceil({长度},300)", 3600); F("floor({长度},300)", 3300); F("ceil(600,300)", 600);
        F("if({宽}>=200, \"大\", \"小\")", "大"); F("if({空}=\"\", 0, {空}*2)", 0); F("if({宽}<100, {没有}, 5)", 5); F("if({宽}>100, if({长度}>5000,1,2), 3)", 2); F("left({名},2) & \"-\" & pad(7,3)", "KL-007"); F("num({名})", -12); F("mid({名},4,2)", "12"); F("replace({名},\"KL\",\"WKL\")", "WKL-12a"); F("contains({名},\"kl\")", "是"); F("{名}+\"x\"", "KL-12ax"); F("{数字文}+1", 43); F("{宽}=200 and not {长度}<0", "是"); F("text(3.14159,\"0.00\")", "3.14"); F("（1+2）×2", 6); F("if(1>2,\"a)\",\"b,c\")", "b,c"); F("len({名})", 6); F("min(3,1,2)+max(4,9)", 10);
        foreach (var f in new[] { "1/0", "1+", "(1", "{没有}+1", "{空}*2", "foo(1)", "abc", "1 2", "sqrt(0-1)", "if(1,2)", "\"没关" }) Check("公式报错 " + f, Throws(() => KaifaTools.ParamFormula.Formula.Eval(f, Get))); Check("公式里的参数名", string.Join(",", KaifaTools.ParamFormula.Formula.Names("{A}+{B 2}*{A}")) == "A,B 2");
    }

    static void Texts()
    {
        var all = new HashSet<int> { 0, 1, 2, 3 }; void T(string s, string want) { var (t, why) = KaifaTools.TextCheck.WordMath.Check(s, all, new[] { ("地下室一层", "地下一层") }); Check("文字 " + s, t == want && (s == want) == (why.Count == 0), t + " | " + string.Join("；", why)); }
        T("管道按装详见祥图", "管道安装详见详图"); T("面积 120m2,体积30M3", "面积 120m²,体积30m³"); T("荷载2.0KN/m2", "荷载2.0kN/m²"); T("墙厚200MM", "墙厚200mm"); T("水泥沙浆,厚20", "水泥砂浆，厚20"); T("水泥砂浆,钢筋网", "水泥砂浆，钢筋网"); T("说明:见总图", "说明：见总图"); T("比例1:100", "比例1:100"); T("混凝土强度C30。", "混凝土强度C30。"); T("安装在在墙上", "安装在墙上"); T("防 水 层", "防水层"); T("ＤＮ１００", "DN100"); T("地下室一层平面图", "地下一层平面图"); T("M2 门", "M2 门"); T("型号 AM2", "型号 AM2"); T("1）按图施工", "1）按图施工"); T("完了。。", "完了。");
        Check("自带词表没有把对的改错", KaifaTools.TextCheck.WordMath.Words.All(w => w.Bad != w.Good && !KaifaTools.TextCheck.WordMath.Words.Any(x => w.Good.Contains(x.Bad))), string.Join(",", KaifaTools.TextCheck.WordMath.Words.Where(w => KaifaTools.TextCheck.WordMath.Words.Any(x => w.Good.Contains(x.Bad))).Select(w => w.Bad)));
    }

    static void Boxes()
    {
        KaifaTools.AnnoClash.BoxMath.Box B(double x, double y, double w, double h, double deg = 0) => new(new P2(x, y), new P2(Math.Cos(deg * Math.PI / 180), Math.Sin(deg * Math.PI / 180)), w, h);
        double D(KaifaTools.AnnoClash.BoxMath.Box a, KaifaTools.AnnoClash.BoxMath.Box b) => KaifaTools.AnnoClash.BoxMath.Depth(a, b); Check("错开 1 mm 不算压", D(B(0, 0, 20, 3), B(0, 4, 20, 3)) <= 0); Check("压住 1 mm", Math.Abs(D(B(0, 0, 20, 3), B(0, 2, 20, 3)) - 1) < 1e-9); Check("转 45° 的长条从旁边过，外框重叠但没压到", D(B(0, 0, 40, 2, 45), B(12, -2, 8, 3)) <= 0); Check("转 90° 十字压住", D(B(0, 0, 20, 3), B(0, 0, 20, 3, 90)) > 2.9);
        var r = new Random(3); var l = Enumerable.Range(0, 300).Select(_ => B(r.NextDouble() * 300, r.NextDouble() * 300, 2 + r.NextDouble() * 60, 3, r.Next(4) * 30)).ToList(); int slow = 0; for (int i = 0; i < l.Count; i++) for (int j = i + 1; j < l.Count; j++) if (D(l[i], l[j]) > 0.5) slow++; Check("分桶和逐对比较结果一样", KaifaTools.AnnoClash.BoxMath.Pairs(l, 0.5).Count == slow && slow > 20, slow);
        Check("字高就近归档", new[] { (2.0, 2.5), (3.0, 3.5), (3.2, 3.5), (4.0, 3.5), (12.0, 10.0) }.All(x => KaifaTools.AnnoSize.SizeMath.Snap(x.Item1, new[] { 2.5, 3.5, 5, 7, 10 }, 2.5) == x.Item2)); Check("一张图放几列", KaifaTools.SchedulePrint.SplitMath.Columns(100, 10, 320) == 3 && KaifaTools.SchedulePrint.SplitMath.Columns(100, 10, 319) == 2 && KaifaTools.SchedulePrint.SplitMath.Columns(500, 10, 320) == 1);
        var c = KaifaTools.ViewHud.HudMath.Clip(new P2(-10, 5), new P2(30, 5), new P2(0, 0), new P2(20, 10)); Check("轴线裁到屏幕", c is { } q && q.A.X == 0 && q.B.X == 20); Check("屏幕外的轴线不显示", KaifaTools.ViewHud.HudMath.Clip(new P2(-10, 15), new P2(30, 15), new P2(0, 0), new P2(20, 10)) is null);
    }

    static void Export()
    {
        var p = new KaifaTools.MeshExport.MeshOut.Part { Name = "盒" }; double[] v = { 0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 1, 0, 0, 0, 1, 1, 0, 1, 1, 1, 1, 0, 1, 1 }; int[] t = { 0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7 }; foreach (int i in t) { p.T.Add(p.Nv); for (int k = 0; k < 3; k++) p.V.Add(v[i * 3 + k]); } var w = KaifaTools.MeshExport.MeshOut.Weld(p); Check("重复顶点合并", w.Nv == 8 && w.Nt == 12, $"{w.Nv}/{w.Nt}");
        string d = Path.Combine(Path.GetTempPath(), "thl-mesh-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); foreach (var f in KaifaTools.MeshExport.MeshOut.Formats) { string q = Path.Combine(d, "a." + f.Ext); KaifaTools.MeshExport.MeshOut.Write(q, new[] { w }, 1); Check("写出 " + f.Ext, new FileInfo(q).Length > 200); } string off = File.ReadAllText(Path.Combine(d, "a.off")); Check("OFF 点面数", off.Contains("8 12"), off.Substring(0, 30)); Directory.Delete(d, true);
        var dirs = new[] { (0.0, 1.0, 0.0), (1, 0, 0), (0, -1, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1) }.Select(x => KaifaTools.Pano.PanoMath.Face(x.Item1, x.Item2, x.Item3)).ToList(); Check("全景六个面各对一个方向，且在正中", dirs.Select(x => x.Face).Distinct().Count() == 6 && dirs.All(x => Math.Abs(x.U - 0.5) < 1e-9 && Math.Abs(x.V - 0.5) < 1e-9), string.Join(";", dirs));
    }

    static void Struct()
    {
        var m = new StModel { Tol = 50 }; void Add(V3 a, V3 b, string s, string k) { m.Nodes.Add(a); m.Nodes.Add(b); m.Frames.Add(new StModel.Frame { I = m.Nodes.Count - 2, J = m.Nodes.Count - 1, Sec = s, Kind = k, Id = m.Frames.Count.ToString() }); }
        m.Secs["B300X600_C30"] = new() { Name = "B300X600_C30", Mat = "C30", H = 600, B = 300 }; m.Secs["B500X500_C40"] = new() { Name = "B500X500_C40", Mat = "C40", H = 500, B = 500 }; foreach (double x in new[] { 0.0, 6000 }) foreach (double y in new[] { 0.0, 5000 }) Add(new V3(x, y, 0), new V3(x, y, 3600), "B500X500_C40", "柱"); foreach (double y in new[] { 0.0, 5000 }) Add(new V3(250, y, 3600), new V3(5750, y, 3600), "B300X600_C30", "梁"); m.Connect(400); m.Levels = new() { ("1F", 0), ("2F", 3600) }; Check("梁端对到柱中心，节点合并成 8 个", m.Nodes.Count == 8 && m.Frames.Count == 6, $"{m.Nodes.Count}/{m.Frames.Count}");
        double Len(StModel q) => q.Frames.Sum(f => (q.Nodes[f.J] - q.Nodes[f.I]).Len); foreach (var (e, _) in StructIO.Formats) { var r = StructIO.Read(StructIO.Write(m, e), e); Check($"{e} 写出再读回一致", r.Frames.Count == 6 && r.Nodes.Count == 8 && Math.Abs(Len(r) - Len(m)) < 1, $"{r.Frames.Count} {r.Nodes.Count} {Len(r)}"); } Check("不认识的格式报错", Throws(() => StructIO.Read("", "xyz")));
    }

    static void Journal()
    {
        string log = "' 0:< Build: 20240408_1515(x64)\n'C 05-Mar-2026 09:00:00.123;   0:< started recording journal file\n'E 05-Mar-2026 09:00:10.000;   0:<\n Jrn.Command \"Ribbon\" , \"打开 , ID_REVIT_FILE_OPEN\"\n'E 05-Mar-2026 09:00:12.000;   0:<\n Jrn.Command \"Ribbon\" _\n  , \"对齐 , ID_ALIGN\"\n'C 05-Mar-2026 09:02:12.000;   0:< API_ERROR { 某插件 failed }\n' 0:< ExceptionCode=0xc0000005\n"; var r = KaifaTools.JournalRead.JournalMath.Read(log.Split('\n')); Check("日志：版本、时间", r.Build == "20240408_1515(x64)" && r.Start == new DateTime(2026, 3, 5, 9, 0, 0), r.Build); Check("日志：续行的命令也认", r.LastCommand == "对齐" && r.Commands.Count == 2, r.LastCommand); Check("日志：插件报错和崩溃", r.Events.Any(e => e.Kind == "插件报错") && r.Events.Any(e => e.Kind == "崩溃") && !r.Closed); Check("日志：停顿 120 秒", r.Gaps.Count == 1 && r.Gaps[0].Sec == 120, r.Gaps.Count); Check("日志：正常退出", KaifaTools.JournalRead.JournalMath.Read(new[] { "'C 05-Mar-2026 09:00:00.123;   0:< finished recording journal file" }).Closed);
    }

    static void Ai()
    {
        foreach (var (a, b) in new[] { ("https://api.x.com", "https://api.x.com/v1"), ("api.x.com/v1/", "https://api.x.com/v1"), ("https://x.com/v1/chat/completions", "https://x.com/v1"), ("http://127.0.0.1:8000/v1", "http://127.0.0.1:8000/v1"), ("https://x.com/api/v3", "https://x.com/api/v3") }) Check("接口网址 " + a, KaifaTools.AiKit.AiMath.Base(a) == b, KaifaTools.AiKit.AiMath.Base(a));
        string q = KaifaTools.AiKit.AiMath.Chat("m\"1", "系统\n二行", "问 \\ 题", "QUJD"); var o = Json.Parse(q); Check("请求能解析回来", Json.Get(o, "model") as string == "m\"1" && Json.Get(o, "messages", 0, "content") as string == "系统\n二行" && Json.Get(o, "messages", 1, "content", 0, "text") as string == "问 \\ 题" && (Json.Get(o, "messages", 1, "content", 1, "image_url", "url") as string)!.EndsWith("QUJD")); Check("读回复", KaifaTools.AiKit.AiMath.Answer(Json.Parse("{\"choices\":[{\"message\":{\"content\":\" 好的\\u4f60 \"}}]}")) == "好的你"); Check("空回复报错", Throws(() => KaifaTools.AiKit.AiMath.Answer(Json.Parse("{}"))));
        var n = KaifaTools.AiKit.AiMath.Numbered("说明\n2|Wall | A\n 1|Door\nx|y\n"); Check("译文按编号对上", n.Count == 2 && n[2] == "Wall | A" && n[1] == "Door"); string f = Encoding.UTF8.GetString(KaifaTools.AiKit.AiMath.Form("b", new[] { ("k", "值") }, "image", "v.png", new byte[] { 65 })); Check("表单格式", f.StartsWith("--b\r\n") && f.Contains("name=\"k\"\r\n\r\n值\r\n") && f.EndsWith("\r\n\r\nA\r\n--b--\r\n"));
        Check("JSON 数字和空", Json.Get(Json.Parse("{\"a\":[1.5e2,null,true,{}]}"), "a", 0) is 150.0 && Json.Get(Json.Parse("[]"), 3) is null); foreach (var bad in new[] { "{", "[1,", "{\"a\" 1}", "abc", "1 2", "\"x" }) Check("坏 JSON 报错 " + bad, BadJson(bad));
    }
    static bool BadJson(string s) { try { Json.Parse(s); return false; } catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException) { return true; } }

    static void Misc()
    {
        var items = KaifaTools.ClassCode.CodeMath.Read(new List<string[]> { new[] { "编码", "名称" }, new[] { "14-10.20.03", "混凝土墙" }, new[] { "14-10.20.06", "砌体墙" }, new[] { "14-30.10", "离心水泵" }, new[] { "", "空" } }, "表"); Check("编码表去表头和空行", items.Count == 3); Check("按名称找编码", KaifaTools.ClassCode.CodeMath.Best(items, "墙 基本墙 钢筋混凝土墙 200").Best!.Code == "14-10.20.03" && KaifaTools.ClassCode.CodeMath.Best(items, "机械设备 离心式水泵").Best!.Code == "14-30.10"); Check("没有相似的给 0 分", KaifaTools.ClassCode.CodeMath.Best(items, "门").S == 0);
        var w = KaifaTools.LiveWatch.WatchRules.Parse("# 说明\n管道+消防=消防\n管道=给排水\n"); Check("工作集规则先后", KaifaTools.LiveWatch.WatchRules.Match(w, "管道 消防喷淋") == "消防" && KaifaTools.LiveWatch.WatchRules.Match(w, "管道 给水") == "给排水" && KaifaTools.LiveWatch.WatchRules.Match(w, "墙") is null); Check("规则写错报错", Throws(() => KaifaTools.LiveWatch.WatchRules.Parse("管道")));
        // 手性：L 形带一个偏心凸块的件，平移旋转不变号，镜像变号；对称的长方体为 0
        var s = new List<V3> { new(0, 0, 0), new(1000, 0, 0), new(1000, 200, 0), new(0, 700, 0), new(0, 0, 300), new(400, 0, 300), new(100, 500, 80) }; V3 Rot(V3 p) { double a = 0.7, b = 1.1; var q = new V3(p.X * Math.Cos(a) - p.Y * Math.Sin(a), p.X * Math.Sin(a) + p.Y * Math.Cos(a), p.Z); return new V3(q.X + 5000, q.Y * Math.Cos(b) - q.Z * Math.Sin(b), q.Y * Math.Sin(b) + q.Z * Math.Cos(b)); } int h = KaifaTools.FabKit.PieceMath.Hand(s); Check("镜像件能分开", h != 0 && KaifaTools.FabKit.PieceMath.Hand(s.Select(Rot).ToList()) == h && KaifaTools.FabKit.PieceMath.Hand(s.Select(p => new V3(-p.X, p.Y, p.Z)).ToList()) == -h, h); var box = new List<V3>(); foreach (double x in new[] { 0.0, 900 }) foreach (double y in new[] { 0.0, 300 }) foreach (double z in new[] { 0.0, 200 }) box.Add(new V3(x, y, z)); Check("对称件没有左右之分", KaifaTools.FabKit.PieceMath.Hand(box) == 0 && KaifaTools.FabKit.PieceMath.Hand(box.Select(Rot).ToList()) == 0);
        Check("件指纹和棱的顺序无关", KaifaTools.FabKit.PieceMath.Key(1e6, 6e4, new[] { 1.0, 2, 3 }, new[] { 4.0, 5 }, 1) == KaifaTools.FabKit.PieceMath.Key(1e6, 6e4, new[] { 3.0, 1, 2 }, new[] { 5.0, 4 }, 1) && KaifaTools.FabKit.PieceMath.Key(1e6, 6e4, new[] { 1.0, 2, 3 }, new[] { 4.0 }, 1) != KaifaTools.FabKit.PieceMath.Key(1e6, 6e4, new[] { 1.0, 2, 9 }, new[] { 4.0 }, 1));
    }
}
