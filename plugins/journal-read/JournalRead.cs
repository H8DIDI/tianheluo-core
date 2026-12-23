using System.IO;
using System.Text;
using KaifaTools.JournalRead;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>看懂 Revit 日志：哪次崩了、崩之前在干什么、哪个插件报错、哪里卡住。</summary>
public class JournalReadCommand : KitCommand
{
    protected override string Title => "日志诊断";

    internal override void Run(Ctx c)
    {
        string cur = c.App.Application.RecordingJournalFilename, dir = Path.GetDirectoryName(cur) ?? ""; int m = Menu.Show(Title, "日志在 " + dir + "\n只在本机读，不上传。", "看最近 30 次的概况（找出哪次没有正常退出）", "看这次的日志", "选一个日志文件看", "打开日志文件夹"); if (m < 0) return; if (m == 3) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); return; } if (m == 1) { One(c, cur, true); return; } if (m == 2) { One(c, c.OpenFile("Revit 日志|journal*.txt;*.txt", "选日志"), false); return; }
        var fs = new DirectoryInfo(dir).GetFiles("journal.*.txt").Where(f => !f.Name.Contains("worker")).OrderByDescending(f => f.LastWriteTime).Take(30).ToList(); var rs = fs.Select(f => { try { return (F: f, R: JournalMath.Read(Lines(f.FullName))); } catch (IOException) { return (F: f, R: new JournalMath.Report()); } }).ToList(); string State(FileInfo f, JournalMath.Report r) => string.Equals(f.FullName, cur, StringComparison.OrdinalIgnoreCase) ? "正在用" : r.Events.Any(e => e.Kind == "崩溃") ? "崩溃" : r.Closed ? "正常" : "没有正常退出"; Sheet.View(Title, "「没有正常退出」可能是崩溃、断电或在任务管理器里结束。双击看详细。", new[] { "开始", "用了多久", "结束情况", "最后一个命令", "插件报错", "停顿超过 20 秒", "文件" }, rs.Select(x => new object[] { x.R.Start?.ToString("yyyy-MM-dd HH:mm") ?? x.F.LastWriteTime.ToString("yyyy-MM-dd HH:mm"), x.R.Start is { } a && x.R.End is { } b ? $"{(b - a).TotalHours:0.0} 小时" : "", State(x.F, x.R), x.R.LastCommand, x.R.Events.Count(e => e.Kind == "插件报错"), x.R.Gaps.Count, x.F.Name }).ToList(), i => One(c, rs[i].F.FullName, false));
    }
    private void One(Ctx c, string f, bool live)
    {
        var r = JournalMath.Read(Lines(f)); var rows = r.Events.Select(e => new object[] { e.T?.ToString("HH:mm:ss") ?? "", e.Kind, e.Text }).Concat(r.Gaps.Select(g => new object[] { g.T?.ToString("HH:mm:ss") ?? "", "停顿", $"{g.Sec:0} 秒没有动静，之前的命令是「{g.After}」（可能是在算，也可能是人离开了）" })).OrderBy(x => (string)x[0], StringComparer.Ordinal).ToList(); string top = string.Join("、", r.Commands.OrderByDescending(k => k.Value).Take(8).Select(k => $"{k.Key} {k.Value} 次")); Sheet.View(Title, $"{Path.GetFileName(f)}   {r.Start:yyyy-MM-dd HH:mm} 到 {r.End:HH:mm}   {(live ? "正在用" : r.Closed ? "正常退出" : "没有正常退出，最后一个命令：" + r.LastCommand)}\n用得最多：{top}", new[] { "时间", "种类", "内容" }, rows);
    }
    /// <summary>当前日志正被 Revit 写着，要用共享方式打开。</summary>
    private static IEnumerable<string> Lines(string f) { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var r = new StreamReader(s, Encoding.Default, true); while (r.ReadLine() is { } l) yield return l; }
}
