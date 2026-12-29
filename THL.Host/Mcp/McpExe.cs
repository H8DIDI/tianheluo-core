using System;
using System.IO;

namespace THL.Host.Mcp
{
    /// <summary>
    /// AI 端口的 MCP 程序（thl-mcp.exe）。AI 软件里配置的是数据目录下的副本：
    /// 它运行时会占着文件，如果直接指向宿主目录，宿主更新就替换不了。
    /// </summary>
    internal static class McpExe
    {
        static string Source => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(McpExe).Assembly.Location) ?? "", "mcp-server", "thl-mcp.exe");
        static string Folder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "bridge");
        static string Target => System.IO.Path.Combine(Folder, "thl-mcp.exe");

        /// <summary>给配置用的路径；没装到就返回 null（退回 Python 版）。</summary>
        internal static string Path() => File.Exists(Target) ? Target : null;

        /// <summary>宿主启动时把副本更新到当前版本；旧宿主（另一个 Revit 年份）不覆盖新的。出错不影响启动。</summary>
        internal static void Refresh()
        {
            try
            {
                if (!File.Exists(Source)) return;
                var mine = typeof(McpExe).Assembly.GetName().Version;
                var stamp = System.IO.Path.Combine(Folder, "version.txt");
                if (File.Exists(Target) && File.Exists(stamp) && Version.TryParse(File.ReadAllText(stamp).Trim(), out var have))
                {
                    if (have > mine) return;
                    if (have == mine && new FileInfo(Target).Length == new FileInfo(Source).Length) return;
                }
                Directory.CreateDirectory(Folder);
                if (File.Exists(Target))
                {
                    // 正在运行的 exe 不能覆盖，但可以改名让位
                    var old = Target + ".old";
                    try { File.Delete(old); } catch { old = Target + "." + DateTime.Now.Ticks + ".old"; }
                    File.Move(Target, old);
                }
                File.Copy(Source, Target);
                File.WriteAllText(stamp, mine.ToString());
            }
            catch { }
        }
    }
}
