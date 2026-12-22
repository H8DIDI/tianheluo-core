# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "文字尺寸\n样式统一"
__author__ = "tianheluo"
__doc__ = ("把乱七八糟的文字样式、尺寸样式合并成几种，并把全项目的字体一次换掉。\n"
           "每种样式的字体、字高、用了多少处都列出来；勾选多余的合并到留下的那个，再删掉空样式。\n"
           "换字体可连载入的标记族、图框、注释符号族一起换。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def same_groups(items):
    """items: [(键, 特征)]。特征完全一样的分成一组，返回两个以上的组。"""
    by = {}
    for k, f in items:
        by.setdefault(f, []).append(k)
    return sorted((v for v in by.values() if len(v) > 1), key=lambda v: -len(v))


# ============================================================
# Revit
# ============================================================
import os
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py
TITLE = "文字尺寸样式统一"
B = DB.BuiltInParameter


def info(t):
    """(字体, 字高 mm, 宽度系数)"""
    g = lambda b: t.get_Parameter(b)
    f, s, w = g(B.TEXT_FONT), g(B.TEXT_SIZE), g(B.TEXT_WIDTH_SCALE)
    return (f.AsString() or "" if f is not None else "", "%.2f" % (s.AsDouble() * RK_FT) if s is not None else "", "%.2f" % w.AsDouble() if w is not None else "")


def feature(t):
    """除名字外全部参数的显示值，用来找一模一样的样式。"""
    skip = ("类型名称", "Type Name", "族名称", "Family Name")
    return tuple(sorted("%s=%s" % (p.Definition.Name, rk_pstr(p)) for p in t.Parameters if p.Definition.Name not in skip))


def do_merge(dim):
    doc = revit.doc
    cls, tcls, word = (DB.Dimension, DB.DimensionType, "尺寸样式") if dim else (DB.TextNote, DB.TextNoteType, "文字样式")
    use = {}
    for e in DB.FilteredElementCollector(doc).OfClass(cls):
        use.setdefault(thl_eid(e.GetTypeId()), []).append(e)
    ts = [t for t in DB.FilteredElementCollector(doc).OfClass(tcls) if rk_name(t) and not isinstance(t, DB.SpotDimensionType)]
    if dim:
        ks = sorted(set("%s" % t.StyleType for t in ts), key=lambda k: -sum(1 for t in ts if "%s" % t.StyleType == k))
        cn = {"Linear": "线性尺寸", "Angular": "角度", "Radial": "半径", "Diameter": "直径", "ArcLength": "弧长", "LinearFixed": "线性（固定）"}
        k = ks[0] if len(ks) == 1 else rk_pick(ks, lambda x: cn.get(x, x), "合并哪一类尺寸样式")
        if not k:
            return
        ts = [t for t in ts if "%s" % t.StyleType == k]
    if len(ts) < 2:
        forms.alert("只有一种%s，不用合并。" % word, title=TITLE)
        return
    ts.sort(key=lambda t: natural_key(rk_name(t)))
    twins = {}
    for i, g in enumerate(same_groups([(thl_eid(t.Id), feature(t)) for t in ts])):
        for x in g:
            twins[x] = "第 %d 组" % (i + 1)
    rows = [([rk_name(t)] + list(info(t)) + ["%d" % len(use.get(thl_eid(t.Id), [])), twins.get(thl_eid(t.Id), "")], t) for t in ts]
    act, pick = rk_table(TITLE, "勾选要并掉的%s（下一步选并到哪一个）。「一模一样」同一组的样式除了名字全部相同。" % word, [(word, 300), ("字体", 150), ("字高 mm", 70), ("宽度系数", 70), ("用了几处", 70), ("一模一样", 80)], rows, ["合并到…"], size=(820, 600))
    if not act or not pick:
        return
    gone = set(thl_eid(t.Id) for t in pick)
    rest = [t for t in ts if thl_eid(t.Id) not in gone]
    to = rk_pick(rest, lambda t: "%s（%s %s）" % ((rk_name(t),) + info(t)[:2]), "并到哪一个")
    if to is None:
        return
    n = sum(len(use.get(k, [])) for k in gone)
    if not rk_yes("把 %d 种%s的 %d 处标注都换成「%s」，再删掉这 %d 种？" % (len(pick), word, n, rk_name(to), len(pick)), TITLE):
        return
    left = []

    def go(t):
        for e in use.get(thl_eid(t.Id), []):
            e.ChangeTypeId(to.Id)
        doc.Delete(t.Id)
    done, bad = rk_each(doc, "合并%s" % word, pick, go, rk_name_of(pick))
    rk_report(TITLE, "合并了 %d 种%s。" % (len(done), word), bad + left, "没合并成的样式保持原样（常见原因：标注在组里）。Ctrl+Z 可撤销。")


def rk_name_of(ts):
    """删掉以后就取不到名字了，先记下来。"""
    m = dict((id(t), rk_name(t)) for t in ts)
    return lambda t: m[id(t)]


def set_font(doc, old, new):
    n = 0
    for t in DB.FilteredElementCollector(doc).WhereElementIsElementType():
        p = t.get_Parameter(B.TEXT_FONT)
        if p is not None and not p.IsReadOnly and p.AsString() != new and (old is None or p.AsString() == old) and p.Set(new):
            n += 1
    return n


class Over(DB.IFamilyLoadOptions):
    def OnFamilyFound(self, inUse, ow):
        ow.Value = False
        return True

    def OnSharedFamilyFound(self, fam, inUse, src, ow):
        src.Value = DB.FamilySource.Project
        ow.Value = False
        return True


def do_font():
    doc = revit.doc
    fonts = {}
    for t in DB.FilteredElementCollector(doc).WhereElementIsElementType():
        p = t.get_Parameter(B.TEXT_FONT)
        if p is not None and p.AsString():
            fonts[p.AsString()] = fonts.get(p.AsString(), 0) + 1
    inst = ["%s" % f.Name for f in SD.Text.InstalledFontCollection().Families]
    olds = ["全部字体"] + ["%s（%d 种样式）" % (k, v) for k, v in sorted(fonts.items(), key=lambda t: -t[1])]
    r = rk_form(TITLE, "没装在本机的字体，在别的电脑上打开会被替换。", [("old", "把哪种字体", "combo", olds[0], olds), ("new", "换成", "edit", "仿宋" if "仿宋" in inst else inst[0], inst),
                                                    ("fam", "载入的标记族、图框、注释符号族里也换（较慢）", "check", False)], ok="开始")
    if not r or not r["new"].strip():
        return
    old, new = None if r["old"] == olds[0] else r["old"].rsplit("（", 1)[0], r["new"].strip()
    if new not in inst and not rk_yes("本机没有「%s」这种字体，仍然要换吗？" % new, TITLE):
        return
    with RkTx(doc, "替换字体"):
        n = set_font(doc, old, new)
    m, bad = 0, []
    if r["fam"]:
        fams = [f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family) if f.IsEditable and f.FamilyCategory is not None and f.FamilyCategory.CategoryType == DB.CategoryType.Annotation]
        with forms.ProgressBar(title="正在处理族 {value}/{max_value}…", cancellable=True) as pb:
            for i, f in enumerate(fams):
                if pb.cancelled:
                    bad.append("已取消，后面的族没处理")
                    break
                pb.update_progress(i, len(fams))
                name, fd = rk_name(f), None
                try:
                    fd = doc.EditFamily(f)
                    with RkTx(fd, "替换字体"):
                        k = set_font(fd, old, new)
                    if k:
                        fd.LoadFamily(doc, Over())
                        m += 1
                except Exception as ex:
                    bad.append("%s：%s" % (name, rk_err(ex)))
                finally:
                    if fd is not None:
                        fd.Close(False)
    rk_report(TITLE, "项目里换了 %d 种样式%s。" % (n, "，另外更新了 %d 个族" % m if r["fam"] else ""), bad, "Ctrl+Z 可撤销（每个族是单独一步）。")


def main():
    acts = [("合并文字样式", lambda: do_merge(False)), ("合并尺寸样式", lambda: do_merge(True)), ("全项目换字体", do_font)]
    rk_menu(TITLE, acts)


if __name__ == "__main__":
    main()
