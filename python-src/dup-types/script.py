# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "重复类型\n查找合并"
__author__ = "tianheluo"
__doc__ = ("找出参数完全相同、只是名字不同的重复类型（墙、楼板、族类型等），整理样板和模型用。\n"
           "按类别列出每组重复类型及各自的实例数；可以选一组，把其余类型的实例全部换成保留的那个类型（不删除类型，之后用「清除未使用项」清掉）。\n"
           "比较时忽略名称、注释、说明、型号、制造商、URL、成本等文字信息；换类型前会确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def group_duplicates(types):
    """types: [(id, 分组键, 签名)]。分组键通常是 类别+族名；签名是参数值元组。
    返回 [[id, ...], ...]，每组至少 2 个，组内按 id 排序。"""
    buckets = {}
    for tid, key, sig in types:
        buckets.setdefault((key, sig), []).append(tid)
    return [sorted(v) for v in buckets.values() if len(v) > 1]


def pick_keeper(ids, counts):
    """保留实例最多的；一样多保留 id 最小的。"""
    return sorted(ids, key=lambda i: (-counts.get(i, 0), i))[0]


def norm_value(v):
    if isinstance(v, float):
        return round(v, 6)
    return v


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "重复类型查找合并"
IGNORE_BIP = set()
for _n in ("ALL_MODEL_TYPE_NAME", "SYMBOL_NAME_PARAM", "ALL_MODEL_TYPE_COMMENTS", "ALL_MODEL_DESCRIPTION",
           "ALL_MODEL_MODEL", "ALL_MODEL_MANUFACTURER", "ALL_MODEL_URL", "ALL_MODEL_COST", "ALL_MODEL_TYPE_MARK",
           "ALL_MODEL_TYPE_IMAGE", "KEYNOTE_PARAM", "UNIFORMAT_CODE", "UNIFORMAT_DESCRIPTION", "ELEM_TYPE_PARAM",
           "ELEM_FAMILY_PARAM", "ELEM_FAMILY_AND_TYPE_PARAM", "SYMBOL_FAMILY_NAME_PARAM", "SYMBOL_FAMILY_AND_TYPE_NAMES_PARAM",
           "OMNICLASS_CODE", "OMNICLASS_DESCRIPTION", "ALL_MODEL_IMAGE"):
    _b = getattr(DB.BuiltInParameter, _n, None)
    if _b is not None:
        IGNORE_BIP.add(int(_b))


def signature(t):
    vals = []
    for p in t.Parameters:
        d = p.Definition
        try:
            if isinstance(d, DB.InternalDefinition) and int(d.BuiltInParameter) in IGNORE_BIP:
                continue
        except Exception:
            pass
        st = p.StorageType
        if st == DB.StorageType.Double:
            v = p.AsDouble()
        elif st == DB.StorageType.Integer:
            v = p.AsInteger()
        elif st == DB.StorageType.ElementId:
            v = thl_eid(p.AsElementId())
        elif st == DB.StorageType.String:
            v = p.AsString() or ""
        else:
            continue
        vals.append((d.Name, norm_value(v)))
    if isinstance(t, DB.HostObjAttributes):     # 墙/楼板/屋顶：比较构造层
        try:
            cs = t.GetCompoundStructure()
            if cs is not None:
                for L in cs.GetLayers():
                    vals.append(("层", int(L.Function), round(L.Width, 6), thl_eid(L.MaterialId)))
        except Exception:
            pass
    vals.sort(key=lambda x: str(x))
    return tuple(vals)


def main():
    doc, uidoc = revit.doc, revit.uidoc
    types, info = [], {}
    for t in DB.FilteredElementCollector(doc).WhereElementIsElementType():
        if t.Category is None or t.Category.CategoryType != DB.CategoryType.Model:
            continue
        fam = getattr(t, "FamilyName", "") or ""
        key = (t.Category.Name, fam, t.GetType().Name)
        tid = thl_eid(t.Id)
        try:
            types.append((tid, key, signature(t)))
        except Exception:
            continue
        info[tid] = (t.Category.Name, fam, revit.query.get_name(t))
    groups = group_duplicates(types)
    if not groups:
        forms.alert("没有发现参数完全相同的重复类型。", title=TITLE)
        return
    counts = {}
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        try:
            k = thl_eid(e.GetTypeId())
        except Exception:
            continue
        if k in info:
            counts[k] = counts.get(k, 0) + 1
    groups.sort(key=lambda g: (info[g[0]][0], info[g[0]][1]))
    labels = []
    for g in groups:
        c, fam, _ = info[g[0]]
        names = "、".join("{}({})".format(info[i][2], counts.get(i, 0)) for i in g)
        labels.append("{} / {}：{}".format(c, fam or "系统族", names))
    pick = forms.SelectFromList.show(labels, title="{} 组重复类型（括号里是实例数）— 选一组合并实例".format(len(groups)),
                                     button_name="合并这一组")
    if not pick:
        return
    g = groups[labels.index(pick)]
    keep = pick_keeper(g, counts)
    others = [i for i in g if i != keep]
    insts = []
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        try:
            if thl_eid(e.GetTypeId()) in others:
                insts.append(e)
        except Exception:
            pass
    if not forms.alert("保留「{}」，把另外 {} 个类型的 {} 个实例换成它。继续吗？".format(info[keep][2], len(others), len(insts)),
                       title=TITLE, yes=True, no=True):
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE):
        for e in insts:
            try:
                e.ChangeTypeId(thl_make_eid(keep))
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(thl_eid(e.Id), ex))
    msg = "已把 {} 个实例换成「{}」。多余的类型没有删除，可用「管理 → 清除未使用项」清掉。".format(ok, info[keep][2])
    if bad:
        msg += "\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
