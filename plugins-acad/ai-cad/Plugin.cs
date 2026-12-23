// 天河落 · AI 翻译和问图（ai-cad）：用用户自己的 AI 账号。只有点了「发送」才会联网，写回图纸前先列清单。
using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using KaifaTools.AiKit;
using KaifaTools.Kit;

namespace Thl.Acad.AiCad
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "ai-cad"; protected override string Name => "AI 翻译和问图"; protected override string Note => "用你自己的账号，费用由服务商收。文字或截图会发给这家服务商，涉密图纸不要用。";
        // 和 Revit 版「AI 出图与文字」用同一份账号，只有本机当前用户能解开
        static readonly string Cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "data", "ai-kit.dat"); string _url = "", _key = "", _model = "", _image = "";
        bool Load() { try { if (!File.Exists(Cfg)) return false; var s = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Cfg), null, DataProtectionScope.CurrentUser)).Split('\n'); if (s.Length < 4 || s[1].Length == 0) return false; _url = s[0]; _key = s[1]; _model = s[2]; _image = s[3]; return true; } catch (Exception x) when (x is CryptographicException || x is IOException) { return false; } }
        string Host => new Uri(_url).Host;
        void Need() { if (Quiet) throw new ToolMsg("AI 功能要在窗口里确认后才发送，不能用命令行方式。"); if (!Load() && !Account()) throw new OperationCanceledException(); }

        bool Account()
        {
            Load(); using (var f = Ui.NewForm("AI 账号", 470, 236))
            {
                Ui.Label(f, "接口网址填到 /v1 为止，兼容 OpenAI 格式的都能用。模型名在服务商的文档里查。", 14, 12, 440).Height = 36; TextBox T(string l, int y, string v, bool pw = false) { Ui.Label(f, l, 14, y + 4); var t = new TextBox { Left = 110, Top = y, Width = 340, Text = v, UseSystemPasswordChar = pw }; f.Controls.Add(t); return t; }
                var u = T("接口网址", 54, _url); var k = T("密钥", 86, "", true); var m = T("模型", 118, _model); Ui.Label(f, _key.Length > 0 ? "密钥留空就沿用原来的。" : "密钥加密存在本机，只有你这个 Windows 用户能用。", 110, 148, 340, SystemColors.GrayText); var ok = Ui.Btn(f, "保存", 270, 194, 86); var no = Ui.Btn(f, "取消", 364, 194, 86); no.DialogResult = DialogResult.Cancel; f.CancelButton = no;
                ok.Click += (_, __) =>
                {
                    var key = k.Text.Trim().Length > 0 ? k.Text.Trim() : _key; if (u.Text.Trim() == "" || key == "" || m.Text.Trim() == "") { MessageBox.Show(f, "网址、密钥、模型都要填。", Title); return; } var url = AiMath.Base(u.Text); if (!Uri.TryCreate(url, UriKind.Absolute, out var x)) { MessageBox.Show(f, "网址写法不对。", Title); return; } if (x.Scheme != "https" && !x.IsLoopback) { if (x.HostNameType != UriHostNameType.IPv4) { MessageBox.Show(f, "公网接口要用 https，不然密钥会明文传出去。", Title); return; } }
                    _url = url; _key = key; _model = m.Text.Trim(); Directory.CreateDirectory(Path.GetDirectoryName(Cfg)); File.WriteAllBytes(Cfg, ProtectedData.Protect(Encoding.UTF8.GetBytes(string.Join("\n", _url, _key, _model, _image)), null, DataProtectionScope.CurrentUser)); f.DialogResult = DialogResult.OK; f.Close();
                }; return Ui.Show(f, Id + "-set") == DialogResult.OK;
            }
        }
        string Talk(string sys, string user, string img = "") { Cursor.Current = Cursors.WaitCursor; try { return AiMath.Answer(Web.PostJson(_url + "/chat/completions", AiMath.Chat(_model, sys, user, img), _key, 180)); } finally { Cursor.Current = Cursors.Default; } }
        void Confirm(string what) { if (MessageBox.Show($"{what}\n会发到 {Host}。要发送吗？", Title, MessageBoxButtons.OKCancel) != DialogResult.OK) throw new OperationCanceledException(); }

        // ---------------------------------------------------------------- 图上的文字
        sealed class Txt { public ObjectId Id; public int R = -1, C; public string Where, Old, New = ""; }
        List<Txt> Texts(int scope)
        {
            var l = new List<Txt>(); var ids = scope == 0 ? new HashSet<ObjectId>(Pick("选要处理的文字", "TEXT,MTEXT,INSERT,ACAD_TABLE,MULTILEADER,DIMENSION")) : null; using (var tr = Db.TransactionManager.StartOpenCloseTransaction())
            {
                void Add(ObjectId id, string wh, string s, int r = -1, int c = 0) { s = (s ?? "").Replace("\r\n", "\n").Trim(); if (s.Any(ch => char.IsLetter(ch))) l.Add(new Txt { Id = id, Where = wh, Old = s, R = r, C = c }); }
                foreach (var sp in ids != null ? new[] { Db.CurrentSpaceId } : ((BlockTable)tr.GetObject(Db.BlockTableId, OpenMode.ForRead)).Cast<ObjectId>().Where(b => ((BlockTableRecord)tr.GetObject(b, OpenMode.ForRead)).IsLayout).ToArray()) foreach (ObjectId id in (BlockTableRecord)tr.GetObject(sp, OpenMode.ForRead))
                {
                    if (ids != null && !ids.Contains(id) || !(tr.GetObject(id, OpenMode.ForRead) is Entity e) || e.HasFields) continue; if (e is AttributeDefinition) continue; if (e is DBText t) Add(id, "单行文字", t.TextString); else if (e is MText m) Add(id, "多行文字", m.Text); else if (e is MLeader q && q.ContentType == ContentType.MTextContent) Add(id, "引线", q.MText.Text); else if (e is Dimension d && d.DimensionText.Trim().Length > 0) Add(id, "尺寸文字", d.DimensionText);
                    else if (e is Table b) { for (int r = 0; r < b.Rows.Count; r++) for (int c = 0; c < b.Columns.Count; c++) { var g = b.Cells[r, c]; if (g.IsMerged == true) { var mr = g.GetMergeRange(); if (mr.TopRow != r || mr.LeftColumn != c) continue; } Add(id, $"表格 {r + 1} 行 {c + 1} 列", g.GetTextString(FormatOption.IgnoreMtextFormat), r, c); } }
                    else if (e is BlockReference k) foreach (ObjectId a in k.AttributeCollection) { var at = (AttributeReference)tr.GetObject(a, OpenMode.ForRead); if (!at.HasFields) Add(a, "属性 " + at.Tag, at.IsMTextAttribute ? at.MTextAttribute.Text : at.TextString); }
                }
            }
            if (l.Count == 0) throw new ToolMsg("没有找到文字。"); return l;
        }
        static void Write(Transaction tr, Txt x)
        {
            var e = tr.GetObject(x.Id, OpenMode.ForWrite); if (e is AttributeReference a) { if (a.IsMTextAttribute) { using (var m = a.MTextAttribute) { m.Contents = Draw.EscapeMText(x.New).Replace("\n", "\\P"); a.MTextAttribute = m; a.UpdateMTextAttribute(); } } else a.TextString = x.New.Replace("\n", " "); } else if (e is DBText t) t.TextString = x.New.Replace("\n", " "); else if (e is MText m) m.Contents = Draw.EscapeMText(x.New).Replace("\n", "\\P"); else if (e is MLeader q) { var c = (MText)q.MText.Clone(); c.Contents = Draw.EscapeMText(x.New).Replace("\n", "\\P"); q.MText = c; } else if (e is Dimension d) d.DimensionText = x.New; else if (e is Table b) b.Cells[x.R, x.C].TextString = Draw.EscapeMText(x.New).Replace("\n", "\\P");
        }
        string Apply(List<Txt> l, string head)
        {
            var rows = l.Where(x => x.New.Length > 0 && x.New != x.Old).Select(x => new PickRow { Cells = new[] { x.Where, x.Old, x.New }, Tag = x }).ToList(); if (rows.Count == 0) return "没有要改的。"; var p = new PickList { Title = Title, Head = head, Columns = new[] { ("位置", 120), ("原来", 320), ("改成", 340) }, Rows = rows, Buttons = { ("写回图纸", true) } }; using (var f = p.Create()) if (Ui.Show(f, Id + "-list") != DialogResult.OK) return "没有写回。"; int n = 0, lk = 0, bad = 0;
            Tx((tr, sp) => { foreach (var r in p.Picked) { var x = (Txt)r.Tag; try { if (Locked(tr, (Entity)tr.GetObject(x.Id, OpenMode.ForRead))) { lk++; continue; } Write(tr, x); n++; } catch (Autodesk.AutoCAD.Runtime.Exception e) { Set.Log("写回 " + e.Message); bad++; } } return ""; }); return $"写回了 {n} 处。" + (lk > 0 ? $"锁定图层上的 {lk} 处没动。" : "") + (bad > 0 ? $"{bad} 处写不进去。" : "");
        }
        /// <summary>同样的文字只问一次，60 条一批。</summary>
        void Batch(List<Txt> l, string sys, Func<Txt, string, string> make) { var uq = l.Select(x => x.Old).Distinct().ToList(); var d = new Dictionary<string, string>(); for (int i = 0; i < uq.Count; i += 60) { var part = uq.Skip(i).Take(60).ToList(); foreach (var x in AiMath.Numbered(Talk(sys, AiMath.Number(part, i + 1)))) if (x.Key > i && x.Key <= i + part.Count) d[uq[x.Key - 1]] = x.Value.Replace(" ⏎ ", "\n").Replace("⏎", "\n"); } foreach (var x in l) if (d.TryGetValue(x.Old, out var s)) x.New = make(x, s); }

        string Facts()
        {
            var b = new StringBuilder(); using (var tr = Db.TransactionManager.StartOpenCloseTransaction())
            {
                var lay = new Dictionary<string, int>(); var blk = new Dictionary<string, int>(); var ty = new Dictionary<string, int>(); var tx = new List<string>(); void Inc(Dictionary<string, int> d, string k) { d.TryGetValue(k, out int n); d[k] = n + 1; } foreach (ObjectId id in (BlockTableRecord)tr.GetObject(Db.CurrentSpaceId, OpenMode.ForRead)) { if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue; Inc(lay, e.Layer); Inc(ty, e.GetRXClass().DxfName ?? ""); if (e is BlockReference r) Inc(blk, ((BlockTableRecord)tr.GetObject(r.IsDynamicBlock ? r.DynamicBlockTableRecord : r.BlockTableRecord, OpenMode.ForRead)).Name); else if (tx.Count < 400) { var s = Draw.TextOf(e); if (!string.IsNullOrWhiteSpace(s)) tx.Add(s.Replace("\n", " ").Trim()); } }
                string J(Dictionary<string, int> d, int n) => string.Join("、", d.OrderByDescending(x => x.Value).Take(n).Select(x => $"{x.Key}×{x.Value}")); b.AppendLine("对象种类：" + J(ty, 20)).AppendLine("图层（对象数）：" + J(lay, 60)).AppendLine("图块（个数）：" + J(blk, 60)).AppendLine("图上的文字（部分）：" + string.Join("；", tx.Distinct().Take(250)));
            }
            return b.ToString();
        }
        string Shot() { using (var b = Autodesk.AutoCAD.ApplicationServices.DocumentExtension.CapturePreviewImage(Doc, 1400, 900)) using (var m = new MemoryStream()) { b.Save(m, System.Drawing.Imaging.ImageFormat.Png); return Convert.ToBase64String(m.ToArray()); } }
        string Reply(string s, double h) { Set.Log("回答 " + s.Length + " 字"); if (MessageBox.Show(s.Length > 2500 ? s.Substring(0, 2500) + "…" : s, Title + "（要把它写到图上吗？）", MessageBoxButtons.YesNo) != DialogResult.Yes) return ""; var p = At("点文字左上角"); return Tx((tr, sp) => { var m = new MText { Contents = Draw.EscapeMText(s.Replace("**", "").Replace("\r", "")).Replace("\n", "\\P"), TextHeight = h, Location = p, Width = h * 60 }; m.SetDatabaseDefaults(Db); m.TextHeight = h; m.LayerId = Draw.Layer(Db, tr, "THL-说明", 7); sp.AppendEntity(m); tr.AddNewlyCreatedDBObject(m, true); return "写到图上了。"; }); }

        protected override void Define()
        {
            var sc = new[] { "在图上选", "整张图（模型和布局）" };
            Add("tr", "翻译图上的文字", "文字、属性、表格、引线都能译。同样的字只译一次，译完先列出来核对，勾上的才写回。", v => { Need(); var l = Texts(v.I("r")); Confirm($"{l.Count} 处、{l.Select(x => x.Old).Distinct().Count()} 种文字"); Batch(l, $"你是建筑工程图纸翻译。把每行译成{v.S("l")}，用工程图纸的惯用简短说法。每行格式是「编号|文字」，原样保留编号、尺寸、型号、轴号、%% 开头的符号和「⏎」，按同样格式逐行返回，不要解释。" + (v.Lines("g").Length > 0 ? "术语按这个表：" + string.Join("；", v.Lines("g")) : ""), (x, s) => v.I("k") == 1 ? s : x.Old + (x.Where == "单行文字" || x.Where == "尺寸文字" || x.Where.StartsWith("属性") ? " " : "\n") + s); return Apply(l, "机器翻译要人核对，勾上的才写回。"); }).Choice("r", "范围", sc).Text("l", "译成", "英文", "中文、日文、俄文、越南文…都可以").Choice("k", "怎么写回", new[] { "原文后面加译文", "换成译文" }).Memo("g", "术语表：原文=译文", "剪力墙=shear wall\n后浇带=post-cast strip\n集水坑=sump pit", 6);
            Add("check", "校对文字", "找错别字、漏字、前后写法不一样、单位写错的地方，列出来核对后再改。", v => { Need(); var l = Texts(v.I("r")); Confirm($"{l.Count} 处文字"); Batch(l, "你是工程图纸校对。每行格式是「编号|文字」。只改明显的错别字、漏字、标点和单位写法错误，专业内容、数字、编号一律不动。只返回需要改的行，格式「编号|改后的文字」，没有问题的行不要返回。" + (v.S("x").Trim().Length > 0 ? "另外注意：" + v.S("x") : ""), (x, s) => s); return Apply(l, "AI 可能看错，请逐条核对。"); }).Choice("r", "范围", sc).Text("x", "另外注意什么", "", "比如 统一写成「剪力墙」");
            Add("ask", "问这张图", "把当前屏幕截图，或图层、图块、文字的统计发过去提问。只回答，不改图。", v => { Need(); bool pic = v.I("w") == 0; Confirm(pic ? "当前屏幕的截图和你的问题" : "图层、图块、文字的统计和你的问题"); return Reply(Talk("你是有经验的工程师，回答关于一张 CAD 图纸的问题。用中文，简短直接。看不清或拿不准就明说，不要编。", (pic ? "" : Facts() + "\n\n") + "问题：" + v.S("q"), pic ? Shot() : ""), v.N("h")); }).Choice("w", "发什么", new[] { "当前屏幕截图（模型要能看图）", "图层、图块、文字统计" }).Memo("q", "问题", "这张图上有哪些地方标注不完整，或者前后对不上？", 5).Num("h", "写到图上的字高", 350, 0.001);
            Add("note", "写说明", "说说要写什么，写成施工说明、设计说明、会议纪要，放到图上。", v => { Need(); Confirm(v.B("f") ? "你写的要求，加上图层、图块、文字的统计" : "你写的要求"); return Reply(Talk($"你给施工图写「{v.S("t")}」。用中文，分条编号，句子短，用工程惯用说法。没有给出的数据用【待填】标出来，不要编造数值和规范条文。", (v.B("f") ? "图纸概况：\n" + Facts() + "\n\n" : "") + "要求：" + v.S("q")), v.N("h")); }).Text("t", "写什么", "施工说明").Memo("q", "要求", "给水管用 PPR，热熔连接；埋地管用钢塑复合管；试压 1.0 MPa。", 6).Bool("f", "参考这张图的内容", false).Num("h", "字高", 350, 0.001);
            Add("set", "设置 AI 账号", "填服务商的接口网址、密钥、模型名。和 Revit 版「AI 出图与文字」共用。", v => { if (Quiet) throw new ToolMsg("要在窗口里设置。"); return Account() ? "存好了。" : ""; });
        }
    }
}
