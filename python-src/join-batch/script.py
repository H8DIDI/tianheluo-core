# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "批量连接\n取消连接"
__author__ = "tianheluo"
__doc__ = ("对选中的墙、楼板、梁、柱、基础批量处理几何连接：\n"
           "① 取消连接：去掉它们和指定类别（梁/柱/楼板/墙/基础）之间的连接与剪切；\n"
           "② 批量连接：找出和它们实际相交、但还没连接的指定类别构件，一次连上。\n"
           "③ 调整剪切次序：已经连上的，按「柱、梁、板、墙」谁先谁后，把剪反了的调过来；\n"
           "④ 墙端、梁端连接开关：两头一起允许或禁止自动连接。\n"
           "一个窗口做完，结果写在窗口底部；每次一个事务，Ctrl+Z 可撤销；没做成的单独列出原因。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def pair_key(a, b):
    """无序的一对 ID，用来去重（A-B 和 B-A 算同一对）。"""
    return (a, b) if a <= b else (b, a)


def unique_pairs(pairs):
    seen, out = set(), []
    for a, b in pairs:
        if a == b:
            continue
        k = pair_key(a, b)
        if k not in seen:
            seen.add(k)
            out.append(k)
    return out


RULES = [
    ("柱 > 梁 > 板 > 墙", ["基础", "柱", "梁", "板", "墙"]),
    ("柱 > 墙 > 梁 > 板", ["基础", "柱", "墙", "梁", "板"]),
    ("墙 > 柱 > 梁 > 板", ["基础", "墙", "柱", "梁", "板"]),
    ("板 > 梁 > 柱 > 墙", ["基础", "板", "梁", "柱", "墙"]),
]


def should_cut(kind_a, kind_b, order):
    """按次序 a 该不该剪 b：该返回 True，反过来返回 False；同类或不在次序里返回 None（不管）。"""
    if kind_a == kind_b or kind_a not in order or kind_b not in order:
        return None
    return order.index(kind_a) < order.index(kind_b)


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import clr
import System
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System.Windows.Forms as W
import System.Drawing as D
from System.Collections.Generic import List
from pyrevit import revit, DB, forms
from Autodesk.Revit.DB.Structure import StructuralFramingUtils
from Autodesk.Revit.UI.Selection import ISelectionFilter

# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/compat.py

TITLE = "批量连接 / 取消连接"
LAST_PATH = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools', '批量连接.json')
UNJOIN, JOIN = "取消连接", "批量连接相交的构件"
ORDER, END_ON, END_OFF = "调整谁剪谁（连接次序）", "墙端、梁端：允许连接", "墙端、梁端：禁止连接"
KINDS = [
    ("梁", DB.BuiltInCategory.OST_StructuralFraming), ("柱", DB.BuiltInCategory.OST_StructuralColumns),
    ("柱", DB.BuiltInCategory.OST_Columns), ("板", DB.BuiltInCategory.OST_Floors), ("墙", DB.BuiltInCategory.OST_Walls),
    ("基础", DB.BuiltInCategory.OST_StructuralFoundation),
]
CATS = [
    ("结构框架（梁）", DB.BuiltInCategory.OST_StructuralFraming),
    ("结构柱", DB.BuiltInCategory.OST_StructuralColumns),
    ("建筑柱", DB.BuiltInCategory.OST_Columns),
    ("楼板", DB.BuiltInCategory.OST_Floors),
    ("墙", DB.BuiltInCategory.OST_Walls),
    ("结构基础", DB.BuiltInCategory.OST_StructuralFoundation),
    ("屋顶", DB.BuiltInCategory.OST_Roofs),
]


def _cat_int(e):
    return thl_eid(e.Category.Id) if e is not None and e.Category is not None else 0


def _kind(e):
    c = _cat_int(e)
    for k, b in KINDS:
        if c == int(b):
            return k
    return None


# ---- 操作演示 ----
def _dm_join(s, t):
    on = t > 0.55
    s.Box(s.Blue if on else s.Mute, 60, 18, 46, 92)
    s.Box(s.Blue if on else s.Mute, 100, 46, 140, 26)
    if not on:
        s.Frame(s.Ink, 60, 18, 46, 92)
        s.Frame(s.Ink, 100, 46, 140, 26)
    s.Text('连成一体' if on else '相交但没连接', 176, 94, s.Ink)
    s.Done(t)


def _dm_unjoin(s, t):
    on = t > 0.55
    s.Box(s.Mute if on else s.Blue, 60, 18, 46, 92)
    s.Box(s.Mute if on else s.Blue, 100, 46, 140, 26)
    if on:
        s.Frame(s.Ink, 60, 18, 46, 92)
        s.Frame(s.Ink, 100, 46, 140, 26)
    s.Text('各是各的' if on else '连成一体', 176, 94, s.Ink)
    s.Done(t)


def _dm_order(s, t):
    on = t > 0.55
    s.Box(s.Mute, 40, 46, 200, 26)
    s.Box(s.Blue, 116, 18, 48, 78 if on else 28)
    if not on:
        s.Box(s.Blue, 116, 72, 48, 24)
    s.Text('柱子贯通，梁断在柱边' if on else '梁把柱子切断了', 140, 112, s.Ink)
    s.Done(t)


def _dm_ends(s, t, on):
    k = s.Ease(t, 0.45, 0.62) * 10
    g = 10 - k if on else k
    s.Box(s.Mute, 134, 14, 12, 80)
    s.Box(s.Blue, 30, 48, 104 - g, 12)
    s.Box(s.Blue, 146 + g, 48, 104 - g, 12)
    s.Text('自动连上' if g < 5 else '断开，不再自动连', 140, 108, s.Ink)
    s.Done(t)


CLIPS = [
    lk_clip(JOIN, '选好构件，勾上和哪些类别连。实际相交、还没连接的一次连上。', _dm_join),
    lk_clip(UNJOIN, '选好构件，勾上和哪些类别断开。原来的连接一次去掉。', _dm_unjoin),
    lk_clip(ORDER, '已经连上、但剪反了的，按你选的次序调过来。', _dm_order),
    lk_clip(END_ON, '选中的墙和梁，两头都允许自动连接。', lambda s, t: _dm_ends(s, t, True)),
    lk_clip(END_OFF, '选中的墙和梁，两头都不再自动连接。', lambda s, t: _dm_ends(s, t, False)),
]
MODES = [JOIN, UNJOIN, ORDER, END_ON, END_OFF]
WIN_POS = {}


def load_last():
    try:
        with io.open(LAST_PATH, encoding='utf-8') as f:
            d = json.load(f)
        return d if isinstance(d, dict) else {}
    except Exception:
        return {}


def save_last(d):
    try:
        if not os.path.isdir(os.path.dirname(LAST_PATH)):
            os.makedirs(os.path.dirname(LAST_PATH))
        with io.open(LAST_PATH, 'w', encoding='utf-8') as f:
            f.write('%s' % json.dumps(d, ensure_ascii=False))
    except Exception:
        pass


def main_dialog(n, last, say, run):
    """一个窗口做完。run(动作, 类别名, 次序号) 去改模型，返回 (一句结果, 没做成的明细)。返回 True 表示要重新框选。"""
    f = W.Form()
    f.Text = TITLE
    f.Font = D.Font('Microsoft YaHei UI', 9.0)
    f.StartPosition = W.FormStartPosition.CenterScreen
    f.FormBorderStyle = W.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    f.ClientSize = D.Size(784, 372)
    st = {'pick': False, 'bad': []}

    def put(c, text, x, y, w, h):
        c.Text = text
        c.Location = D.Point(x, y)
        c.Size = D.Size(w, h)
        f.Controls.Add(c)
        return c
    put(W.Label(), '已选 %d 个构件' % n if n else '还没选构件，点右边「框选构件」', 16, 18, 340, 22)
    b_re = put(W.Button(), '重新框选' if n else '框选构件', 360, 12, 100, 28)
    radios = []
    demo = lk_demo(f, CLIPS, 480, 12, 292, 252)
    for i, m in enumerate(MODES):
        q = put(W.RadioButton(), m, 16, 52 + i * 28, 210, 26)
        demo.follow(q, m)
        radios.append(q)
    lc = put(W.Label(), '和哪些类别', 236, 54, 224, 20)
    ck = put(W.CheckedListBox(), '', 236, 76, 224, 142)
    ck.CheckOnClick = True
    ck.IntegralHeight = False
    for name, b in CATS:
        ck.Items.Add(name, name in last.get('cats', [c[0] for c in CATS]))
    lo = put(W.Label(), '谁剪谁（前面的剪后面的）', 236, 54, 224, 20)
    co = put(W.ComboBox(), '', 236, 78, 224, 26)
    co.DropDownStyle = W.ComboBoxStyle.DropDownList
    for name, order in RULES:
        co.Items.Add(name)
    co.SelectedIndex = max(0, min(len(RULES) - 1, int(last.get('rule', 0))))
    b_ok = put(W.Button(), '开始', 16, 236, 120, 34)
    b_ok.Enabled = n > 0
    b_x = put(W.Button(), '关闭', 370, 236, 90, 34)
    bar = put(W.Label(), say, 16, 286, 660, 74)
    more = put(W.Button(), '没做成的', 684, 286, 88, 28)
    more.Visible = False
    lk_link(more)
    lk_help(f, TITLE, CLIPS, 708, 266)

    def mode():
        k = [i for i, q in enumerate(radios) if q.Checked]
        return k[0] if k else 0

    def flip(s, e):
        i = mode()
        lc.Visible = ck.Visible = i < 2
        lo.Visible = co.Visible = i == 2
        demo.play(MODES[i])
    for q in radios:
        q.CheckedChanged += flip
    radios[max(0, min(4, int(last.get('mode', 0))))].Checked = True

    def keep():
        last.update({'mode': mode(), 'cats': ['%s' % x for x in ck.CheckedItems], 'rule': co.SelectedIndex})
        save_last(last)

    def go(s, e):
        keep()
        if mode() < 2 and not last['cats']:
            bar.Text = '右边至少勾一个类别。'
            return
        bar.Text = '正在处理…'
        b_ok.Enabled = False
        f.Refresh()
        try:
            bar.Text, st['bad'] = run(MODES[mode()], last['cats'], co.SelectedIndex)
        except Exception as ex:
            bar.Text, st['bad'] = '出错了，模型没动：%s' % ex, []
        more.Visible = bool(st['bad'])
        b_ok.Enabled = True

    def again(s, e):
        keep()
        st['pick'] = True
        f.Close()
    b_ok.Click += go
    b_re.Click += again
    b_x.Click += lambda s, e: f.Close()
    more.Click += lambda s, e: W.MessageBox.Show(f, '\n'.join(st['bad'][:40]) + ('\n…共 %d 条' % len(st['bad']) if len(st['bad']) > 40 else ''), TITLE)
    f.CancelButton = b_x
    f.AcceptButton = b_ok if n else b_re
    lk_main(b_ok if n else b_re)
    ff_fit(f)
    flip(None, None)
    if WIN_POS:
        f.StartPosition = W.FormStartPosition.Manual
        f.Location = WIN_POS['at']
    f.FormClosing += lambda s, e: WIN_POS.__setitem__('at', f.Location)
    f.ShowDialog()
    f.Dispose()
    return st['pick']


# ---- 改模型 ----
def _name(doc, i):
    e = doc.GetElement(thl_make_eid(i))
    return '%s（%s）' % (e.Category.Name if e is not None and e.Category is not None else '构件', i)


def each_pair(doc, pairs, what, fn):
    """一个事务里逐对处理，失败的记下来。返回 (成功数, 失败明细)。"""
    ok, bad = 0, []
    with revit.Transaction(TITLE + '：' + what):
        for a, b in pairs:
            try:
                fn(doc.GetElement(thl_make_eid(a)), doc.GetElement(thl_make_eid(b)))
                ok += 1
            except Exception as ex:
                bad.append('%s 和 %s：%s' % (_name(doc, a), _name(doc, b), ('%s' % ex).split('\n')[0]))
    return ok, bad


def say_done(ok, bad, unit, more=''):
    return '完成 %d %s。%s' % (ok, unit, more) + ('没做成 %d %s，点右边看原因。' % (len(bad), unit) if bad else '') + ('不满意就关掉窗口按 Ctrl+Z。' if ok else ''), bad


def joined_pairs(doc, sel, keep):
    out = []
    for e in sel:
        try:
            near = DB.JoinGeometryUtils.GetJoinedElements(doc, e)
        except Exception:
            continue
        out.extend((thl_eid(e.Id), thl_eid(i)) for i in near if keep(doc.GetElement(i)))
    return unique_pairs(out)


def fix_order(doc, sel, order):
    todo, right = [], 0
    for a, b in joined_pairs(doc, sel, lambda e: _kind(e) is not None):
        ea, eb = doc.GetElement(thl_make_eid(a)), doc.GetElement(thl_make_eid(b))
        want = should_cut(_kind(ea), _kind(eb), order)
        if want is None:
            continue
        if DB.JoinGeometryUtils.IsCuttingElementInJoin(doc, ea, eb) == want:
            right += 1
        else:
            todo.append((a, b))
    if not todo:
        return ('没有要调整的，%d 对次序都是对的。' % right if right else '选中的构件里没有已经连上的，先批量连接。'), []
    ok, bad = each_pair(doc, todo, '调整次序', lambda x, y: DB.JoinGeometryUtils.SwitchJoinOrder(doc, x, y))
    return say_done(ok, bad, '对', '另有 %d 对本来就对。' % right if right else '')


def set_ends(doc, sel, on):
    ok, bad, other = 0, [], 0
    with revit.Transaction(TITLE + '：' + (END_ON if on else END_OFF)):
        for e in sel:
            if isinstance(e, DB.Wall):
                fn = DB.WallUtils.AllowWallJoinAtEnd if on else DB.WallUtils.DisallowWallJoinAtEnd
            elif _kind(e) == '梁' and isinstance(e, DB.FamilyInstance):
                fn = StructuralFramingUtils.AllowJoinAtEnd if on else StructuralFramingUtils.DisallowJoinAtEnd
            else:
                other += 1
                continue
            try:
                fn(e, 0)
                fn(e, 1)
                ok += 1
            except Exception as ex:
                bad.append('%s：%s' % (_name(doc, thl_eid(e.Id)), ('%s' % ex).split('\n')[0]))
    if not ok and not bad:
        return '选中的里面没有墙或梁。', []
    return say_done(ok, bad, '个', '另有 %d 个不是墙或梁，没有动。' % other if other else '')


def work(doc, sel, mode, cats, rule):
    sel = [e for e in sel if e.IsValidObject]
    if mode == ORDER:
        return fix_order(doc, sel, RULES[rule][1])
    if mode in (END_ON, END_OFF):
        return set_ends(doc, sel, mode == END_ON)
    bics = [b for n, b in CATS if n in cats]
    if mode == UNJOIN:
        ids = set(int(b) for b in bics)
        pairs = joined_pairs(doc, sel, lambda e: _cat_int(e) in ids)
        if not pairs:
            return '选中的构件和这些类别没有连接。', []
        ok, bad = each_pair(doc, pairs, mode, lambda x, y: DB.JoinGeometryUtils.UnjoinGeometry(doc, x, y))
        return say_done(ok, bad, '对')
    pairs = []
    flt = DB.ElementMulticategoryFilter(List[DB.BuiltInCategory](bics))
    for e in sel:
        try:
            near = DB.FilteredElementCollector(doc).WherePasses(flt).WhereElementIsNotElementType() \
                .WherePasses(DB.ElementIntersectsElementFilter(e)).ToElementIds()
        except Exception:
            continue
        pairs.extend((thl_eid(e.Id), thl_eid(i)) for i in near if not DB.JoinGeometryUtils.AreElementsJoined(doc, e, doc.GetElement(i)))
    pairs = unique_pairs(pairs)
    if not pairs:
        return '没有相交又没连接的构件。', []
    ok, bad = each_pair(doc, pairs, mode, lambda x, y: DB.JoinGeometryUtils.JoinGeometry(doc, x, y))
    return say_done(ok, bad, '对')


class _Pick(ISelectionFilter):
    def AllowElement(self, e):
        return _cat_int(e) in PICK_IDS

    def AllowReference(self, r, p):
        return False


PICK_IDS = set(int(b) for n, b in CATS)


def pick(uidoc):
    try:
        return list(uidoc.Selection.PickElementsByRectangle(_Pick(), '框选墙、板、梁、柱、基础、屋顶，拖出框就行（Esc 取消）'))
    except Exception:
        return []


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if e is not None and _cat_int(e) in PICK_IDS and not isinstance(e, DB.ElementType)] or pick(uidoc)
    last, say = load_last(), '点「开始」就做，做完窗口还在，可以接着换动作。'
    try:
        while main_dialog(len(sel), last, say, lambda m, c, r: work(doc, sel, m, c, r)):
            sel = pick(uidoc) or [e for e in sel if e.IsValidObject]
    except Exception as ex:
        forms.alert('出错了：%s' % ex, title=TITLE)


if __name__ == "__main__":
    main()
