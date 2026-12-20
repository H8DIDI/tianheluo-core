namespace THL.Host;

/// <summary>
/// 插件中心的模糊搜索：拼音全拼 / 首字母 / 同音错字 / 近义词 / 一句话描述都能搜到，按相关程度排序。
/// 官网商店用的是同一套规则（tianheluo-web 的 search.js），改这里记得同步改那边。
/// 能搜到的写法（以「图纸批量导出」为例）：图纸导出、daochu、dc、tzdc、tuzhi导出、输出图纸、批量导出图纸。
/// 多个词用空格隔开，要求每个词都对上；一个都对不全时退一步，对上任意一个就列出来。
/// 拼音表 PinyinData.cs 由 tools/gen_pinyin.py 生成。只用 .NET Framework 4.7.2 也有的写法（Revit 2018~2024 宿主共用这个文件）。
/// </summary>
public static class FuzzySearch
{
    // 近义词：同组里任意一个词都能代替另一个去搜（都用小写）。与 search.js 的 SYN 保持一致。
    static readonly string[][] Syn =
    {
        new[] { "导出", "输出", "导成", "export", "另存" },
        new[] { "图纸", "出图", "图框", "sheet" },
        new[] { "标注", "尺寸", "标尺寸", "dim" },
        new[] { "标记", "标签", "tag" },
        new[] { "管线", "管道", "水管", "管子", "pipe", "mep" },
        new[] { "风管", "风道", "通风" },
        new[] { "排管", "电缆排管", "管排" },
        new[] { "井", "检查井", "工井", "人孔", "窨井", "well" },
        new[] { "构件", "图元", "元素", "对象", "element" },
        new[] { "族", "family", "族文件" },
        new[] { "参数", "属性", "字段", "param" },
        new[] { "视图", "view", "平面图" },
        new[] { "删除", "清理", "清除", "去掉", "删掉" },
        new[] { "重复", "重叠", "多余", "duplicate" },
        new[] { "批量", "一键", "全部", "批处理" },
        new[] { "编号", "序号", "号码", "编码" },
        new[] { "碰撞", "冲突", "打架", "clash" },
        new[] { "钢筋", "配筋", "rebar" },
        new[] { "算量", "提量", "工程量", "统计", "汇总", "数量" },
        new[] { "excel", "表格", "xlsx", "明细表" },
        new[] { "改名", "重命名", "命名", "rename" },
        new[] { "对齐", "排齐", "align" },
        new[] { "避让", "绕行", "翻弯", "绕开" },
        new[] { "打断", "拆分", "断开", "切断", "分割" },
        new[] { "过滤器", "filter", "筛选" },
        new[] { "检查", "体检", "质检", "校核", "审查", "check" },
        new[] { "显示", "可见", "看见" },
        new[] { "隐藏", "不显示" },
        new[] { "标高", "高程", "level", "楼层" },
        new[] { "链接", "link", "联结" },
        new[] { "cad", "dwg", "底图" },
        new[] { "地形", "测量", "地面", "topo" },
        new[] { "支墩", "支吊架", "支架", "吊架" },
        new[] { "房间", "room", "空间" },
        new[] { "截图", "截屏", "图片" },
        new[] { "二维码", "扫码", "qr" },
        new[] { "摸鱼", "休息", "放松" },
        new[] { "道路", "马路", "修路", "画路", "路网", "road" },
        new[] { "生成", "创建", "新建", "自动建" },
    };

    // 口头词：「帮我把…」「改个…」这类字不参与「一句话描述」的比对
    const string Filler = "的了个一下把将帮我要想请给怎么如何能可以吗呢啊吧所有这那些";

    static Dictionary<char, List<string>>? _py;
    static Dictionary<char, List<string>> Py
    {
        get
        {
            if (_py != null) return _py;
            var d = new Dictionary<char, List<string>>();
            var raw = PinyinData.Raw;
            int i = 0;
            while (i < raw.Length)
            {
                int s = i;
                while (i < raw.Length && raw[i] >= 'a' && raw[i] <= 'z') i++;
                var syl = raw.Substring(s, i - s);
                while (i < raw.Length && !(raw[i] >= 'a' && raw[i] <= 'z'))
                {
                    if (!d.TryGetValue(raw[i], out var l)) d[raw[i]] = l = new List<string>();
                    l.Add(syl);
                    i++;
                }
            }
            return _py = d;
        }
    }

    static bool IsHan(char c) => c >= '\u3400' && c <= '\u9fff';
    static bool IsLatin(string s) { if (s.Length == 0) return false; foreach (var c in s) if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) return false; return true; }
    static bool Has(string s, string v) => s.IndexOf(v, StringComparison.Ordinal) >= 0;

    internal sealed class Field
    {
        public string T = ""; public List<string>?[] R = Array.Empty<List<string>?>(); public double W;
    }

    /// <summary>一个插件预处理好的搜索字段。用 <see cref="Prepare"/> 或 <see cref="ForPlugin"/> 建。</summary>
    public sealed class Doc
    {
        internal readonly List<Field> Fields = new();
        internal string All = "";
    }

    /// <summary>fields：(文字, 权重)。名称 10、别名 9、id 6、用途 6/4、分类 4、简介 3、说明 1.5。</summary>
    public static Doc Prepare(IEnumerable<(string? text, double weight)> fields)
    {
        var doc = new Doc();
        var py = Py;
        foreach (var (text, w) in fields)
        {
            if (string.IsNullOrEmpty(text)) continue;
            var t = text!.ToLowerInvariant();
            var r = new List<string>?[t.Length];
            for (int i = 0; i < t.Length; i++) r[i] = py.TryGetValue(t[i], out var l) ? l : null;
            doc.Fields.Add(new Field { T = t, R = r, W = w });
        }
        doc.All = string.Join(" ", doc.Fields.Select(f => f.T));
        return doc;
    }

    /// <summary>按插件清单的字段建索引（与 search.js 的 pluginFields 一致）。</summary>
    public static Doc ForPlugin(string? name, IEnumerable<string>? aliases, string? id, Pitch? pitch,
        string? category, string? summary, string? description, IEnumerable<string>? features = null) => Prepare(new (string?, double)[]
    {
        (name, 10),
        (aliases == null ? "" : string.Join(" ", aliases), 9),
        (id, 6),
        (pitch == null ? "" : pitch.Verb + " " + pitch.Obj, 6),
        (pitch?.Result, 4),
        (category, 4),
        (summary, 3),
        (description, 1.5),
        (features == null ? "" : string.Join(" ", features), 1.5),
    });

    // 拼音串 s 能不能对上这段文字。mode 0 严格（全拼，最后一个字可只打一半）；1 宽松（加首字母、zh/ch/sh）；2 跳字（宽松 + 中间可跳过字）
    static int PyMatch(Field f, string s, int mode)
    {
        int n = f.T.Length, m = s.Length;
        bool loose = mode > 0, gap = mode > 1;
        var bad = new HashSet<int>();
        bool Go(int ci, int si)
        {
            if (si == m) return true;
            if (ci == n) return false;
            int key = ci * (m + 1) + si;
            if (bad.Contains(key)) return false;
            var rs = f.R[ci];
            bool ok = false;
            if (rs == null) ok = f.T[ci] == s[si] && Go(ci + 1, si + 1);
            else foreach (var r in rs)
            {
                if (si + r.Length <= m && string.CompareOrdinal(s, si, r, 0, r.Length) == 0 && Go(ci + 1, si + r.Length)) { ok = true; break; }
                if (r.StartsWith(s.Substring(si), StringComparison.Ordinal)) { ok = true; break; }   // 最后一个字只打了一半
                if (!loose) continue;
                if (r[0] == s[si] && Go(ci + 1, si + 1)) { ok = true; break; }                        // 首字母
                if (r.Length > 2 && (r.StartsWith("zh", StringComparison.Ordinal) || r.StartsWith("ch", StringComparison.Ordinal) || r.StartsWith("sh", StringComparison.Ordinal))
                    && si + 2 <= m && string.CompareOrdinal(s, si, r, 0, 2) == 0 && Go(ci + 1, si + 2)) { ok = true; break; }
            }
            if (!ok && gap && si > 0) ok = Go(ci + 1, si);                                             // 跳过这个字
            if (!ok) bad.Add(key);
            return ok;
        }
        for (int i = 0; i < n; i++) if ((f.R[i] != null || f.T[i] == s[0]) && Go(i, 0)) return i;
        return -1;
    }

    // 含汉字的词 → 拼音串（多音字各种读法，最多 8 种）；有表里没有的字就返回空
    static List<string> ToPinyin(string term)
    {
        var outs = new List<string> { "" };
        foreach (var ch in term)
        {
            List<string>? rs;
            if (IsHan(ch)) { if (!Py.TryGetValue(ch, out rs)) return new List<string>(); }
            else rs = new List<string> { ch.ToString() };
            var next = new List<string>();
            foreach (var o in outs) foreach (var r in rs!) if (next.Count < 8) next.Add(o + r);
            outs = next;
        }
        return outs;
    }

    // 近义词替换：词里含某组的一个词，就换成同组其它词（每次只换一处）
    static List<string> Synonyms(string term)
    {
        var res = new List<string>();
        foreach (var g in Syn) foreach (var a in g)
        {
            int i = term.IndexOf(a, StringComparison.Ordinal);
            if (i < 0) continue;
            foreach (var b in g)
            {
                if (b == a) continue;
                var t = term.Substring(0, i) + b + term.Substring(i + a.Length);
                if (t != term && !res.Contains(t)) res.Add(t);
            }
        }
        return res;
    }

    sealed class Term { public string T = ""; public bool Han; public List<string> Syn = new(); public List<string> Py = new(); }

    static List<Term> Parse(string query)
    {
        var parts = (query ?? "").ToLowerInvariant().Split(new[] { ' ', '\t', ',', '，', '、', ';', '；', '　' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Select(t =>
        {
            bool han = t.Any(IsHan);
            return new Term
            {
                T = t, Han = han, Syn = Synonyms(t),
                Py = han ? ToPinyin(t) : IsLatin(t) && t.Length >= 2 ? new List<string> { t } : new List<string>(),
            };
        }).ToList();
    }

    // 一个词对一个字段的吻合度 0~1.1
    static double TermField(Term q, Field f)
    {
        if (f.T.Length == 0) return 0;
        int i = f.T.IndexOf(q.T, StringComparison.Ordinal);
        if (i >= 0) return i == 0 ? 1.1 : 1;
        foreach (var s in q.Syn) if (Has(f.T, s)) return 0.85;
        if (q.Py.Count == 0) return 0;
        double k = q.Han ? 0.8 : 1;   // 中文词靠拼音对上的（同音错字）比直接打拼音的分低一点
        // 从字段开头就对上的（名称以它开头）多给一点，同分时排前
        int at;
        foreach (var s in q.Py) if ((at = PyMatch(f, s, 0)) >= 0) return (at == 0 ? 0.8 : 0.75) * k;
        if (f.W >= 4) foreach (var s in q.Py) if ((at = PyMatch(f, s, 1)) >= 0) return (at == 0 ? 0.75 : 0.7) * k;
        if (f.W >= 9) foreach (var s in q.Py) if ((at = PyMatch(f, s, 2)) >= 0) return (at == 0 ? 0.55 : 0.5) * k;
        return 0;
    }

    // 一句话没完全对上时，按两字词对上的比例给分：「批量导出图纸」→ 批量/量导/导出/出图/图纸
    static double Bigram(Term q, string all)
    {
        if (q.T.Length < 3 || !q.Han) return 0;
        int hit = 0, n = 0;
        for (int i = 0; i + 1 < q.T.Length; i++)
        {
            n++;
            var bg = q.T.Substring(i, 2);
            if (Has(all, bg) || Synonyms(bg).Any(s => Has(all, s))) hit++;
        }
        double r = (double)hit / n;
        return r >= 0.5 ? r * 0.5 : 0;
    }

    // 用一句话描述要干什么（「改个族名字」）：去掉口头词后，有多少个字出现在名称/用途里
    static double CharCover(Term q, Doc d)
    {
        if (!q.Han) return 0;
        var cs = q.T.Where(c => IsHan(c) && Filler.IndexOf(c) < 0).Distinct().ToList();
        if (cs.Count < 2) return 0;
        double best = 0;
        foreach (var f in d.Fields)
        {
            if (f.W < 6) continue;
            int hit = cs.Count(c => f.T.IndexOf(c) >= 0);
            double r = (double)hit / cs.Count;   // 字全在（只是顺序不同，如「生成道路」→ 道路生成）给高分
            if (hit >= 2 && r >= 0.6) best = Math.Max(best, hit == cs.Count ? 0.6 * f.W : r * 0.4 * f.W);
        }
        return best;
    }

    static double ScoreOf(Doc d, List<Term> qs, bool need)
    {
        double sum = 0; int got = 0;
        foreach (var q in qs)
        {
            double best = 0;
            foreach (var f in d.Fields) { var v = TermField(q, f) * f.W; if (v > best) best = v; }
            best = Math.Max(best, CharCover(q, d));
            if (best == 0) best = Bigram(q, d.All) * 4;
            if (best > 0) got++; else if (need) return 0;
            sum += best;
        }
        return got > 0 ? sum * got / qs.Count : 0;
    }

    /// <summary>相关程度（0 = 没对上）。query 为空返回 1。</summary>
    public static double Score(Doc d, string query)
    {
        var qs = Parse(query);
        return qs.Count == 0 ? 1 : ScoreOf(d, qs, true);
    }

    /// <summary>打分排序：query 为空时原样返回；否则只留对上的，分高的在前（同分保持原顺序）。</summary>
    public static List<T> Rank<T>(IEnumerable<T> items, Func<T, Doc> doc, string query)
    {
        var list = items.ToList();
        var qs = Parse(query);
        if (qs.Count == 0) return list;
        var docs = list.Select(doc).ToList();
        List<T> Run(bool need) => list.Select((x, i) => (x, i, s: ScoreOf(docs[i], qs, need)))
            .Where(r => r.s > 0).OrderByDescending(r => r.s).ThenBy(r => r.i).Select(r => r.x).ToList();
        var res = Run(true);
        if (res.Count == 0 && qs.Count > 1) res = Run(false);
        return res;
    }
}
