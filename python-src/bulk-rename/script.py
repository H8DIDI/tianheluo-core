# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "批量改名\n（全类型）"
__author__ = "tianheluo"
__doc__ = ("视图、图纸、标高、轴网、房间、材质、过滤器、各种族类型，一个窗口批量改名。\n"
           "按规则改：查找替换、前后缀、编号、用参数值拼名字（如「{族}-{厚度}」）；或导出 Excel 填好再导回。\n"
           "先列出旧名和新名，自动检查重名和非法字符，确认后再写。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re

BAD = '\\:{}[]|;<>?`~'


def fill(tpl, look, i, start=1, step=1):
    """模板填字：{名称}、{序号}、{序号:03}、{任意参数名}。look(名字) 返回文字，没有返回 None。
    返回 (结果, 取不到的名字列表)。"""
    miss = []

    def rep(m):
        k, _, f = m.group(1).partition(":")
        if k == "序号":
            v = start + i * step
            return ("%0" + str(int(f)) + "d") % v if f.isdigit() else "%d" % v
        v = look(k)
        if v is None:
            miss.append(k)
            return ""
        return v
    return _re.sub(r"\{([^{}]+)\}", rep, tpl), miss


def apply_rule(name, rule, look=None, i=0):
    """rule: find, repl, regex, tpl, case, pre, suf, start, step。先套模板，再查找替换，再大小写，最后前后缀。"""
    s, miss = name, []
    if rule.get("tpl"):
        s, miss = fill(rule["tpl"], lambda k: name if k == "名称" else (look(k) if look else None), i, rule.get("start", 1), rule.get("step", 1))
    if rule.get("find"):
        s = _re.sub(rule["find"], rule.get("repl", ""), s) if rule.get("regex") else s.replace(rule["find"], rule.get("repl", ""))
    c = rule.get("case")
    if c == "全部大写":
        s = s.upper()
    elif c == "全部小写":
        s = s.lower()
    elif c == "去掉多余空格":
        s = _re.sub(r"\s+", " ", s).strip()
    if rule.get("pre") or rule.get("suf"):
        s = fill(rule.get("pre", ""), lambda k: name if k == "名称" else None, i, rule.get("start", 1), rule.get("step", 1))[0] + s + \
            fill(rule.get("suf", ""), lambda k: name if k == "名称" else None, i, rule.get("start", 1), rule.get("step", 1))[0]
    return s, miss


def check(items, used, unique=True):
    """items: [(键, 分组, 旧名, 新名)]；used: {分组: 全部现有名字集合}。返回 {键: 原因}，没问题的不在里面。
    同组内不能重名；正好换到「这次会让出来的旧名」不算冲突。"""
    bad = {}
    free, taken = {}, {}
    for k, g, a, b in items:
        if a != b:
            free.setdefault(g, set()).add(a)
    for k, g, a, b in items:
        if a == b:
            continue
        if not b.strip():
            bad[k] = "新名字是空的"
        elif any(ch in b for ch in BAD):
            bad[k] = "有 Revit 不允许的字符"
        elif unique and b in used.get(g, ()) and b not in free.get(g, ()):
            bad[k] = "和已有的重名"
        elif unique and b in taken.get(g, ()):
            bad[k] = "这次改完会重名"
        else:
            taken.setdefault(g, set()).add(b)
    return bad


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
# @include _shared/xlsx_lite.py
# @include _shared/xlsx_read.py

TITLE = "批量改名（全类型）"


class Kind(object):
    """一种能改名的东西。get() 列出对象；unique 表示同组不能重名。"""
    def __init__(self, label, get, unique=True, group=None, setter=None, namer=None):
        self.label, self.get, self.unique = label, get, unique
        self.group = group or (lambda e: "")
        self.namer = namer or rk_name
        self.setter = setter or self._set

    @staticmethod
    def _set(e, n):
        e.Name = n


def set_room(e, n):
    p = e.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
    if not p.Set(n):
        raise Exception("Revit 没有接受")


def room_name(e):
    return rk_pstr(e.get_Parameter(DB.BuiltInParameter.ROOM_NAME))


def types_of(doc, loadable):
    out = []
    for t in DB.FilteredElementCollector(doc).WhereElementIsElementType():
        if t.Category is None or not rk_name(t):
            continue
        if isinstance(t, DB.FamilySymbol) == loadable:
            out.append(t)
    return out


def fam_group(t):
    f = ""
    try:
        f = t.FamilyName
    except Exception:
        pass
    return "%s|%s" % (thl_eid(t.Category.Id) if t.Category else "", f)


def kinds(doc):
    C = DB.FilteredElementCollector
    of = lambda cls: (lambda: list(C(doc).OfClass(cls)))
    ks = [Kind("视图", lambda: rk_views(doc), group=lambda v: "%s" % v.ViewType),
          Kind("视图样板", lambda: rk_views(doc, True)),
          Kind("明细表", lambda: [v for v in C(doc).OfClass(DB.ViewSchedule) if not v.IsTemplate and not v.IsTitleblockRevisionSchedule]),
          Kind("图纸（图名）", lambda: rk_sheets(doc), unique=False),
          Kind("标高", of(DB.Level)), Kind("轴网", of(DB.Grid)),
          Kind("房间", lambda: [r for r in C(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType()], unique=False, setter=set_room, namer=room_name),
          Kind("材质", of(DB.Material)), Kind("视图过滤器", of(DB.ParameterFilterElement)),
          Kind("系统族类型（墙、板、管道等）", lambda: types_of(doc, False), group=fam_group),
          Kind("可载入族的类型", lambda: types_of(doc, True), group=fam_group),
          Kind("可载入族（族名）", lambda: [f for f in C(doc).OfClass(DB.Family) if f.IsEditable]),
          Kind("组类型", of(DB.GroupType)), Kind("范围框", lambda: list(C(doc).OfCategory(DB.BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType()))]
    if doc.IsWorkshared:
        ks.append(Kind("用户工作集", lambda: list(DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset)), namer=lambda w: w.Name,
                       setter=lambda w, n: DB.WorksetTable.RenameWorkset(doc, w.Id, n)))
    return ks


def cat_of(k, e):
    if hasattr(e, "Category") and e.Category is not None and ("类型" in k.label or "族" in k.label):
        return e.Category.Name + (" / " + fam_group(e).split("|", 1)[1] if "类型" in k.label else "")
    if k.label == "视图":
        return RK_VT.get("%s" % e.ViewType, "%s" % e.ViewType)
    if k.label == "图纸（图名）":
        return e.SheetNumber
    if k.label == "房间":
        return "%s %s" % (e.Number, e.Level.Name if e.Level else "未放置")
    if k.label == "标高":
        return "%.0f" % (e.Elevation * RK_FT)
    return ""


def look_fn(k, e):
    def look(name):
        if name in ("族", "族名称"):
            try:
                return e.FamilyName
            except Exception:
                return None
        if name in ("图号", "编号") and hasattr(e, "SheetNumber"):
            return e.SheetNumber
        if name == "类别":
            return rk_cat(e)
        p = e.LookupParameter(name) if hasattr(e, "LookupParameter") else None
        s = rk_pstr(p) if p is not None else None
        if s is not None:
            for ch in BAD:
                s = s.replace(ch, "-")
        return s
    return look


def by_rule(k, objs):
    last = rk_load("bulk-rename", {})
    r = rk_form(TITLE, "从上到下依次执行，不用的留空。\n模板可写 {名称} {族} {类别} {序号} {序号:03} 和任意参数名，如「{族}-{厚度}」。",
                [("tpl", "名字模板", "text", last.get("tpl", "")), ("find", "查找", "text", ""), ("repl", "替换为", "text", ""),
                 ("regex", "查找内容是正则表达式", "check", False), ("case", "大小写和空格", "combo", "不变", ["不变", "全部大写", "全部小写", "去掉多余空格"]),
                 ("pre", "加前缀", "text", ""), ("suf", "加后缀", "text", ""), ("start", "序号从几开始", "text", "1"), ("step", "序号步长", "text", "1")], ok="预览")
    if not r:
        return None
    a, b = rk_num(r["start"], "序号起点"), rk_num(r["step"], "序号步长")
    if a is None or b is None:
        return None
    r["start"], r["step"] = int(a), int(b)
    rk_save("bulk-rename", {"tpl": r["tpl"]})
    if r["regex"]:
        try:
            _re.compile(r["find"])
        except Exception as ex:
            forms.alert("正则表达式写错了：%s" % ex, title=TITLE)
            return None
    out, miss = [], {}
    for i, e in enumerate(objs):
        s, m = apply_rule(k.namer(e), r, look_fn(k, e), i)
        if m:
            miss[i] = m
        out.append(s)
    return out, miss


def by_excel(k, objs):
    ways = ["导出 Excel 去填新名字", "导入填好的 Excel"]
    w = forms.CommandSwitchWindow.show(ways, message="Excel 改名分两步")
    if w == ways[0]:
        path = forms.save_file(file_ext="xlsx", default_name="批量改名_%s.xlsx" % rk_safe_file(k.label), title="保存到")
        if path:
            xlsx_write(path, [("改名", [["ID（不要改）", "说明", "原名字", "新名字"]] + [["%s" % key(e), cat_of(k, e), k.namer(e), ""] for e in objs], {"widths": [14, 34, 44, 44]})])
            forms.alert("已导出 %d 条。在「新名字」列填好（留空 = 不改），保存后再运行一次，选「导入」。\n%s" % (len(objs), path), title=TITLE)
        return None
    if w != ways[1]:
        return None
    path = forms.pick_file(file_ext="xlsx", title="选填好的 Excel")
    if not path:
        return None
    new = {}
    for row in xlsx_read(path)[0][1][1:]:
        if len(row) >= 4 and row[3].strip():
            new[row[0].strip().split(".")[0]] = row[3].strip()
    out = [new.get("%s" % key(e), k.namer(e)) for e in objs]
    if not any(a != k.namer(e) for a, e in zip(out, objs)):
        forms.alert("Excel 里没有能对上的新名字。确认导入的是同一类、同一个模型导出的表。", title=TITLE)
        return None
    return out, {}


def key(e):
    return thl_eid(e.Id)      # 工作集的 WorksetId 也能取整数


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    k = rk_pick(kinds(doc), lambda x: x.label, "要改哪一类的名字")
    if not k:
        return
    allobj = sorted(k.get(), key=lambda e: natural_key(k.namer(e)))
    if not allobj:
        forms.alert("模型里没有这一类。", title=TITLE)
        return
    act, objs = rk_table(TITLE, "勾选要改名的%s，可先搜索再全选。" % k.label, [("说明", 300), ("名字", 520)], [([cat_of(k, e), k.namer(e)], e) for e in allobj],
                         ["按规则改", "用 Excel 改"])
    if act is None or not objs:
        return
    r = by_rule(k, objs) if act == "按规则改" else by_excel(k, objs)
    if not r:
        return
    new, miss = r
    used = {}
    for e in allobj:
        used.setdefault(k.group(e), set()).add(k.namer(e))
    items = [(i, k.group(e), k.namer(e), n) for i, (e, n) in enumerate(zip(objs, new))]
    bad = check(items, used, k.unique)
    for i, m in miss.items():
        bad.setdefault(i, "没有参数：" + "、".join(m))
    todo = [(objs[i], a, b) for i, _, a, b in items if a != b and i not in bad]
    rows = [[a, b, bad.get(i, "")] for i, _, a, b in items if a != b or i in bad]
    if not rows:
        forms.alert("名字都没有变化。", title=TITLE)
        return
    if not todo:
        forms.alert("都不能改：\n" + "\n".join("%s → %s：%s" % (x[0], x[1], x[2]) for x in rows[:12]), title=TITLE)
        return
    if not ui_preview(TITLE, "将改 %d 个名字%s。" % (len(todo), "，另有 %d 个有问题会跳过" % (len(rows) - len(todo)) if len(rows) > len(todo) else ""),
                      [("原名字", 330), ("新名字", 330), ("不能改的原因", 160)], rows, ok_text="改名"):
        return
    old_names = set(a for _, a, _ in todo)
    swap = [t for t in todo if k.unique and t[2] in old_names]      # 互相换名字的先挪到临时名
    with DB.TransactionGroup(doc, TITLE) as tg:
        tg.Start()
        if swap:
            rk_each(doc, "临时改名", list(enumerate(swap)), lambda t: k.setter(t[1][0], "THL-TMP-%d" % t[0]), lambda t: t[1][1], bar=False)
        done, fail = rk_each(doc, TITLE, todo, lambda t: k.setter(t[0], t[2]), lambda t: t[1])
        if done:
            tg.Assimilate()
        else:
            tg.RollBack()
    rk_report(TITLE, "已改 %d 个名字。" % len(done), fail, "Ctrl+Z 可撤销。" if done else "")


if __name__ == "__main__":
    main()
