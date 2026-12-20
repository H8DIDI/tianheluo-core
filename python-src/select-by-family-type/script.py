# -*- coding: utf-8 -*-
"""按族类型筛选构件：
读取框选集 → 按「类别 + 族类型」分组统计 → 弹出带搜索框的多选列表 →
用户勾选若干类型 → 从全模型收集这些类型的所有构件 → 设为当前选择集。
只改变选择集，不修改模型，无需事务。Revit 2018~2026 通用。
"""
from pyrevit import revit, DB, forms
import clr
from System.Collections.Generic import List


def eid_int(eid):
    """ElementId -> int。2024+ 有 .Value，2018-2025 有 .IntegerValue（2026 已删）。"""
    v = getattr(eid, "Value", None)
    return int(v) if v is not None else int(eid.IntegerValue)


TITLE = "按族类型筛选构件"


class TypeItem(object):
    """过滤器列表里的一行：显示文字 + 携带的类型 id。"""
    def __init__(self, tid, cat, tname, sel_count, model_count):
        self.tid = tid
        self.name = u"{} : {}  （选中 {} / 全模型 {}）".format(cat, tname, sel_count, model_count)


def ename(el):
    try:
        return revit.query.get_name(el) or u"<未命名>"
    except Exception:
        try:
            return el.Name or u"<未命名>"
        except Exception:
            return u"<未命名>"


def cat_name(el):
    try:
        c = el.Category
        if c is not None and c.Name:
            return c.Name
    except Exception:
        pass
    return u"其它"


def main():
    doc = revit.doc
    if doc is None or doc.IsFamilyDocument:
        forms.alert(u"请在项目文件里运行。", title=TITLE)
        return

    sel_ids = list(revit.uidoc.Selection.GetElementIds())
    if not sel_ids:
        forms.alert(u"请先在 Revit 视图里框选（或点选）一批构件，再运行本插件。", title=TITLE)
        return

    # 1) 选中集按族类型分组
    groups = {}   # tid(int) -> {cat, tname, sel, tid(ElementId)}
    for eid in sel_ids:
        el = doc.GetElement(eid)
        if el is None:
            continue
        try:
            tid = el.GetTypeId()
        except Exception:
            continue
        if tid is None:
            continue
        ti = eid_int(tid)
        if ti < 0:
            continue
        g = groups.get(ti)
        if g is None:
            te = doc.GetElement(tid)
            g = {"cat": cat_name(el), "tname": ename(te), "sel": 0, "tid": tid}
            groups[ti] = g
        g["sel"] += 1

    if not groups:
        forms.alert(u"选中的构件里没有可归类的族类型（例如轴网、参照平面等无类型图元会被忽略）。", title=TITLE)
        return

    # 2) 全模型遍历一次：统计每个类型有多少构件
    model_count = dict((k, 0) for k in groups)
    all_elems = DB.FilteredElementCollector(doc).WhereElementIsNotElementType().ToElements()
    for el in all_elems:
        try:
            tid = el.GetTypeId()
        except Exception:
            continue
        if tid is None:
            continue
        ti = eid_int(tid)
        if ti in model_count:
            model_count[ti] += 1

    # 3) 弹过滤器窗口（带搜索框、可多选）
    items = []
    for ti in sorted(groups, key=lambda k: (groups[k]["cat"], groups[k]["tname"])):
        g = groups[ti]
        items.append(TypeItem(ti, g["cat"], g["tname"], g["sel"], model_count.get(ti, 0)))

    chosen = forms.SelectFromList.show(
        items,
        title=u"族类型过滤器 —— 勾选类型后，在模型中选中这些类型的所有构件",
        button_name=u"选中模型对应构件",
        multiselect=True,
        name_attr="name")
    if not chosen:
        return  # 取消或未勾选

    chosen_ids = set(c.tid for c in chosen)

    # 4) 从全模型收集这些类型的所有构件
    target = []
    for el in all_elems:
        try:
            tid = el.GetTypeId()
        except Exception:
            continue
        if tid is None:
            continue
        if eid_int(tid) in chosen_ids:
            target.append(el.Id)

    if not target:
        forms.alert(u"这些族类型在当前模型里没有找到对应构件。", title=TITLE)
        return

    # 5) 设为当前选择集（只读操作，不改模型，无需事务）
    idcoll = List[DB.ElementId]()
    for eid in target:
        idcoll.Add(eid)
    revit.uidoc.Selection.SetElementIds(idcoll)

    forms.alert(
        u"已在模型中选中 {} 个构件，属于 {} 个族类型。\n\n"
        u"提示：若构件不在当前视图可见范围，虽已选中但看不到高亮；"
        u"切换到能同时看到它们的视图（如楼层平面或三维视图）即可查看。".format(
            len(target), len(chosen_ids)),
        title=TITLE)


if __name__ == "__main__":
    main()
