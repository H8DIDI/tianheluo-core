# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "脚本\n小工作台"
__author__ = "tianheluo"
__doc__ = ("写几行 Python 直接操作模型：存脚本、运行、看输出，还能对一批文件挨个运行。\n"
           "自带几段常用例子。出错会整段撤回并指出第几行。只运行你自己写的或信得过的脚本。")
import os
import sys
import codecs
import traceback

# ============================================================
# 纯逻辑（不碰 Revit，可离线测试）
# ============================================================
SAMPLES = [
    ("例 1 统计当前视图每类构件", "count = {}\nfor e in elems(view):\n    count[e.Category.Name] = count.get(e.Category.Name, 0) + 1\nfor k in sorted(count, key=lambda x: -count[x]):\n    print(k, count[k])\n"),
    ("例 2 给选中构件的注释编号", "for i, e in enumerate(selection):\n    set_param(e, '注释', 'A-%03d' % (i + 1))\nprint('写好', len(selection), '个')\n"),
    ("例 3 找没有放到图纸上的视图", "placed = set(eid(v.ViewId) for v in FilteredElementCollector(doc).OfClass(Viewport))\nfor v in FilteredElementCollector(doc).OfClass(View):\n    if not v.IsTemplate and v.CanBePrinted and not isinstance(v, ViewSheet) and eid(v.Id) not in placed:\n        print(v.ViewType, v.Name)\n"),
    ("例 4 选中长度大于 3 米的墙", "res = [w for w in FilteredElementCollector(doc, view.Id).OfClass(Wall) if mm(get_param(w, 'CURVE_ELEM_LENGTH')) > 3000]\nselect(res)\nprint(len(res), '面')\n"),
]
HELP = ("可以直接用：doc 当前文档，uidoc，app，uiapp，view 当前视图，selection 选中的构件，DB 和它下面所有名字（Wall、FilteredElementCollector…）\n"
        "elems(视图或空) 所有模型构件    get_param(构件, 参数名)    set_param(构件, 参数名, 值)    select([构件])    mm(英尺) 换成毫米    ft(毫米)    eid(编号) 取整数")


def norm(code):
    """统一换行和制表符；去掉文件开头的编码声明，字符串执行时它会报错。"""
    code = code.replace('\r\n', '\n').replace('\r', '\n').replace('\t', '    ').lstrip('\ufeff')
    lines = code.split('\n')
    for i in range(min(2, len(lines))):
        if lines[i].startswith('#') and 'coding' in lines[i]:
            lines[i] = '#'
    return '\n'.join(lines) + '\n'


def writes(code):
    """看着像会改模型的，用来提醒（不保证全）。"""
    keys = ('.Delete(', '.Set(', 'set_param(', '.Create', 'NewFamilyInstance', '.Move', '.Copy', 'Rotate', '.Name =', '.Name=')
    return [k.strip('.( =') for k in keys if k in code]


def where(tb_list, name='<script>'):
    """从堆栈里找出脚本自己的最后一行号，找不到返回 0。"""
    n = 0
    for fr in tb_list:
        if fr[0] == name:
            n = fr[1]
    return n


def safe_name(s):
    return ''.join('_' if c in '\\/:*?"<>|' or ord(c) < 32 else c for c in s).strip().strip('.')[:60]


class Out(object):
    """代替 print 的输出，太长就截断，免得窗口卡死。"""
    def __init__(self, cap=200000):
        self.b, self.n, self.cap = [], 0, cap

    def write(self, s):
        if self.n < self.cap:
            if not isinstance(s, type('')):
                try:
                    s = s.decode('utf-8')
                except Exception:
                    s = str(s)
            self.b.append(s)
            self.n += len(s)
            if self.n >= self.cap:
                self.b.append('\n…… 输出太长，后面的不显示了')

    def flush(self):
        pass

    def text(self):
        return ''.join(self.b)


def run_code(code, env, out):
    """执行一段脚本。成功返回 (True, '')，失败返回 (False, 说明)。"""
    old = sys.stdout
    sys.stdout = out
    try:
        c = compile('from __future__ import print_function, unicode_literals\n' + norm(code), '<script>', 'exec')
        exec(c, env)
        return True, ''
    except SyntaxError as ex:
        return False, '第 %d 行写法不对：%s' % (max(1, (ex.lineno or 1) - 1), ex.msg)
    except Exception as ex:
        n = where(traceback.extract_tb(sys.exc_info()[2]))
        msg = ('%s' % ex).split('\n')[0]
        return False, ('第 %d 行出错：' % (n - 1) if n > 1 else '出错：') + type(ex).__name__ + ' ' + msg
    finally:
        sys.stdout = old


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System
import System.Windows.Forms as WF
import System.Drawing as SD
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/form_fit.py

TITLE = "脚本小工作台"
ROOT = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools', '脚本')


def make_env(uiapp, doc, uidoc):
    def elems(v=None):
        c = DB.FilteredElementCollector(doc, v.Id) if v is not None else DB.FilteredElementCollector(doc)
        return [e for e in c.WhereElementIsNotElementType() if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model]

    def param(e, name):
        b = getattr(DB.BuiltInParameter, name, None) if name.isupper() else None
        p = e.get_Parameter(b) if b is not None else e.LookupParameter(name)
        if p is None:
            t = doc.GetElement(e.GetTypeId())
            p = t.LookupParameter(name) if t is not None and b is None else None
        return p

    def get_param(e, name):
        p = param(e, name)
        if p is None or not p.HasValue:
            return None
        s = p.StorageType
        return p.AsString() if s == DB.StorageType.String else p.AsDouble() if s == DB.StorageType.Double else p.AsInteger() if s == DB.StorageType.Integer else p.AsElementId()

    def set_param(e, name, v):
        p = param(e, name)
        if p is None or p.IsReadOnly:
            raise ValueError('构件 %s 没有能写的参数「%s」' % (thl_eid(e.Id), name))
        if p.StorageType == DB.StorageType.String:
            p.Set('%s' % v)
        else:
            p.Set(v)

    def select(items):
        if uidoc is not None:
            uidoc.Selection.SetElementIds(System.Collections.Generic.List[DB.ElementId]([x if isinstance(x, DB.ElementId) else x.Id for x in items]))

    env = dict((k, getattr(DB, k)) for k in dir(DB) if not k.startswith('_'))
    env.update(__name__='__main__', DB=DB, System=System, doc=doc, uidoc=uidoc, uiapp=uiapp, app=uiapp.Application, view=doc.ActiveView,
               selection=[doc.GetElement(i) for i in uidoc.Selection.GetElementIds()] if uidoc is not None else [],
               elems=elems, get_param=get_param, set_param=set_param, select=select, mm=lambda x: x * 304.8, ft=lambda x: x / 304.8, eid=thl_eid)
    return env


def execute(uiapp, doc, uidoc, code, tx, out):
    if not tx:
        return run_code(code, make_env(uiapp, doc, uidoc), out)
    t = DB.Transaction(doc, '运行脚本')
    t.Start()
    try:
        ok, msg = run_code(code, make_env(uiapp, doc, uidoc), out)
        if ok:
            if t.Commit() != DB.TransactionStatus.Committed:
                return False, 'Revit 没有接受这次修改，已撤回'
        return ok, msg + ('' if ok else '（这次的修改已全部撤回）')
    finally:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()


def batch(uiapp, code, out):
    d = WF.OpenFileDialog()
    d.Filter, d.Multiselect, d.Title = 'Revit 文件|*.rvt;*.rfa', True, '选要处理的文件，可以多选'
    if d.ShowDialog() != WF.DialogResult.OK:
        return
    files = list(d.FileNames)
    f = WF.FolderBrowserDialog()
    f.Description = '改过的文件存到哪个文件夹（原文件不动）。只看不改就点取消。'
    to = f.SelectedPath if f.ShowDialog() == WF.DialogResult.OK else None
    opened = set((x.PathName or '').lower() for x in uiapp.Application.Documents)
    for p in files:
        name = os.path.basename(p)
        out.write('\n==== %s ====\n' % name)
        if p.lower() in opened:
            out.write('正开着，跳过\n')
            continue
        dst = os.path.join(to, name) if to else None
        if dst and os.path.exists(dst):
            out.write('目标文件夹里已有同名文件，跳过\n')
            continue
        doc = None
        try:
            o = DB.OpenOptions()
            o.DetachFromCentralOption = DB.DetachFromCentralOption.DetachAndPreserveWorksets
            mp = DB.ModelPathUtils.ConvertUserVisiblePathToModelPath(p)
            doc = uiapp.Application.OpenDocumentFile(mp, o)
            ok, msg = execute(uiapp, doc, None, code, True, out)
            if not ok:
                out.write(msg + '\n')
            elif dst:
                so = DB.SaveAsOptions()
                if doc.IsWorkshared:
                    w = DB.WorksharingSaveAsOptions()
                    w.SaveAsCentral = True
                    so.SetWorksharingOptions(w)
                doc.SaveAs(dst, so)
                out.write('已存到 %s\n' % dst)
        except Exception as ex:
            out.write('没做成：%s\n' % ('%s' % ex).split('\n')[0])
        finally:
            if doc is not None:
                doc.Close(False)


class Pad(WF.Form):
    def __init__(self, uiapp, doc, uidoc):
        self.uiapp, self.doc, self.uidoc, self.changed = uiapp, doc, uidoc, False
        self.Text, self.ClientSize, self.StartPosition = TITLE, SD.Size(980, 640), WF.FormStartPosition.CenterScreen
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.MinimizeBox = self.ShowInTaskbar = False
        self.lst = WF.ListBox(Dock=WF.DockStyle.Left, Width=210, IntegralHeight=False)
        self.code = WF.TextBox(Multiline=True, AcceptsReturn=True, AcceptsTab=True, WordWrap=False, ScrollBars=WF.ScrollBars.Both, Dock=WF.DockStyle.Fill, Font=SD.Font('Consolas', 10.5), MaxLength=0)
        self.out = WF.TextBox(Multiline=True, ReadOnly=True, ScrollBars=WF.ScrollBars.Both, WordWrap=False, Dock=WF.DockStyle.Bottom, Height=190, Font=SD.Font('Consolas', 9.5), MaxLength=0)
        tip = WF.Label(Text=HELP, Dock=WF.DockStyle.Top, Height=64, Padding=WF.Padding(4))
        bar = WF.FlowLayoutPanel(Dock=WF.DockStyle.Bottom, Height=40)
        self.tx = WF.CheckBox(Text='会改模型（放进一次事务，出错全撤回）', Checked=True, AutoSize=True, Margin=WF.Padding(8, 9, 8, 0))
        bar.Controls.Add(self.tx)
        for t, h in (('运行', self.on_run), ('对一批文件运行', self.on_batch), ('保存脚本', self.on_save), ('删除脚本', self.on_del), ('打开脚本文件夹', self.on_dir)):
            b = WF.Button(Text=t, AutoSize=True, Height=28)
            b.Click += h
            bar.Controls.Add(b)
        for c in (self.code, tip, bar, self.out, self.lst):
            self.Controls.Add(c)
        self.lst.SelectedIndexChanged += self.on_pick
        self.fill()
        self.lst.SelectedIndex = 0

    def fill(self):
        if not os.path.isdir(ROOT):
            os.makedirs(ROOT)
        self.items = [(n[:-3], os.path.join(ROOT, n), None) for n in sorted(os.listdir(ROOT)) if n.lower().endswith('.py')] + [(n, None, c) for n, c in SAMPLES]
        self.lst.Items.Clear()
        for x in self.items:
            self.lst.Items.Add(x[0])

    def on_pick(self, s, e):
        i = self.lst.SelectedIndex
        if i < 0:
            return
        n, p, c = self.items[i]
        if p:
            with codecs.open(p, 'r', 'utf-8-sig') as f:
                c = f.read()
        self.code.Text = c.replace('\r\n', '\n').replace('\n', '\r\n')
        self.out.Text = ''

    def on_run(self, s, e):
        out = Out()
        self.Cursor = WF.Cursors.WaitCursor
        try:
            ok, msg = execute(self.uiapp, self.doc, self.uidoc, self.code.Text, self.tx.Checked, out)
        except Exception as ex:
            ok, msg = False, '%s' % ex
        self.Cursor = WF.Cursors.Default
        self.out.Text = (out.text() + ('\n' if out.n else '') + ('运行完了。' if ok else msg)).replace('\r\n', '\n').replace('\n', '\r\n')

    def on_batch(self, s, e):
        w = writes(self.code.Text)
        if w and WF.MessageBox.Show('脚本里有会改文件的内容（%s）。会存成新文件，原文件不动。先在一个文件上试过了吗？' % '、'.join(w), TITLE, WF.MessageBoxButtons.OKCancel) != WF.DialogResult.OK:
            return
        out = Out()
        batch(self.uiapp, self.code.Text, out)
        self.out.Text = out.text().replace('\r\n', '\n').replace('\n', '\r\n')

    def on_save(self, s, e):
        i = self.lst.SelectedIndex
        n = forms.ask_for_string(prompt='脚本名字', title=TITLE, default=self.items[i][0] if i >= 0 and self.items[i][1] else '我的脚本')
        n = safe_name(n or '')
        if not n:
            return
        p = os.path.join(ROOT, n + '.py')
        if os.path.exists(p) and WF.MessageBox.Show('已经有「%s」，盖掉吗？' % n, TITLE, WF.MessageBoxButtons.OKCancel) != WF.DialogResult.OK:
            return
        text = self.code.Text
        with codecs.open(p, 'w', 'utf-8') as f:
            f.write(text)
        self.fill()
        self.lst.SelectedIndex = [x[0] for x in self.items].index(n)

    def on_del(self, s, e):
        i = self.lst.SelectedIndex
        if i < 0 or not self.items[i][1]:
            return
        if WF.MessageBox.Show('删除脚本「%s」？删了找不回来。' % self.items[i][0], TITLE, WF.MessageBoxButtons.OKCancel) == WF.DialogResult.OK:
            os.remove(self.items[i][1])
            self.fill()
            self.lst.SelectedIndex = 0

    def on_dir(self, s, e):
        System.Diagnostics.Process.Start('explorer.exe', '"%s"' % ROOT)


def main():
    uidoc = revit.uidoc
    if uidoc is None:
        forms.alert("请先打开一个文件。", title=TITLE)
        return
    f = Pad(uidoc.Application, revit.doc, uidoc)
    ff_fit(f)
    try:
        f.ShowDialog()
    finally:
        f.Dispose()


if __name__ == "__main__":
    main()
