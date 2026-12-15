using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace THL.Host;

/// <summary>
/// 彩蛋「像素空战」的 Revit 一侧（插件中心连点 Logo 5 次进入）。它同时是宿主的跨版本 API 自检：
///   1) BIT 自检：窗口句柄 / 视口矩形+DPI / 单位换算 / ElementId 位宽 / 读选择集 —— 每项单独 try，
///      新旧版本差异大的接口（MainWindowHandle、DisplayUnitType↔UnitTypeId、IntegerValue↔Value）
///      一律反射调用：宿主 net472 是对着 2018 编的、net8/net10 对着 2025 编的，直接写死调用到别的年份会 MissingMethod。
///   2) 只读「像素化」当前（或第一个）三维视图的每个实体构件：管线/梁沿定位线出方条，大构件读真实网格并体素化，其余用包围盒；
///      2.6 万构件的场地模型约 1 秒（见 ExportView 上的说明）。
///   3) 写进共享内存，启动独立进程 THL.Egg.exe 渲染游戏（游戏崩了 Revit 不受影响）。
///   4) 命名管道收游戏的指令：PING → ExternalEvent 回到 Revit 主线程应答（测跨线程唤醒）。
/// 全程只读：不开事务、不改模型、不改选择集。
/// </summary>
internal static class Egg
{
    public enum St : byte { Pass = 0, Warn = 1, Fail = 2 }
    public sealed record Bit(St Status, string Name, string Detail);

    static Process? _game;

    public static Result Launch(ExternalCommandData data, ref string message) => Launch(data.Application, "");

    /// <summary>
    /// 无人值守测试：环境变量 THL_EGG_AUTOTEST=目录 时，Revit 打开第一个文档后自动进彩蛋，
    /// 游戏以 --autotest 跑一局脚本（PING/击毁/截图），把报告写到 目录\&lt;年份&gt;\result.txt 后自己退出。
    /// 只在测试脚本（tests/revit/egg_years_test.ps1）里设这个变量；正常用户不会触发。
    /// </summary>
    public static void ArmAutoTest(UIControlledApplication app)
    {
        var dir = Environment.GetEnvironmentVariable("THL_EGG_AUTOTEST");
        if (string.IsNullOrWhiteSpace(dir)) return;
        EventHandler<Autodesk.Revit.UI.Events.IdlingEventArgs>? h = null;
        int ticks = 0;
        h = (sender, _) =>
        {
            if (sender is not UIApplication ui || ui.ActiveUIDocument == null) return;
            if (++ticks < 20) return;                          // 等视图真正画出来
            app.Idling -= h;
            try
            {
                var outDir = Path.Combine(dir, Store.HostRevitYear.ToString());
                Directory.CreateDirectory(outDir);
                Log("自动测试：进入彩蛋 → " + outDir);
                Launch(ui, $"--autotest \"{outDir}\"");
            }
            catch (Exception ex) { Log("自动测试启动失败：" + ex); }
        };
        app.Idling += h;
    }

    public static Result Launch(UIApplication uiapp, string extraArgs)
    {
        if (_game is { HasExited: false })
        {
            try { SetForegroundWindow(_game.MainWindowHandle); } catch { }
            return Result.Succeeded;
        }
        var exe = Path.Combine(Path.GetDirectoryName(typeof(Egg).Assembly.Location)!, "THL.Egg.exe");
        if (!File.Exists(exe)) { TaskDialog.Show("天河落 · 彩蛋", "缺少 THL.Egg.exe，请重新安装宿主。\n" + exe); return Result.Cancelled; }

        var uidoc = uiapp.ActiveUIDocument;
        var doc = uidoc?.Document;
        var bits = new List<Bit>();
        var scene = new SceneData();
        int[] rect = new int[4];
        IntPtr mainHwnd = IntPtr.Zero;

        // ---------------------------------------------------------------- BIT 自检
        Try(bits, "HOST RUNTIME", () => (St.Pass,
            $"REVIT {Store.HostRevitYear} ({Safe(() => uiapp.Application.VersionBuild)}) | .NET {Environment.Version} | {HostUpdater.Build} | 宿主 {HostUpdater.Current}"));

        Try(bits, "WINDOW HANDLE", () =>
        {
            // UIApplication.MainWindowHandle 是 2019 才有的；2018 走进程主窗口
            var p = typeof(UIApplication).GetProperty("MainWindowHandle");
            if (p != null) { mainHwnd = (IntPtr)p.GetValue(uiapp)!; return (St.Pass, $"UIApplication.MainWindowHandle 0x{mainHwnd.ToInt64():X}"); }
            mainHwnd = Process.GetCurrentProcess().MainWindowHandle;
            return (St.Pass, $"进程主窗口 0x{mainHwnd.ToInt64():X}（无 MainWindowHandle 属性，2018 正常）");
        });

        Try(bits, "VIEWPORT & DPI", () =>
        {
            if (uidoc == null) return (St.Warn, "没有打开的文档，窗口居中");
            var view = uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId == uidoc.ActiveView.Id);
            if (view == null) return (St.Warn, "找不到活动视图窗口");
            var r = view.GetWindowRectangle();
            rect = new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top };
            int dpi = 96;
            try { if (mainHwnd != IntPtr.Zero) dpi = (int)GetDpiForWindow(mainHwnd); } catch { }
            if (dpi <= 0) dpi = 96;
            return (St.Pass, $"{rect[2]}x{rect[3]} @{dpi * 100 / 96}%");
        });

        Try(bits, "UNIT SYSTEM", () =>
        {
            double m = ConvertFeetToMeters(1.0, out var how);
            return (Math.Abs(m - 0.3048) < 1e-9 ? St.Pass : St.Fail, $"1 FT = {m:0.####} M（{how}）");
        });

        Try(bits, "ELEMENT ID", () =>
        {
            if (doc == null) return (St.Warn, "没有文档");
            var id = doc.ActiveView.Id;
            long v = IdValue(id, out var how);
            return (v != 0 ? St.Pass : St.Fail, $"{how} = {v}");
        });

        Try(bits, "SELECTION READ", () =>
        {
            if (uidoc == null) return (St.Warn, "没有文档");
            var cur = uidoc.Selection.GetElementIds();   // 只读，不改用户的选择
            return (St.Pass, $"GetElementIds OK（当前选中 {cur.Count}）");
        });

        View3D? v3 = null;
        Try(bits, "3D VIEW", () =>
        {
            if (doc == null) return (St.Warn, "没有文档：空白天空");
            v3 = doc.ActiveView as View3D;
            if (v3 == null || v3.IsTemplate)
                v3 = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                    .Where(v => !v.IsTemplate).OrderBy(v => v.IsPerspective ? 1 : 0).FirstOrDefault();
            if (v3 == null) return (St.Warn, "模型里没有三维视图：空白天空");
            var o = v3.GetOrientation();
            scene.HasCam = true;
            scene.Eye = o.EyePosition; scene.Fwd = o.ForwardDirection; scene.Up = o.UpDirection;
            return (St.Pass, $"「{v3.Name}」{(v3 == doc.ActiveView ? "（活动视图）" : "")}");
        });

        if (v3 != null && doc != null)
            Try(bits, "EXPORT STREAM", () => ExportView(doc, v3, scene));

        _handler = new EggHandler();
        _event = null;
        Try(bits, "EXTERNAL EVENT", () =>
        {
            _event = ExternalEvent.Create(_handler);
            return (St.Pass, "已创建，等游戏 PING 回传");
        });

        Log($"彩蛋 BIT · {doc?.Title ?? "(无文档)"} · " + string.Join(" | ", bits.Select(b => $"{b.Name}={b.Status}")));
        foreach (var b in bits.Where(b => b.Status != St.Pass)) Log($"  {b.Status} {b.Name}: {b.Detail}");

        // ---------------------------------------------------------------- 写共享内存，启动游戏
        var tag = $"{Process.GetCurrentProcess().Id}_{Environment.TickCount & 0xFFFFFF:X}";
        var mmfName = "THL_EGG_MMF_" + tag;
        var pipeName = "THL_EGG_PIPE_" + tag;
        byte[] blob;
        using (var ms = new MemoryStream())
        {
            using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
                Write(w, bits, rect, mainHwnd, doc, scene);
            blob = ms.ToArray();
        }
        var mmf = MemoryMappedFile.CreateNew(mmfName, blob.Length);
        using (var vs = mmf.CreateViewStream()) vs.Write(blob, 0, blob.Length);
        blob = Array.Empty<byte>();

        var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        try
        {
            _game = Process.Start(new ProcessStartInfo(exe, $"--mmf {mmfName} --pipe {pipeName} {extraArgs}".TrimEnd()) { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            mmf.Dispose(); server.Dispose();
            TaskDialog.Show("天河落 · 彩蛋", "游戏启动失败：" + ex.Message);
            return Result.Failed;
        }
        var game = _game!;
        var pipeThread = new Thread(() => PipeLoop(server, mmf, game)) { IsBackground = true, Name = "THL.Egg.Pipe" };
        pipeThread.Start();
        return Result.Succeeded;
    }

    // ---------------------------------------------------------------- 版本差异接口（全部反射）
    /// <summary>英尺 → 米：2021+ 用 UnitTypeId.Meters（ForgeTypeId），2020 及以前用 DisplayUnitType.DUT_METERS（2022 已删）。</summary>
    static double ConvertFeetToMeters(double ft, out string how)
    {
        var api = typeof(UnitUtils).Assembly;
        var conv = typeof(UnitUtils).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "ConvertFromInternalUnits" && m.GetParameters().Length == 2).ToList();
        var unitTypeId = api.GetType("Autodesk.Revit.DB.UnitTypeId");
        if (unitTypeId != null)
        {
            var meters = unitTypeId.GetProperty("Meters", BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
            var m = conv.First(x => x.GetParameters()[1].ParameterType.Name == "ForgeTypeId");
            how = "ForgeTypeId UnitTypeId.Meters";
            return (double)m.Invoke(null, new[] { (object)ft, meters! })!;
        }
        var dut = api.GetType("Autodesk.Revit.DB.DisplayUnitType")!;
        var md = conv.First(x => x.GetParameters()[1].ParameterType == dut);
        how = "DisplayUnitType.DUT_METERS";
        return (double)md.Invoke(null, new[] { (object)ft, Enum.Parse(dut, "DUT_METERS") })!;
    }

    /// <summary>ElementId 的数值：2024+ 是 long Value，2023 及以前是 int IntegerValue（2026 已删）。</summary>
    internal static long IdValue(ElementId id, out string how)
    {
        var p = typeof(ElementId).GetProperty("Value");
        if (p != null) { how = "64-BIT ElementId.Value"; return Convert.ToInt64(p.GetValue(id)); }
        how = "32-BIT ElementId.IntegerValue";
        return Convert.ToInt64(typeof(ElementId).GetProperty("IntegerValue")!.GetValue(id));
    }
    internal static long IdValue(ElementId id) => IdValue(id, out _);

    static string Safe(Func<string> f) { try { return f(); } catch { return "?"; } }

    static void Try(List<Bit> bits, string name, Func<(St, string)> f)
    {
        try { var (s, d) = f(); bits.Add(new Bit(s, name, d)); }
        catch (Exception ex)
        {
            var e = ex is TargetInvocationException { InnerException: not null } ti ? ti.InnerException! : ex;
            bits.Add(new Bit(St.Fail, name, $"{e.GetType().Name}: {e.Message}"));
            Log($"BIT {name} 失败：{e}");
        }
    }

    internal static void Log(string text)
    {
        try
        {
            var f = Path.Combine(Store.Root, "logs", "egg.log");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.AppendAllText(f, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n");
        }
        catch { }
    }

    // ---------------------------------------------------------------- 只读导出三维视图
    internal sealed class SceneData
    {
        public bool HasCam;
        public XYZ Eye = XYZ.Zero, Fwd = XYZ.BasisY, Up = XYZ.BasisZ;
        public readonly List<float> V = new();          // 世界坐标（米，未平移）
        public readonly List<int> T = new();            // 三角形顶点索引（全局）
        public readonly List<uint> C = new();           // 每个三角形的颜色 0xRRGGBB
        public readonly List<(long id, int vs, int vc, int ts, int tc)> E = new();
    }

    // 「像素化」策略（目标：几秒内把视图里每个构件都放进游戏，Revit 不卡）：
    //  1) 只要实体构件：相机、模型线、中心线、管道系统这类没有实体的剔掉；离主场地很远的离群构件剔掉（否则地图被撑到几十公里）。
    //  2) 有定位线的（管道、线管、桥架、风管、梁/排管、墙）：沿定位线生成一根方条，截面取真实管径/宽高 —— 不读几何，极快。
    //  3) 大构件（地形、楼板、屋顶、大体量常规模型）：get_Geometry(粗略) 三角化读真实网格，从大到小读，超预算的体素化，最多花 DetailSeconds 秒。
    //     （不用 CustomExporter：它要先把整个视图预处理一遍，大模型光这一步就 10 秒以上，还没法中途停。）
    //  4) 其余小构件（管件、设备、基础…）：包围盒，本来就是像素风。
    const int TriBudget = 450_000;
    const double DetailSeconds = 4;
    const int DetailMax = 30000;
    const double MinDiagFt = 0.05 / 0.3048;           // 包围盒对角线 < 50 mm 的碎件剪掉
    const double DetailDiagFt = 0.3 / 0.3048;         // 对角线 > 0.3 m 的都读真实几何（从大到小，时间到了剩下的用盒子）

    // 类别按数值比：BuiltInCategory 有别名，ToString() 不一定是想要的那个名字；老版本没有的名字（如 OST_Toposolid）TryParse 失败自动跳过
    static HashSet<long> CatIds(params string[] names)
    {
        var set = new HashSet<long>();
        foreach (var n in names) if (Enum.TryParse<BuiltInCategory>(n, out var b)) set.Add((int)b);
        return set;
    }
    static readonly HashSet<long> SkipCats = CatIds(
        "OST_Cameras", "OST_Lines", "OST_CenterLines", "OST_PipingSystem", "OST_DuctSystem", "OST_ElectricalCircuit",
        "OST_SectionBox", "OST_Viewers", "OST_IOSModelGroups", "OST_RvtLinks", "OST_PointClouds", "OST_ImportObjectStyles");

    // 地形、场地、楼板/道路、建筑地坪：游戏里画成棋盘格「半透明」，下面埋着的排管、管道、井能透出来（颜色最高字节当标记）
    const uint Ghost = 0x01000000;
    static readonly HashSet<long> GroundCats = CatIds(
        "OST_Toposolid", "OST_Topography", "OST_Site", "OST_Floors", "OST_BuildingPad", "OST_Roads", "OST_Hardscape", "OST_HardscapeSiteComponents");
    // 楼板只有大片的（道路、场地铺装，> 80 m）才透视；楼里的楼板照常实心，不然又透明又难打
    static bool IsGround(Element e, BoundingBoxXYZ? bb)
    {
        if (e.Category == null) return false;
        long c = IdValue(e.Category.Id);
        if (!GroundCats.Contains(c)) return false;
        if (c != (int)BuiltInCategory.OST_Floors) return true;
        return bb != null && Math.Max(bb.Max.X - bb.Min.X, bb.Max.Y - bb.Min.Y) > 80 / 0.3048;
    }
    static void MarkGhost(SceneData s, int ts) { for (int i = ts; i < s.C.Count; i++) s.C[i] |= Ghost; }

    static (St, string) ExportView(Document doc, View3D view, SceneData scene)
    {
        var sw = Stopwatch.StartNew();
        // 1) 收集：视图里可见的实体模型构件 + 包围盒
        var cand = new List<(Element e, BoundingBoxXYZ bb)>();
        int dropped = 0;
        foreach (var e in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
        {
            var cat = e.Category;
            if (cat == null || cat.CategoryType != CategoryType.Model || e is RevitLinkInstance || e is CurveElement || e is MEPSystem) continue;
            long catId = IdValue(cat.Id);
            if (SkipCats.Contains(catId) || catId == -2008045) continue;   // -2008045：管道中心线
            BoundingBoxXYZ? bb = null;
            try { bb = e.get_BoundingBox(null); } catch { }
            if (bb == null || !(bb.Max.DistanceTo(bb.Min) >= MinDiagFt)) { dropped++; continue; }
            cand.Add((e, bb));
        }
        // 2) 离群：按构件中心的 1%~99% 分位数定主场地，外扩 30%（至少 100 m）以外的不要
        int outliers = 0;
        if (cand.Count > 20)
        {
            var xs = cand.Select(c => (c.bb.Min.X + c.bb.Max.X) / 2).OrderBy(v => v).ToList();
            var ys = cand.Select(c => (c.bb.Min.Y + c.bb.Max.Y) / 2).OrderBy(v => v).ToList();
            var zs = cand.Select(c => (c.bb.Min.Z + c.bb.Max.Z) / 2).OrderBy(v => v).ToList();
            double Q(List<double> l, double q) => l[(int)(q * (l.Count - 1))];
            double x0 = Q(xs, .01), x1 = Q(xs, .99), y0 = Q(ys, .01), y1 = Q(ys, .99), z0 = Q(zs, .01), z1 = Q(zs, .99);
            double m = Math.Max(Math.Max(x1 - x0, y1 - y0) * 0.3, 100 / 0.3048), mz = Math.Max((z1 - z0) * 0.5, 50 / 0.3048);
            double maxDiag = Math.Max(x1 - x0, y1 - y0) * 3 + 200 / 0.3048;
            cand = cand.Where(c =>
            {
                double cx = (c.bb.Min.X + c.bb.Max.X) / 2, cy = (c.bb.Min.Y + c.bb.Max.Y) / 2, cz = (c.bb.Min.Z + c.bb.Max.Z) / 2;
                bool ok = cx > x0 - m && cx < x1 + m && cy > y0 - m && cy < y1 + m && cz > z0 - mz && cz < z1 + mz && c.bb.Max.DistanceTo(c.bb.Min) < maxDiag;
                if (!ok) outliers++;
                return ok;
            }).ToList();
        }
        // 3) 分流：有定位线的 → 方条；大构件 → 真实几何；其余 → 包围盒
        var curve = new List<(Element e, BoundingBoxXYZ bb, Curve c)>();
        var rest = new List<(Element e, BoundingBoxXYZ bb)>();
        foreach (var c in cand)
        {
            Curve? lc = null;
            try { lc = (c.e.Location as LocationCurve)?.Curve; } catch { }
            if (lc != null && lc.IsBound && lc.Length > MinDiagFt) curve.Add((c.e, c.bb, lc)); else rest.Add(c);
        }
        var colors = new Dictionary<long, uint>();
        // 颜色先按「这个视图里看到的颜色」：按图元替换 > 过滤器（列表靠前的优先）> 类别替换；都没有才用材质色
        Dictionary<long, uint> vc;
        try { vc = ViewColors(doc, view, cand.Select(c => c.e)); } catch (Exception ex) { vc = new(); Log("读视图颜色失败：" + ex.Message); }
        uint Col(Element e) => vc.TryGetValue(IdValue(e.Id), out var c) ? c : ElemColor(doc, e, colors);
        var detail = rest.Where(c => c.bb.Max.DistanceTo(c.bb.Min) > DetailDiagFt)
                         .OrderByDescending(c => c.bb.Max.DistanceTo(c.bb.Min)).Take(DetailMax).Select(c => c.e).ToList();
        int detailTris = Math.Max(30_000, TriBudget - (curve.Count + rest.Count) * 12);
        // 面数按构件大小分：地形、大楼板分得多，管件、小设备分得少
        double sumDiag = Math.Max(1e-6, detail.Sum(e => { var b = e.get_BoundingBox(null); return b == null ? 0 : b.Max.DistanceTo(b.Min); }));
        var done = new HashSet<long>(); var noSolid = new HashSet<long>();
        int simplified = 0, shrunkToBox = 0, ghosts = 0; bool timedOut = false;
        var dsw = Stopwatch.StartNew();
        var opt = new Options { DetailLevel = ViewDetailLevel.Coarse };
        foreach (var e in detail)
        {
            if (dsw.Elapsed.TotalSeconds > DetailSeconds) { timedOut = true; break; }
            int vs = scene.V.Count / 3, ts = scene.T.Count / 3;
            try { var g = e.get_Geometry(opt); if (g != null) AddGeometry(doc, scene, g, Col(e), vc.ContainsKey(IdValue(e.Id))); } catch { }
            int tc = scene.T.Count / 3 - ts;
            if (tc == 0) { Cut(scene, vs, ts); noSolid.Add(IdValue(e.Id)); continue; }   // 没有实体（只有线/注释/隐藏几何）：不画，免得包围盒变成盖住全场的大板
            var eb = e.get_BoundingBox(null);
            int perElem = (int)Math.Max(24, Math.Min(20000, detailTris * (eb == null ? 0 : eb.Max.DistanceTo(eb.Min)) / sumDiag));
            if (tc > perElem) { if (Shrink(scene, vs, ts, perElem)) simplified++; else shrunkToBox++; }
            if (IsGround(e, eb)) { MarkGhost(scene, ts); ghosts++; }
            long id = IdValue(e.Id);
            scene.E.Add((id, vs, scene.V.Count / 3 - vs, ts, scene.T.Count / 3 - ts));
            done.Add(id);
        }
        long exportMs = dsw.ElapsedMilliseconds;
        int bars = 0, boxes = 0, skippedBig = 0;
        foreach (var (e, bb, c) in curve)
        {
            int vs = scene.V.Count / 3, ts = scene.T.Count / 3;
            AddBar(scene, e, bb, c, Col(e));
            scene.E.Add((IdValue(e.Id), vs, scene.V.Count / 3 - vs, ts, scene.T.Count / 3 - ts));
            bars++;
        }
        foreach (var (e, bb) in rest)
        {
            long id = IdValue(e.Id);
            if (done.Contains(id) || noSolid.Contains(id)) continue;   // 已经有真实几何 / 没有实体
            if (bb.Max.DistanceTo(bb.Min) > 30 / 0.3048) { skippedBig++; continue; }   // 没读到几何的超大构件不画盒子（多半是族里的参照/隐藏几何撑大的包围盒）
            int vs = scene.V.Count / 3, ts = scene.T.Count / 3;
            AddWorldBox(scene, bb, Col(e));
            if (IsGround(e, bb)) { MarkGhost(scene, ts); ghosts++; }
            scene.E.Add((id, vs, scene.V.Count / 3 - vs, ts, scene.T.Count / 3 - ts));
            boxes++;
        }
        var tris = scene.T.Count / 3;
        var note = $"真实几何 {done.Count}/{detail.Count}" + (simplified > 0 ? $"（体素化 {simplified}）" : "") + $" · 方条 {bars} · 盒子 {boxes + shrunkToBox} · 透视地面 {ghosts}" + (noSolid.Count + skippedBig > 0 ? $" · 无实体/超大跳过 {noSolid.Count + skippedBig}" : "")
                 + (outliers > 0 ? $" · 离群剔除 {outliers}" : "") + (timedOut ? $" · 读几何到 {DetailSeconds:0.#} 秒上限，其余用盒子" : "");
        return (St.Pass, $"{tris / 1000.0:0.0}K TRIS · {scene.E.Count} 构件 · {note} · 读几何 {exportMs} ms / 共 {sw.ElapsedMilliseconds} ms");
    }

    /// <summary>视图里的显示颜色（只读）：图元替换 > 视图过滤器（按列表顺序，先匹配的优先）> 类别替换。
    /// 各年份 API 名字不同（GetOrderedFilters 2021+、SurfaceForegroundPatternColor 2019+ / ProjectionFillColor 2018、GetElementFilter 2019+），全部反射取，取不到就跳过。</summary>
    static Dictionary<long, uint> ViewColors(Document doc, View view, IEnumerable<Element> elems)
    {
        var map = new Dictionary<long, uint>();
        var vt = view.GetType();
        // 1) 按图元替换
        foreach (var e in elems)
        {
            var c = OgsColor(view.GetElementOverrides(e.Id));
            if (c != null) map[IdValue(e.Id)] = c.Value;
        }
        // 2) 过滤器
        var ids = (vt.GetMethod("GetOrderedFilters") ?? vt.GetMethod("GetFilters"))?.Invoke(view, null) as ICollection<ElementId>;
        var enabled = vt.GetMethod("GetIsFilterEnabled");
        if (ids != null)
            foreach (var fid in ids)
            {
                try
                {
                    if (!view.GetFilterVisibility(fid)) continue;
                    if (enabled != null && enabled.Invoke(view, new object[] { fid }) is bool on && !on) continue;
                    var c = OgsColor(view.GetFilterOverrides(fid));
                    if (c == null) continue;
                    IEnumerable<ElementId> hit;
                    if (doc.GetElement(fid) is SelectionFilterElement sf) hit = sf.GetElementIds();
                    else if (doc.GetElement(fid) is ParameterFilterElement pf)
                    {
                        ElementFilter cats = new ElementMulticategoryFilter(pf.GetCategories());
                        var rule = pf.GetType().GetMethod("GetElementFilter")?.Invoke(pf, null) as ElementFilter;
                        hit = new FilteredElementCollector(doc, view.Id).WherePasses(rule == null ? cats : new LogicalAndFilter(cats, rule)).ToElementIds();
                    }
                    else continue;
                    foreach (var id in hit) { long k = IdValue(id); if (!map.ContainsKey(k)) map[k] = c.Value; }
                }
                catch { }
            }
        // 3) 类别替换
        var catColor = new Dictionary<long, uint?>();
        foreach (var e in elems)
        {
            long k = IdValue(e.Id);
            if (map.ContainsKey(k) || e.Category == null) continue;
            long ck = IdValue(e.Category.Id);
            if (!catColor.TryGetValue(ck, out var c)) { try { c = OgsColor(view.GetCategoryOverrides(e.Category.Id)); } catch { c = null; } catColor[ck] = c; }
            if (c != null) map[k] = c.Value;
        }
        return map;
    }

    /// <summary>替换设置里的颜色：有填充图案的用填充色，否则用投影线颜色。</summary>
    static uint? OgsColor(OverrideGraphicSettings o)
    {
        if (o == null) return null;
        var t = o.GetType();
        object? P(string n) { try { return t.GetProperty(n)?.GetValue(o); } catch { return null; } }
        uint? C(object? v) => v is Color c && c.IsValid ? ((uint)c.Red << 16) | ((uint)c.Green << 8) | c.Blue : (uint?)null;
        foreach (var (pat, col) in new[] { ("SurfaceForegroundPatternId", "SurfaceForegroundPatternColor"), ("ProjectionFillPatternId", "ProjectionFillColor") })
            if (P(pat) is ElementId pid && pid != ElementId.InvalidElementId && C(P(col)) is uint fc) return fc;
        return C(P("ProjectionLineColor"));
    }

    /// <summary>构件颜色：材质颜色（按类型缓存）→ 类别材质 → 按类别名哈希。</summary>
    static uint ElemColor(Document doc, Element e, Dictionary<long, uint> cache)
    {
        long key = IdValue(e.GetTypeId());
        if (key <= 0) key = -IdValue(e.Category?.Id ?? ElementId.InvalidElementId) - 10;
        if (cache.TryGetValue(key, out var c)) return c;
        uint col = 0;
        try
        {
            foreach (var mid in e.GetMaterialIds(false))
                if (doc.GetElement(mid) is Material m && m.Color != null && m.Color.IsValid) { col = ((uint)m.Color.Red << 16) | ((uint)m.Color.Green << 8) | m.Color.Blue; break; }
        }
        catch { }
        if (col == 0) col = CategoryColor(e);
        cache[key] = col;
        return col;
    }

    /// <summary>沿定位线放方条：管/线管/桥架用真实截面，其余（梁、排管、墙）从包围盒反推宽高。弧线按折线分段。</summary>
    static void AddBar(SceneData s, Element e, BoundingBoxXYZ bb, Curve c, uint color)
    {
        double w = 0, h = 0;
        double P(BuiltInParameter p) { try { var v = e.get_Parameter(p); return v != null && v.HasValue ? v.AsDouble() : 0; } catch { return 0; } }
        if (e is MEPCurve)
        {
            w = h = Math.Max(Math.Max(P(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER), P(BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM)), P(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM));
            if (w <= 0) { w = Math.Max(P(BuiltInParameter.RBS_CURVE_WIDTH_PARAM), P(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)); h = Math.Max(P(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM), P(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)); }
        }
        else if (e is Wall wall) { try { w = wall.Width; } catch { } }
        var pts = c is Line ? new List<XYZ> { c.GetEndPoint(0), c.GetEndPoint(1) } : c.Tessellate().ToList();
        if (pts.Count > 13) pts = Enumerable.Range(0, 13).Select(k => pts[k * (pts.Count - 1) / 12]).ToList();
        var a = pts[0]; var b = pts[pts.Count - 1];
        double ex = bb.Max.X - bb.Min.X, ey = bb.Max.Y - bb.Min.Y, ez = bb.Max.Z - bb.Min.Z;
        double dz = Math.Abs(b.Z - a.Z);
        if (w <= 0)
        {
            // 包围盒 = 沿线长度 L 的投影 + 截面宽 w 的投影：|cos|·L + |sin|·w = ex，|sin|·L + |cos|·w = ey
            var d = new XYZ(b.X - a.X, b.Y - a.Y, 0);
            double L = d.GetLength(), cs = L > 1e-6 ? Math.Abs(d.X) / L : 1, sn = L > 1e-6 ? Math.Abs(d.Y) / L : 0, det = cs * cs - sn * sn;
            w = pts.Count == 2 && Math.Abs(det) > 0.3 ? (cs * ey - sn * ex) / det : Math.Min(ex, ey);
            if (!(w > 0)) w = Math.Min(ex, ey);
        }
        bool fullHeight = !(e is MEPCurve) && dz < ez * 0.2;   // 墙、水平梁/排管：高度直接用包围盒的上下
        if (h <= 0) h = fullHeight ? ez : Math.Max(ez - dz, Math.Min(w, ez));
        w = Math.Max(w, 0.03 / 0.3048); h = Math.Max(h, 0.03 / 0.3048);
        for (int k = 0; k + 1 < pts.Count; k++)
        {
            var p0 = pts[k]; var p1 = pts[k + 1];
            if (fullHeight) { p0 = new XYZ(p0.X, p0.Y, bb.Min.Z + ez / 2); p1 = new XYZ(p1.X, p1.Y, bb.Min.Z + ez / 2); }
            AddOBox(s, p0, p1, w, h, color);
        }
    }

    /// <summary>沿 p0→p1 的长方体条（截面 w×h，h 在竖直方向）。</summary>
    static void AddOBox(SceneData s, XYZ p0, XYZ p1, double w, double h, uint color)
    {
        var d = p1 - p0;
        if (d.GetLength() < 1e-6) return;
        d = d.Normalize();
        var side = Math.Abs(d.Z) > 0.99 ? XYZ.BasisX : d.CrossProduct(XYZ.BasisZ).Normalize();
        var up = side.CrossProduct(d).Normalize();
        side = side * (w / 2); up = up * (h / 2);
        int b = s.V.Count / 3;
        for (int k = 0; k < 8; k++)
        {
            var p = ((k & 1) == 0 ? p0 : p1) + ((k & 2) == 0 ? -side : side) + ((k & 4) == 0 ? -up : up);
            s.V.Add((float)p.X); s.V.Add((float)p.Y); s.V.Add((float)p.Z);
        }
        BoxFaces(s, b, color);
    }

    static void AddWorldBox(SceneData s, BoundingBoxXYZ bb, uint color)
    {
        var xf = bb.Transform ?? Transform.Identity;
        if (xf.IsIdentity) { AddBox(s, bb.Min.X, bb.Min.Y, bb.Min.Z, bb.Max.X, bb.Max.Y, bb.Max.Z, color); return; }
        double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
        for (int k = 0; k < 8; k++)
        {
            var p = xf.OfPoint(new XYZ((k & 1) == 0 ? bb.Min.X : bb.Max.X, (k & 2) == 0 ? bb.Min.Y : bb.Max.Y, (k & 4) == 0 ? bb.Min.Z : bb.Max.Z));
            x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
        }
        AddBox(s, x0, y0, z0, x1, y1, z1, color);
    }

    static uint CategoryColor(Element e)
    {
        try
        {
            var c = e.Category?.Material?.Color;
            if (c != null && c.IsValid) return ((uint)c.Red << 16) | ((uint)c.Green << 8) | c.Blue;
            var h = (uint)(e.Category?.Name ?? "").GetHashCode();
            return 0x808080u + ((h & 0x3F) << 16) + (((h >> 6) & 0x3F) << 8) + ((h >> 12) & 0x3F);
        }
        catch { return 0xB4B4B4; }
    }

    /// <summary>往场景里加一个轴对齐盒子（英尺坐标，12 个三角形）。</summary>
    static void AddBox(SceneData s, double x0, double y0, double z0, double x1, double y1, double z1, uint color)
    {
        int b = s.V.Count / 3;
        for (int k = 0; k < 8; k++)
        {
            s.V.Add((float)((k & 1) == 0 ? x0 : x1)); s.V.Add((float)((k & 2) == 0 ? y0 : y1)); s.V.Add((float)((k & 4) == 0 ? z0 : z1));
        }
        BoxFaces(s, b, color);
    }

    /// <summary>8 个顶点（下标第 0/1/2 位 = 沿 X/Y/Z 方向哪一端）→ 6 个面 12 个三角形。</summary>
    static void BoxFaces(SceneData s, int b, uint color)
    {
        int[] q = { 0, 2, 3, 1, 4, 5, 7, 6, 0, 1, 5, 4, 2, 6, 7, 3, 0, 4, 6, 2, 1, 3, 7, 5 };
        for (int f = 0; f < 6; f++)
        {
            int a = b + q[f * 4], c1 = b + q[f * 4 + 1], c2 = b + q[f * 4 + 2], c3 = b + q[f * 4 + 3];
            s.T.Add(a); s.T.Add(c1); s.T.Add(c2); s.C.Add(color);
            s.T.Add(a); s.T.Add(c2); s.T.Add(c3); s.C.Add(color);
        }
    }

    /// <summary>把 get_Geometry 的结果（实体面三角化、网格、族实例）写进场景，颜色取面材质。</summary>
    static void AddGeometry(Document doc, SceneData s, GeometryElement g, uint color, bool forced)
    {
        foreach (var o in g)
        {
            if (o is Solid so && so.Faces.Size > 0)
                foreach (Face f in so.Faces)
                {
                    Mesh? m = null;
                    try { m = f.Triangulate(0); } catch { }
                    if (m == null) continue;
                    uint c = color;
                    if (!forced) try { if (doc.GetElement(f.MaterialElementId) is Material mat && mat.Color != null && mat.Color.IsValid) c = ((uint)mat.Color.Red << 16) | ((uint)mat.Color.Green << 8) | mat.Color.Blue; } catch { }
                    AddMesh(s, m, c);
                }
            else if (o is Mesh me) AddMesh(s, me, color);
            else if (o is GeometryInstance gi) { var ig = gi.GetInstanceGeometry(); if (ig != null) AddGeometry(doc, s, ig, color, forced); }
        }
    }

    static void AddMesh(SceneData s, Mesh m, uint color)
    {
        int b = s.V.Count / 3;
        foreach (var p in m.Vertices) { s.V.Add((float)p.X); s.V.Add((float)p.Y); s.V.Add((float)p.Z); }
        for (int i = 0; i < m.NumTriangles; i++)
        {
            var t = m.get_Triangle(i);
            s.T.Add(b + (int)t.get_Index(0)); s.T.Add(b + (int)t.get_Index(1)); s.T.Add(b + (int)t.get_Index(2)); s.C.Add(color);
        }
    }

    /// <summary>把从 (vs,ts) 开始的一个构件压到 budget 个三角形以内：体素化（24/12/6 格，顶点吸附到格心、去掉退化和重复面）；还不行就换成包围盒。返回 true = 体素化成功。</summary>
    static bool Shrink(SceneData s, int vs, int ts, int budget)
    {
        int vc = s.V.Count / 3 - vs, tc = s.T.Count / 3 - ts;
        float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
        for (int i = vs; i < vs + vc; i++)
        {
            float x = s.V[i * 3], y = s.V[i * 3 + 1], z = s.V[i * 3 + 2];
            if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; if (z < z0) z0 = z; if (z > z1) z1 = z;
        }
        float diag = (float)Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0));
        var tri = s.T.GetRange(ts * 3, tc * 3); var col = s.C.GetRange(ts, tc); var ver = s.V.GetRange(vs * 3, vc * 3);
        uint main = col.GroupBy(c => c).OrderByDescending(g => g.Count()).First().Key;   // 颜色取三角形最多的那个
        if (diag > 1e-4f)
            foreach (int res in new[] { 64, 40, 24, 12, 6 })
            {
                float cell = diag / res;
                var map = new Dictionary<long, int>(); var nv = new List<float>(); var nt = new List<int>(); var nc = new List<uint>(); var seen = new HashSet<long>();
                int[] remap = new int[vc];
                for (int i = 0; i < vc; i++)
                {
                    long ix = (long)((ver[i * 3] - x0) / cell), iy = (long)((ver[i * 3 + 1] - y0) / cell), iz = (long)((ver[i * 3 + 2] - z0) / cell);
                    long key = (ix << 42) | (iy << 21) | iz;
                    if (!map.TryGetValue(key, out int ni))
                    {
                        ni = nv.Count / 3; map[key] = ni;
                        nv.Add(x0 + (ix + 0.5f) * cell); nv.Add(y0 + (iy + 0.5f) * cell); nv.Add(z0 + (iz + 0.5f) * cell);
                    }
                    remap[i] = ni;
                }
                for (int t = 0; t < tc; t++)
                {
                    int a = remap[tri[t * 3] - vs], b = remap[tri[t * 3 + 1] - vs], c = remap[tri[t * 3 + 2] - vs];
                    if (a == b || b == c || a == c) continue;
                    int lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c)), mid = a + b + c - lo - hi;
                    if (!seen.Add(((long)lo << 42) | ((long)mid << 21) | (uint)hi)) continue;
                    nt.Add(vs + a); nt.Add(vs + b); nt.Add(vs + c); nc.Add(col[t]);
                }
                if (nt.Count / 3 <= budget && nt.Count > 0)
                {
                    Cut(s, vs, ts);
                    s.V.AddRange(nv); s.T.AddRange(nt); s.C.AddRange(nc);
                    return true;
                }
            }
        Cut(s, vs, ts);
        AddBox(s, x0, y0, z0, x1, y1, z1, main);
        return false;
    }

    static void Cut(SceneData s, int vs, int ts)
    {
        s.V.RemoveRange(vs * 3, s.V.Count - vs * 3);
        s.T.RemoveRange(ts * 3, s.T.Count - ts * 3);
        s.C.RemoveRange(ts, s.C.Count - ts);
    }

    // ---------------------------------------------------------------- 二进制格式（与 THL.Egg/Scene.cs 一致）
    static void Write(BinaryWriter w, List<Bit> bits, int[] rect, IntPtr hwnd, Document? doc, SceneData s)
    {
        const float FT = 0.3048f;
        w.Write(Encoding.ASCII.GetBytes("THL1")); w.Write(1);
        w.Write(Store.HostRevitYear); w.Write(HostUpdater.Build); w.Write(HostUpdater.Current.ToString());
        w.Write(doc?.Title ?? ""); w.Write(doc?.ActiveView?.Name ?? "");
        w.Write(bits.Count);
        foreach (var b in bits) { w.Write((byte)b.Status); w.Write(b.Name); w.Write(b.Detail); }
        foreach (var r in rect) w.Write(r);
        w.Write(hwnd.ToInt64());

        // 包围盒 → 平移到「水平中心、最低点 = 0」，避免大坐标的浮点抖动
        float minx = float.MaxValue, miny = float.MaxValue, minz = float.MaxValue, maxx = float.MinValue, maxy = float.MinValue, maxz = float.MinValue;
        for (int i = 0; i < s.V.Count; i += 3)
        {
            float x = s.V[i], y = s.V[i + 1], z = s.V[i + 2];
            if (x < minx) minx = x; if (x > maxx) maxx = x; if (y < miny) miny = y; if (y > maxy) maxy = y; if (z < minz) minz = z; if (z > maxz) maxz = z;
        }
        float ox = 0, oy = 0, oz = 0;
        if (s.V.Count > 0) { ox = (minx + maxx) / 2; oy = (miny + maxy) / 2; oz = minz; }
        w.Write(s.HasCam);
        void P(XYZ p, bool point) { w.Write(((float)p.X - (point ? ox : 0)) * FT); w.Write(((float)p.Y - (point ? oy : 0)) * FT); w.Write(((float)p.Z - (point ? oz : 0)) * FT); }
        P(s.Eye, true); P(s.Fwd, false); P(s.Up, false);
        w.Write(s.E.Count); w.Write(s.V.Count / 3); w.Write(s.T.Count / 3);
        foreach (var e in s.E) { w.Write(e.id); w.Write(e.vs); w.Write(e.vc); w.Write(e.ts); w.Write(e.tc); }
        for (int i = 0; i < s.V.Count; i += 3) { w.Write((s.V[i] - ox) * FT); w.Write((s.V[i + 1] - oy) * FT); w.Write((s.V[i + 2] - oz) * FT); }
        foreach (var t in s.T) w.Write(t);
        foreach (var c in s.C) w.Write(c);
    }

    // ---------------------------------------------------------------- 命名管道 + ExternalEvent
    static ExternalEvent? _event;
    static EggHandler? _handler;

    sealed class EggHandler : IExternalEventHandler
    {
        public readonly Queue<string> Requests = new();
        public Action<string>? Reply;
        public string GetName() => "THL Egg";
        public void Execute(UIApplication app)
        {
            while (true)
            {
                string? req;
                lock (Requests) req = Requests.Count > 0 ? Requests.Dequeue() : null;
                if (req == null) break;
                try
                {
                    if (req.StartsWith("PING "))
                    {
                        // 这里已经在 Revit 主线程：读一下活动文档，证明 API 上下文可用
                        var title = app.ActiveUIDocument?.Document?.Title ?? "(无文档)";
                        Reply?.Invoke($"PONG {req.Substring(5)} {Environment.CurrentManagedThreadId} {title}");
                    }
                }
                catch (Exception ex) { Reply?.Invoke("ERR " + ex.GetType().Name + ": " + ex.Message.Replace('\n', ' ')); Log("ExternalEvent 出错：" + ex); }
            }
        }
    }

    static void PipeLoop(NamedPipeServerStream server, MemoryMappedFile mmf, Process game)
    {
        // 游戏没连上就退出了：关掉管道，WaitForConnection 会抛异常退出
        game.EnableRaisingEvents = true;
        game.Exited += (_, _) => { try { server.Dispose(); } catch { } try { mmf.Dispose(); } catch { } };
        try
        {
            server.WaitForConnection();
            var reader = new StreamReader(server, new UTF8Encoding(false));
            var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true };
            var wlock = new object();
            _handler!.Reply = s => { try { lock (wlock) writer.WriteLine(s); } catch { } };
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line == "LOADED") { try { mmf.Dispose(); } catch { } continue; }   // 游戏已拷走数据，共享内存马上释放
                if (line.StartsWith("PING "))
                {
                    lock (_handler.Requests) _handler.Requests.Enqueue(line);
                    var r = _event?.Raise();
                    if (r != ExternalEventRequest.Accepted && r != ExternalEventRequest.Pending)
                        _handler.Reply?.Invoke("ERR ExternalEvent.Raise → " + r);
                }
                if (line == "BYE") break;
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException || ex is IOException) { }
        catch (Exception ex) { Log("管道出错：" + ex); }
        finally
        {
            try { server.Dispose(); } catch { }
            try { mmf.Dispose(); } catch { }
            if (_handler != null) _handler.Reply = null;
        }
    }

    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
}
