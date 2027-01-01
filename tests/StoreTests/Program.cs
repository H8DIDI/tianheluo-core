using System.IO.Compression;
using THL.Host;

int fail = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fail++; }

// 用独立的 APPDATA，避免动到真实数据
var tmp = Path.Combine(Path.GetTempPath(), "thl-test-" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("THL_HOME", Path.Combine(tmp, "Tianheluo"));
Directory.CreateDirectory(tmp);
Console.WriteLine("Root = " + Store.Root);
Check("Root 在测试目录下", Store.Root.StartsWith(tmp));

var dist = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../dist"));
var pkgs = Directory.GetFiles(dist, "*.thlp");
Check("dist 里有插件包", pkgs.Length >= 4);

foreach (var p in pkgs) Store.InstallPackage(p);
var list = Store.List();
Check("安装后列出全部插件", list.Count == pkgs.Length);
Check("每个插件的主文件都存在", list.All(i => File.Exists(Path.Combine(i.Dir, i.MainFile))));
Check("识别出 Python 型插件", list.Count(i => i.Manifest.IsPython) >= 10);

Store.SetEnabled("well-depth", false);
Check("停用生效", !Store.List().First(i => i.Manifest.Id == "well-depth").Enabled);
Store.SetEnabled("well-depth", true);
Check("再启用生效", Store.List().First(i => i.Manifest.Id == "well-depth").Enabled);

// 随 Revit 启动：默认关；打开、出错只关自己、停用记录不受影响、更新保留、卸载清掉
Check("随启动默认全关", Store.LoadConfig().Startup.Count == 0 && !Store.List().Any(i => i.Manifest.Startup));
Store.SetStartup("well-depth", true); Store.SetStartup("well-depth", true); Store.SetStartup("well-number", true);
Check("打开随启动不重复", string.Join(",", Store.LoadConfig().Startup) == "well-depth,well-number");
Store.StartupFailed("well-depth", "测试");
Check("出错只关掉自己", string.Join(",", Store.LoadConfig().Startup) == "well-number" && Store.LoadConfig().StartupErrors["well-depth"] == "测试" && Store.List().First(i => i.Manifest.Id == "well-depth").Enabled);
Store.SetStartup("well-depth", true);
Check("重新打开清掉出错记录", Store.LoadConfig().StartupErrors.Count == 0);
Store.InstallPackage(pkgs.First(p => Path.GetFileName(p).StartsWith("well-depth")));
Check("更新插件保留随启动", Store.LoadConfig().Startup.Contains("well-depth"));

// 原地更新：改版本号后重装，旧文件被替换
Store.InstallPackage(pkgs[0]);
Check("重复安装不产生重复项", Store.List().Count == pkgs.Length);

Store.Uninstall("well-number");
Check("卸载后少一个", Store.List().Count == pkgs.Length - 1);
Check("卸载后不再随启动", !Store.LoadConfig().Startup.Contains("well-number"));

// 恶意包：zip-slip
var evil = Path.Combine(tmp, "evil.thlp");
using (var z = ZipFile.Open(evil, ZipArchiveMode.Create))
{
    var e = z.CreateEntry("plugin.json");
    using (var w = new StreamWriter(e.Open())) w.Write("{\"id\":\"evil\",\"name\":\"x\",\"version\":\"1.0.0\",\"dll\":\"a.dll\",\"entry\":\"A.B\"}");
    z.CreateEntry("a.dll");
    var bad = z.CreateEntry("../../escaped.txt");
    using (var w = new StreamWriter(bad.Open())) w.Write("pwned");
}
bool threw = false; try { Store.InstallPackage(evil); } catch (InvalidDataException) { threw = true; }
Check("路径穿越的包被拒绝", threw);
Check("没有文件逃出安装目录", !File.Exists(Path.Combine(tmp, "Tianheluo", "escaped.txt")) && !File.Exists(Path.Combine(tmp, "escaped.txt")));
Check("失败的安装不留残余", !Directory.Exists(Path.Combine(Store.PluginsDir, "evil")) && !Directory.Exists(Path.Combine(Store.PluginsDir, "evil.new")));

// 非法 id
var badId = Path.Combine(tmp, "badid.thlp");
using (var z = ZipFile.Open(badId, ZipArchiveMode.Create))
{
    var e = z.CreateEntry("plugin.json");
    using (var w = new StreamWriter(e.Open())) w.Write("{\"id\":\"../x\",\"name\":\"x\",\"version\":\"1.0.0\",\"dll\":\"a.dll\",\"entry\":\"A.B\"}");
}
threw = false; try { Store.InstallPackage(badId); } catch (InvalidDataException) { threw = true; }
Check("非法 id 被拒绝", threw);

// hostApi 高于宿主支持的版本 → 拒绝，且不留残余
var future = Path.Combine(tmp, "future.thlp");
using (var z = ZipFile.Open(future, ZipArchiveMode.Create))
{
    var e = z.CreateEntry("plugin.json");
    using (var w = new StreamWriter(e.Open())) w.Write("{\"id\":\"future-plugin\",\"name\":\"f\",\"version\":\"1.0.0\",\"hostApi\":" + (Store.HostApiVersion + 1) + ",\"type\":\"python\",\"script\":\"s.py\"}");
    z.CreateEntry("s.py");
}
string apiMsg = ""; threw = false; try { Store.InstallPackage(future); } catch (InvalidDataException ex) { threw = true; apiMsg = ex.Message; }
Check("hostApi 过高的包被拒绝", threw && apiMsg.Contains("更新的宿主"));
Check("hostApi 被拒绝后不留残余", !Directory.Exists(Path.Combine(Store.PluginsDir, "future-plugin")));

// SHA256 校验：清单里的校验值不符 → 拒绝安装；正确 → 安装成功
var good = pkgs[0];
var goodHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(good))).ToLowerInvariant();
var goodId = System.Text.Json.JsonDocument.Parse(new StreamReader(ZipFile.OpenRead(good).GetEntry("plugin.json")!.Open()).ReadToEnd()).RootElement.GetProperty("id").GetString()!;
Store.Uninstall(goodId);
threw = false; try { await Store.InstallFromCatalogAsync(new CatalogItem { Id = goodId, Download = new Uri(good).AbsoluteUri, Sha256 = new string('0', 64) }); } catch (Store.StaleCatalogException) { threw = true; }
Check("SHA256 不符被拒绝", threw && !Directory.Exists(Path.Combine(Store.PluginsDir, goodId)));
await Store.InstallFromCatalogAsync(new CatalogItem { Id = goodId, Download = new Uri(good).AbsoluteUri, Sha256 = goodHash.ToUpperInvariant() });
Check("SHA256 正确可安装（大小写不敏感）", Directory.Exists(Path.Combine(Store.PluginsDir, goodId)));

// 签名（tools/thl_sign.py 签，PkgSig 验）。dist 里的包要先签过：python tools/thl_sign.py sign dist/*.thlp
Check("dist 的包是天河落签名", Store.InspectPackage(good).Level == SigLevel.Verified);
var goodInst = Store.List().First(i => i.Manifest.Id == goodId);
Check("已安装插件显示已认证", Store.SignatureOf(goodInst).Level == SigLevel.Verified);
string Rewrite(string src, string name, Func<string, byte[], byte[]?> f)
{
    var dst = Path.Combine(tmp, name);
    using var zin = ZipFile.OpenRead(src);
    using var zout = ZipFile.Open(dst, ZipArchiveMode.Create);
    foreach (var e in zin.Entries)
    {
        if (string.IsNullOrEmpty(e.Name)) continue;
        using var ms = new MemoryStream(); using (var s = e.Open()) s.CopyTo(ms);
        var data = f(e.FullName, ms.ToArray());
        if (data == null) continue;
        using var o = zout.CreateEntry(e.FullName).Open(); o.Write(data, 0, data.Length);
    }
    return dst;
}
var mainName = goodInst.MainFile.Replace('\\', '/');
var tampered = Rewrite(good, "tampered.thlp", (n, d) => n == mainName ? d.Concat(new byte[] { 32 }).ToArray() : d);
Check("被改过的包：检查结果是签名不符", Store.InspectPackage(tampered).Level == SigLevel.Bad);
string msg = ""; threw = false; try { Store.InstallPackage(tampered); } catch (InvalidDataException ex) { threw = true; msg = ex.Message; }
Check("被改过的包：本地安装也拒绝", threw && msg.Contains("签名校验失败"));
var unsigned = Rewrite(good, "unsigned.thlp", (n, d) => n == "signature.json" ? null : d);
Check("去掉签名的包：识别为未签名", Store.InspectPackage(unsigned).Level == SigLevel.Unsigned);
threw = false; try { await Store.InstallFromCatalogAsync(new CatalogItem { Id = goodId, Download = new Uri(unsigned).AbsoluteUri }); } catch (InvalidDataException ex) { threw = true; msg = ex.Message; }
Check("商店安装未签名的包被拒绝", threw && msg.Contains("没有天河落签名"));
Store.InstallPackage(unsigned);
Check("本地安装未签名的包可以（开放开发）", Store.SignatureOf(Store.List().First(i => i.Manifest.Id == goodId)).Level == SigLevel.Unsigned);
Store.InstallPackage(good);
goodInst = Store.List().First(i => i.Manifest.Id == goodId);
File.WriteAllText(Path.Combine(goodInst.Dir, "run.log"), "日志");
Check("插件目录多出日志文件不影响认证", Store.SignatureOf(goodInst).Level == SigLevel.Verified);
File.WriteAllText(Path.Combine(goodInst.Dir, "extra.py"), "print(1)");
Check("插件目录多出 .py 显示被改过", Store.SignatureOf(goodInst).Level == SigLevel.Bad);
File.Delete(Path.Combine(goodInst.Dir, "extra.py"));
File.AppendAllText(Path.Combine(goodInst.Dir, goodInst.MainFile), " ");
Check("改了主文件显示被改过", Store.SignatureOf(goodInst).Level == SigLevel.Bad);

// 更新后马上读到新版本号：包里的文件时间固定、两版 plugin.json 一样长，不能靠时间和大小认（2027-01-01 用户遇到「更新了还一直提示更新」）
string SameSize(string ver)
{
    var f = Path.Combine(Path.GetTempPath(), "thl-samesize-" + ver + ".thlp");
    File.Delete(f);
    using var z = System.IO.Compression.ZipFile.Open(f, System.IO.Compression.ZipArchiveMode.Create);
    foreach (var (n, text) in new[] { ("plugin.json", "{\"id\":\"same-size\",\"name\":\"同长度\",\"version\":\"" + ver + "\",\"type\":\"python\",\"script\":\"main.py\"}"), ("main.py", "print(1)") })
    {
        var e = z.CreateEntry(n); e.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var w = new StreamWriter(e.Open()); w.Write(text);
    }
    return f;
}
string SameVer() => Store.List().First(p => p.Manifest.Id == "same-size").Manifest.Version;
Store.InstallPackage(SameSize("0.1.1"));
var v1 = SameVer();
Store.InstallPackage(SameSize("0.1.2"));
Check("更新后马上是新版本号，不用重启", v1 == "0.1.1" && SameVer() == "0.1.2");
Store.Uninstall("same-size");

// 功能区槽位：顺序、分配、紧凑
Check("可达 200", Store.MaxSlots == 200);
Store.SetSlotOrder(new[] { "a", "b", "c" });
Check("SetSlotOrder 决定顺序", Store.SlotOf("a") == 1 && Store.SlotOf("b") == 2 && Store.SlotOf("c") == 3);
Check("AssignSlot 已有返回原槽", Store.AssignSlot("b") == 2);
Check("AssignSlot 新插件排到末尾", Store.AssignSlot("d") == 4);
Store.ReleaseMissingSlots(new[] { "a", "c", "d" }); // 移除 b
Check("ReleaseMissingSlots 去洞紧凑重排", Store.SlotOf("a") == 1 && Store.SlotOf("c") == 2 && Store.SlotOf("d") == 3 && Store.SlotOf("b") == 0);
Store.MakeRoomForEnabled(new[] { "a", "d", "e" });
Check("位置够时停用的插件保留原位置", Store.SlotOf("c") == 2);
Store.SetSlotOrder(Enumerable.Range(1, Store.MaxSlots).Select(i => "p" + i));   // 200 个占满，p2 停用，再装一个 new
Store.MakeRoomForEnabled(Enumerable.Range(1, Store.MaxSlots).Where(i => i != 2).Select(i => "p" + i).Concat(new[] { "new" }));
Check("位置满时停用的让出来，新装的有按钮", Store.SlotOf("p2") == 0 && Store.SlotOf("p3") == 2 && Store.AssignSlot("new") == Store.MaxSlots);
Store.SetSlotOrder(new[] { "a", "c", "d" });

// 默认常用插件与功能区布局
Check("常用插件编号不重复", Preset.Items.Select(i => i.Id).Distinct().Count() == Preset.Items.Length);
Check("归类表里的面板都有效", Preset.Items.All(i => Layout.Panels.Contains(i.Panel) && Taxonomy.PanelOf(i.Id) == i.Panel));
Preset.Restore();
Check("默认全部装齐", Preset.Pending().Count == Preset.Items.Count(i => Store.List().All(p => p.Manifest.Id != i.Id)) && Preset.Pending().Any(i => i.Id == "tile-layout") && Preset.Pending().Any(i => i.Id == "room-finish"));
{   // 老用户：自己卸载过的不再装回来，点「补齐」才装；旧版存的构件勾选不影响
    Store.Uninstall("well-depth");
    Check("卸载过的不自动装回来", Preset.Pending().All(i => i.Id != "well-depth") && Preset.Progress() is var p && p.Missing == p.Waiting + 1);
    Preset.Restore();
    Check("点补齐后重新装", Preset.Pending().Any(i => i.Id == "tile-layout") && Preset.Progress() is var q && q.Missing == q.Waiting);
    var order = Preset.DownloadOrder(Preset.Items);
    Check("先下功能区上露出来的", order.Count == Preset.Items.Length && order.Take(Layout.Panels.Length).Select(i => i.Panel).Distinct().Count() == Layout.Panels.Length);
}
var plans = Layout.Plan(Preset.Items.Select(i => (i.Id, "")));
Check("面板顺序固定", plans.Select(p => p.Title).SequenceEqual(Layout.Panels.Where(t => Preset.Items.Any(i => i.Panel == t))));
Check("每列 1～3 个、每面板最多两列", plans.All(p => p.Columns.Count <= 2 && p.Columns.All(c => c.Count is >= 1 and <= 3)));
var many = Layout.Plan(Enumerable.Range(1, 9).Select(i => ("x" + i, "机电管线"))).Single();
Check("超过 6 个：前 5 个直显，其余进「更多」", many.Columns.SelectMany(c => c).Count() == 6 && many.Columns[1][2] == null && many.More.SequenceEqual(new[] { "x6", "x7", "x8", "x9" }));
Check("4 个排成 2+2", Layout.Plan(Enumerable.Range(1, 4).Select(i => ("y" + i, "机电管线"))).Single().Columns.Select(c => c.Count).SequenceEqual(new[] { 2, 2 }));
string Btn(string id) => Preset.ButtonText(id, Preset.Find(id)?.Name ?? id);
double Total(List<Layout.PanelPlan> ps) => ps.Sum(p => Layout.Width(p, Btn));
var everything = Preset.Items.Select(i => (i.Id, "")).ToList();
foreach (var room in new[] { 1280.0, 1366, 1536, 1920 })
    Check($"屏宽 {room} 放得下全部面板", Total(Layout.Fit(everything, room, Btn)) <= room - 90 && Layout.Fit(everything, room, Btn).Count == plans.Count
        && Layout.Fit(everything, room, Btn).Sum(p => p.Columns.Sum(c => c.Count(x => x != null)) + p.More.Count) == everything.Count);
Check("够宽就不收", Total(Layout.Fit(everything, 4000, Btn)) == Total(plans) && Total(Layout.Fit(everything, 0, Btn)) == Total(plans));
Check("没有短名的长名字会截短", Preset.ButtonText("q1", "机电过滤器与视图样板") == "机电过滤器…" && Preset.ButtonText("q2", "构件换标高（位置不动）") == "构件换标高" && Preset.ButtonText("q3", "") == "q3");
Check("协同交付的顺序", Preset.Items.Where(i => i.Panel == Layout.Share).Select(i => i.Id).SequenceEqual(new[] { "web-preview", "lan-view", "model-export" }));
Check("管线碰撞并进碰撞检查", Preset.ToRetire(new List<(string, string)> { ("clash-any", "0.3.0"), ("mep-clash", "0.2.0") }, new List<string>()).SequenceEqual(new[] { "mep-clash" })
    && Preset.ToRetire(new List<(string, string)> { ("clash-any", "0.2.0"), ("mep-clash", "0.2.0") }, new List<string>()).Count == 0);
{
    var keep = Store.LoadConfig().Slots;
    Store.SetSlotOrder(new[] { "b", "a" }); Store.AdoptNewLayout();
    Check("换新布局时顺序重排一次", Store.SlotMap().Count == 0);
    Store.SetSlotOrder(new[] { "b", "a" }); Store.AdoptNewLayout();
    Check("之后用户排的不动", Store.SlotOf("b") == 1);
    var c = Store.LoadConfig(); c.Slots = keep; Store.SaveConfig(c);
}
Check("认不出的分类进「工具」", Layout.PanelOf("z", "什么") == Layout.Tools && Preset.Items.All(i => !Store.DisplayName(i.AsManifest()).Contains("摸鱼")));

// 快捷键
// Revit 自己的命令表（含默认键）：按按钮名认命令、不动别人的键、换面板带走用户的键
var live = new Dictionary<string, List<string>> { ["ID_ALIGN"] = new() { "AL" }, ["mine"] = new() { "DD" }, ["X_%天河落%编辑修改%THL_Slot1001"] = new(), ["X_%天河落%编辑修改%THL_Slot1002"] = new(), ["X_%天河落%新面板%THL_Slot1003"] = new() };
var liveIds = new Dictionary<string, string> { ["mep-tidy"] = "old-tidy" }; var liveDone = new List<string> { "mep-tidy" };
var liveSaved = System.Xml.Linq.XElement.Parse("<Shortcuts><ShortcutItem CommandId=\"old-tidy\" Shortcuts=\"QQ\"/></Shortcuts>");
var liveChanged = Shortcuts.Merge(live, new[] { B("mep-bridge", "a%THL_Slot1001"), B("break-tool", "a%THL_Slot1002"), B("mep-tidy", "a%THL_Slot1003"), B("mep-focus", "a%THL_Slot1999") }, liveSaved, liveIds, liveDone);
Check("命令表上写默认键、冲突的不写", live["X_%天河落%编辑修改%THL_Slot1001"].SequenceEqual(new[] { "LJ" }) && live["X_%天河落%编辑修改%THL_Slot1002"].Count == 0 && live["ID_ALIGN"].SequenceEqual(new[] { "AL" }));
Check("换面板的按钮带走原来的键", live["X_%天河落%新面板%THL_Slot1003"].SequenceEqual(new[] { "QQ" }) && liveChanged.Count == 2);

// 合并掉的旧插件：新工具装着且版本够才停用，停用过的不再动
var have = new List<(string, string)> { ("break-tool", "0.3.1"), ("mep-break", "0.1.4"), ("bank-break", "0.1.0"), ("mep-hop", "0.1.0") };
Check("旧打断插件自动停用", Preset.ToRetire(have, new List<string>()).SequenceEqual(new[] { "mep-break", "bank-break" }));
Check("用户又打开的不再停用", Preset.ToRetire(have, new List<string> { "mep-break" }).SequenceEqual(new[] { "bank-break" }));
Check("太旧的打断工具功能不全，先不停用", Preset.ToRetire(new List<(string, string)> { ("break-tool", "0.1.1"), ("mep-break", "0.1.4") }, new List<string>()).Count == 0);
Check("功能区短名不超过五个字", Preset.Short.Values.All(v => v.Length <= 5) && Layout.Panels.All(v => v.Length == 4));
Check("关掉默认快捷键后不再新增", !Shortcuts.Apply(System.Xml.Linq.XElement.Parse("<Shortcuts/>"), new[] { new Shortcuts.Button("break-tool", "c", "打断工具", "天河落") }, new Dictionary<string, string>(), new List<string>(), add: false));

var table = System.Xml.Linq.XElement.Parse("<Shortcuts><ShortcutItem CommandId=\"ID_ALIGN\" Shortcuts=\"AL\"/><ShortcutItem CommandId=\"mine\" Shortcuts=\"DD\"/><ShortcutItem CommandId=\"c-tidy\" Shortcuts=\"QQ\"/></Shortcuts>");
Shortcuts.Button B(string id, string cmd) => new(id, cmd, id, "天河落");
var cmds = new Dictionary<string, string>(); var keysDone = new List<string>();
string KeyOf(string cmd) => (string?)table.Elements().FirstOrDefault(e => (string?)e.Attribute("CommandId") == cmd)?.Attribute("Shortcuts") ?? "";
var btns = new[] { B("mep-bridge", "c-bridge"), B("break-tool", "c-break"), B("mep-tidy", "c-tidy"), B("season-fx", "c-plan") };
Check("写默认快捷键", Shortcuts.Apply(table, btns, cmds, keysDone) && KeyOf("c-bridge") == "LJ");
Check("和已有的冲突就不设，也不改别人的", KeyOf("c-break") == "" && KeyOf("mine") == "DD" && KeyOf("ID_ALIGN") == "AL");
Check("用户给插件设过的不覆盖", KeyOf("c-tidy") == "QQ");
Check("不常用的不设", KeyOf("c-plan") == "");
Check("第二次启动没有改动", !Shortcuts.Apply(table, btns, cmds, keysDone) && keysDone.Contains("mep-bridge"));
table.Elements().First(e => (string?)e.Attribute("CommandId") == "c-bridge").SetAttributeValue("Shortcuts", null);
Check("用户删掉后不再设回", !Shortcuts.Apply(table, btns, cmds, keysDone) && KeyOf("c-bridge") == "");
Check("按钮换位置，快捷键跟着走", Shortcuts.Apply(table, new[] { B("mep-tidy", "c-tidy-more") }, cmds, keysDone) && KeyOf("c-tidy-more") == "QQ" && KeyOf("c-tidy") == "");
var native = "32 3F 3O 3W AA AC AD AF AL AP AR AT AW BM BR BS BT BX CA CC CD CE CF CFG CFS CG CL CM CN CO CP CS CT CU CV CX DA DC DE DF DI DL DM DR DT EC EE EG EH EL EOD EOG EOH EOT EP ER ES EU EW EX FD FF FG FL FN11 FN9 FP FR FS FT GD GL GP GR HC HH HI HL HR HT IC JP JY JZ KS LC LD LF LG LH LI LL LM LO LW MA MD ME MM MN MP MR MS MV NF OF PA PB PC PD PE PF PI PK PL PM PN PP PS PT PV PX R3 RA RB RC RD RE RF RG RH RI RL RM RN RO RP RR RT RW RY S2 SA SB SC SD SE SF SH SI SK SL SM SN SO SP SQ SR SS ST SU SW SX SZ TF TG TL TR TV TW TX UG UN UP VG VH VOG VOH VOT VP VR VU VV WA WF WN WT ZA ZC ZE ZF ZO ZP ZR ZS ZV ZX ZZ".Split(' ');   // Revit 2021/2024/2025 自带快捷键
Check("默认键和 Revit 自带的、彼此之间都不重合也不为前缀", Shortcuts.Defaults.All(a => !native.Any(n => n.StartsWith(a.Key) || a.Key.StartsWith(n)) && Shortcuts.Defaults.All(c => a.Id == c.Id || !a.Key.StartsWith(c.Key))));
Check("每个常用插件都有默认键", Preset.Items.All(i => Shortcuts.Defaults.Any(d => d.Id == i.Id)) && Shortcuts.Defaults.All(d => d.Key.Length is >= 2 and <= 5));
Check("按钮编号固定", Store.ButtonNumber(Preset.Items[0].Id, new[] { Preset.Items[0].Id }) == 1 && Store.ButtonNumber("zzz", new[] { "zzz" }) == Preset.Items.Length + 1 && Store.ButtonNumber("zzz", new[] { "zzz" }) == Preset.Items.Length + 1);
{   // 名单改过以后，老用户的旧编号不能和新插件撞（12-31 实机：点「模型导出」弹出工位猫）
    var c = Store.LoadConfig(); c.Buttons.Clear();
    var (cat, web) = ("desk-cat", Preset.Items[4].Id); c.Buttons[cat] = 5; Store.SaveConfig(c);
    var got = Store.ButtonNumber(web, new[] { cat, web });
    Check("预留的按钮号被占就另分", got != 5 && Store.ButtonNumber(cat, new[] { cat, web }) == 5);
    c = Store.LoadConfig(); c.Buttons[web] = 5; c.CommandIds[web] = "cat-path"; c.ShortcutDone.Add(web); Store.SaveConfig(c);
    Check("已经撞号的自动修好", Store.ButtonNumber(web, new[] { cat, web }) != 5 && Store.ButtonNumber(cat, new[] { cat, web }) == 5);
    Check("撞号修好后不带走别人的快捷键", !Store.LoadConfig().CommandIds.ContainsKey(web) && !Store.LoadConfig().ShortcutDone.Contains(web));
    foreach (var x in Preset.Items) Store.ButtonNumber(x.Id, new[] { cat, web });
    Check("按钮号两两不同", Store.LoadConfig().Buttons.Values.Distinct().Count() == Store.LoadConfig().Buttons.Count);
}

Check("版本比较 0.2.0 > 0.1.0", Store.IsNewer("0.2.0", "0.1.0"));
Check("版本比较 0.1.0 不大于 0.1.0", !Store.IsNewer("0.1.0", "0.1.0"));

Directory.Delete(tmp, true);
Console.WriteLine(fail == 0 ? "ALL PASS" : fail + " FAILED");
return fail;
