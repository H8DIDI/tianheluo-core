// 插件中心模糊搜索的回归测试：拿几条有代表性的插件，核对各种写法能不能把对的插件排在第一。
// 官网 search.js 用的是同一套规则，tianheluo-web 的 tools/test_search.js 是同样的用例。
using THL.Host;

int fail = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fail++; }

var items = new List<CatalogItem>
{
    new() { Id = "export-dwg", Name = "图纸批量导出", Category = "图纸与导出", Summary = "按图纸批量导出 DWG / PDF。", Aliases = { "一键导出图纸DWG/PDF" }, Pitch = new Pitch { Verb = "导出", Obj = "图纸", Result = "DWG/PDF 文件" } },
    new() { Id = "dup-instances", Name = "重叠重复构件清理", Category = "模型检查与清理", Summary = "找出位置完全重叠的重复构件，确认后删除。" },
    new() { Id = "well-number", Name = "构件编号", Category = "井与管线", Summary = "按顺序给井等构件编号。" },
    new() { Id = "family-rename", Name = "族与类型批量改名", Category = "参数与族", Summary = "按规则批量修改族和类型的名称。" },
    new() { Id = "mep-hop", Name = "管线过障翻弯", Category = "管线调整", Summary = "管线遇到障碍时上翻或下翻绕过。" },
    new() { Id = "mep-clash", Name = "管线碰撞检查", Category = "管线调整", Summary = "检查管线与结构的碰撞。" },
    new() { Id = "road-builder", Name = "道路生成", Category = "建模辅助", Summary = "画几条模型线当道路中心线，自动生成车行道、路缘石和人行道。" },
    new() { Id = "desk-cat", Name = "工位猫", Category = "工位小工具", Summary = "桌面上养一只猫。" },
};
string Top(string q) => FuzzySearch.Rank(items, c => c.SearchDoc, q).FirstOrDefault()?.Id ?? "(无)";
void Expect(string q, string id) { var t = Top(q); Check($"「{q}」→ {id}" + (t == id ? "" : $"（实际 {t}）"), t == id); }

Expect("导出", "export-dwg");          // 原文
Expect("daochu", "export-dwg");        // 全拼
Expect("dc", "export-dwg");            // 首字母
Expect("tzdc", "export-dwg");          // 首字母跳字
Expect("tuzhi导出", "export-dwg");     // 拼音汉字混打
Expect("输出图纸", "export-dwg");      // 近义词
Expect("export", "export-dwg");        // 英文 id
Expect("构建编号", "well-number");     // 同音错字
Expect("goujianbianhao", "well-number");
Expect("删除重复构件", "dup-instances"); // 说要干什么
Expect("chongfu", "dup-instances");
Expect("改个族名字", "family-rename");
Expect("管子翻弯", "mep-hop");
Expect("pengzhuang", "mep-clash");
Expect("管线 碰撞", "mep-clash");      // 多个词
Expect("daolu", "road-builder");
Expect("dl", "road-builder");          // 名称开头对上的排前
Expect("生成道路", "road-builder");    // 词序不同
Expect("修路", "road-builder");        // 近义词
Check("对不上的词没有结果", FuzzySearch.Rank(items, c => c.SearchDoc, "钢琴").Count == 0);
Check("空搜索返回全部且保持原顺序", FuzzySearch.Rank(items, c => c.SearchDoc, "  ").Select(c => c.Id).SequenceEqual(items.Select(c => c.Id)));

Console.WriteLine(fail == 0 ? "全部通过" : $"{fail} 项失败");
return fail == 0 ? 0 : 1;
