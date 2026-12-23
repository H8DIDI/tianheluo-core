using System.Globalization;
using KaifaTools.Kit;

namespace KaifaTools.Sim4D;

/// <summary>进度表读取和某一天的状态。</summary>
internal static class SimMath
{
    internal sealed class Task { public string Name = "", Level = "", Cat = "", Key = ""; public DateTime A, B; public int N; }
    private static readonly string[] Fmt = { "yyyy-M-d", "yyyy/M/d", "yyyy.M.d", "yyyyMMdd", "yyyy年M月d日", "M/d/yyyy", "yyyy-M-d H:mm", "yyyy/M/d H:mm", "yyyy-M-d H:mm:ss", "yyyy/M/d H:mm:ss" };
    public static DateTime? Date(string s) => DateTime.TryParseExact(s.Trim(), Fmt, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d.Date : (DateTime?)null;

    /// <summary>表头认列：任务名称、开始、完成（或工期 天）、楼层、类别、关键字。</summary>
    public static List<Task> Read(List<string[]> rows, List<string> bad)
    {
        int head = rows.FindIndex(r => r.Any(x => x.Contains("开始") || x.IndexOf("start", StringComparison.OrdinalIgnoreCase) >= 0)); if (head < 0) throw new KitException("表里没有「开始」这一列。第一行要写表头：任务,开始,完成,楼层,类别,关键字"); int Col(params string[] k) => Array.FindIndex(rows[head], x => k.Any(y => x.IndexOf(y, StringComparison.OrdinalIgnoreCase) >= 0)); int cn = Col("任务", "名称", "name"), ca = Col("开始", "start"), cb = Col("完成", "结束", "finish", "end"), cd = Col("工期", "duration"), cl = Col("楼层", "标高", "level"), cc = Col("类别", "专业", "category"), ck = Col("关键字", "类型", "编码", "key"); if (cb < 0 && cd < 0) throw new KitException("表里没有「完成」或「工期」这一列。");
        string G(string[] r, int i) => i >= 0 && i < r.Length ? r[i].Trim() : ""; var l = new List<Task>(); for (int i = head + 1; i < rows.Count; i++) { var r = rows[i]; if (r.All(x => x.Trim().Length == 0)) continue; var a = Date(G(r, ca)); var b = cb >= 0 ? Date(G(r, cb)) : null; if (a != null && b is null && Csv.Num(new string(G(r, cd).TakeWhile(ch => char.IsDigit(ch) || ch == '.').ToArray()), out double n)) b = a.Value.AddDays(Math.Max(0, Math.Ceiling(n) - 1)); if (a is null || b is null || b < a) { bad.Add($"第 {i + 1} 行日期看不懂"); continue; } l.Add(new Task { Name = G(r, cn), A = a.Value, B = b.Value, Level = G(r, cl), Cat = G(r, cc), Key = G(r, ck) }); }
        return l;
    }
    /// <summary>0 没开始，1 正在做，2 做完了。</summary>
    public static int State(DateTime a, DateTime b, DateTime day) => day < a ? 0 : day > b ? 2 : 1;
    public static List<DateTime> Days(IList<Task> t, int step) { var r = new List<DateTime>(); DateTime a = t.Min(x => x.A), b = t.Max(x => x.B); for (var d = a; d <= b; d = d.AddDays(step)) r.Add(d); r.Add(b.AddDays(1)); return r; }
    public static string Html(IList<(string File, DateTime Day, string Text)> f, string title)
    {
        string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace("\"", "&quot;"); string J(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("<", "\\u003c").Replace("\n", "\\n") + "\"";
        return "<!doctype html><meta charset=utf-8><title>" + E(title) + "</title><style>body{margin:0;font:15px/1.5 system-ui,'Microsoft YaHei',sans-serif;background:#f4f5f7;color:#1f2933}main{max-width:1200px;margin:auto;padding:16px}img{width:100%;background:#fff;border:1px solid #d5dae0}.b{display:flex;gap:12px;align-items:center;margin:10px 0}input{flex:1}button{padding:6px 18px}#t{white-space:pre-line}</style><main><h2>" + E(title) + "</h2><img id=i alt=\"\"><div class=b><button id=p>播放</button><input id=r type=range min=0 value=0 aria-label=\"日期\"><b id=d></b></div><div id=t></div></main><script>const F=[" + string.Join(",", f.Select(x => $"[{J(x.File)},{J(x.Day.ToString("yyyy-MM-dd"))},{J(x.Text)}]")) + "];const $=i=>document.getElementById(i);let k=0,h=0;$('r').max=F.length-1;function s(n){k=n;$('i').src=F[k][0];$('d').textContent=F[k][1];$('t').textContent=F[k][2];$('r').value=k}$('r').addEventListener('input',e=>s(+e.target.value));$('p').addEventListener('click',()=>{if(h){clearInterval(h);h=0;$('p').textContent='播放'}else{if(k>=F.length-1)s(0);$('p').textContent='暂停';h=setInterval(()=>{if(k>=F.length-1){clearInterval(h);h=0;$('p').textContent='播放'}else s(k+1)},600)}});F.forEach(x=>{new Image().src=x[0]});s(0)</script>";
    }
}
