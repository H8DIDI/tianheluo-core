# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "嵌套族参数\n批量关联"
__author__ = "tianheluo"
__doc__ = ("在族编辑器里，把嵌套族的参数一次关联到主族，不用一个个点「关联族参数」的小方块。\n"
           "选嵌套族、勾选参数，主族里没有的自动新建（可加前缀，实例或类型任选），数值先照抄嵌套族现在的值，尺寸不会跳。\n"
           "主族里已有同名同类型的参数直接关联。先预览再执行，一步撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================


def plan_links(items, host, prefix, make_inst):
    """items: [(键, 参数名, 类型标识, 是实例参数)]；host: {主族参数名: (类型标识, 是实例, 能不能用)}。
    返回 [(键, 主族参数名, 动作, 说明)]，动作：new 新建 / use 用已有 / share 和前面某项共用新建的 / skip 跳过。
    Revit 不允许把嵌套族的类型参数关联到主族的实例参数，这种跳过。"""
    out, made = [], {}
    for key, name, typ, is_inst in items:
        n = (prefix or "") + name
        if n in host:
            ht, hi, ok = host[n]
            if ht != typ:
                out.append((key, n, "skip", "主族已有同名参数，但数据类型不同"))
            elif not ok:
                out.append((key, n, "skip", "主族的同名参数是系统参数，不能用"))
            elif hi and not is_inst:
                out.append((key, n, "skip", "嵌套族的类型参数不能关联到主族的实例参数"))
            else:
                out.append((key, n, "use", "关联到主族已有的参数"))
            continue
        if n in made:
            mt, mi = made[n]
            if mt != typ:
                out.append((key, n, "skip", "两个嵌套族有同名参数但类型不同，请加前缀分开做"))
            elif mi and not is_inst:
                out.append((key, n, "skip", "嵌套族的类型参数不能关联到主族的实例参数"))
            else:
                out.append((key, n, "share", "和上面同名的共用一个主族参数"))
            continue
        inst = bool(make_inst) and is_inst
        made[n] = (typ, inst)
        out.append((key, n, "new", "新建%s参数" % ("实例" if inst else "类型")))
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py

TITLE = "嵌套族参数批量关联"


def err_text(ex):
    return ("%s" % ex).split("\n")[0][:160]


def def_type(d):
    return d.GetDataType() if hasattr(d, 'GetDataType') else d.ParameterType


def def_group(d):
    return d.GetGroupTypeId() if hasattr(d, 'GetGroupTypeId') else d.ParameterGroup


def type_key(d):
    t = def_type(d)
    return "%s" % (t.TypeId if hasattr(t, 'TypeId') else t)


def nested(doc, uidoc):
    """选中的嵌套族实例；没选就取族里全部。"""
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if isinstance(e, DB.FamilyInstance)]
    if sel:
        return sel
    return list(DB.FilteredElementCollector(doc).OfClass(DB.FamilyInstance).WhereElementIsNotElementType())


def linkable(fm, owner):
    """owner 上可以关联、还没关联的参数。"""
    out = []
    for p in owner.Parameters:
        try:
            if p.StorageType in (DB.StorageType.ElementId, getattr(DB.StorageType, 'None')):
                continue
            if fm.CanElementParameterBeAssociated(p) and fm.GetAssociatedFamilyParameter(p) is None:
                out.append(p)
        except Exception:
            pass
    return out


def set_all_types(fm, fp, p):
    """把嵌套参数现在的值写进主族参数；类型参数要对主族每个类型都写。"""
    st = p.StorageType
    v = p.AsDouble() if st == DB.StorageType.Double else p.AsInteger() if st == DB.StorageType.Integer else (p.AsString() or "")
    if fp.IsInstance or fm.Types.Size <= 1:
        fm.Set(fp, v)
        return
    cur = fm.CurrentType
    for t in list(fm.Types):
        fm.CurrentType = t
        fm.Set(fp, v)
    fm.CurrentType = cur


def main():
    doc, uidoc = revit.doc, revit.uidoc
    if not doc.IsFamilyDocument:
        forms.alert("请先打开（编辑）主族，在族编辑器里运行。", title=TITLE)
        return
    fm = doc.FamilyManager
    insts = nested(doc, uidoc)
    if not insts:
        forms.alert("这个族里没有嵌套族。", title=TITLE)
        return
    groups = {}
    for e in insts:
        groups.setdefault("%s : %s" % (e.Symbol.FamilyName, DB.Element.Name.GetValue(e.Symbol)), []).append(e)
    labs = dict(("%s（%d 个）" % (k, len(v)), k) for k, v in groups.items())
    pick = list(labs)
    if len(labs) > 1:
        pick = forms.SelectFromList.show(sorted(labs, key=natural_key), title="关联哪些嵌套族", button_name="下一步", multiselect=True)
        if not pick:
            return
    # 同一嵌套类型的多个实例：同名参数作为一项，一起关联到同一个主族参数
    items = {}
    for lab in pick:
        es = groups[labs[lab]]
        for owner, is_inst in [(e, True) for e in es] + [(es[0].Symbol, False)]:
            for p in linkable(fm, owner):
                items.setdefault((labs[lab], p.Definition.Name, is_inst), []).append(p)
    if not items:
        forms.alert("选中的嵌套族没有可以关联的参数（可能都已经关联过了）。", title=TITLE)
        return
    plabs = {}
    for k, ps in items.items():
        val = ps[0].AsValueString() or ps[0].AsString() or ""
        plabs["%s  = %s（%s，%s）" % (k[1], val, "实例" if k[2] else "类型", k[0])] = k
    got = forms.SelectFromList.show(sorted(plabs, key=natural_key), title="勾选要关联到主族的参数", button_name="下一步", multiselect=True)
    if not got:
        return
    keys = [plabs[x] for x in got]
    prefix = forms.ask_for_string(default="", prompt="主族参数名前缀（留空 = 和嵌套族同名）：", title=TITLE)
    if prefix is None:
        return
    kinds = ["类型参数（同一类型共用）", "实例参数（每个构件可以不同）"]
    kind = forms.CommandSwitchWindow.show(kinds, message="主族里新建的参数用哪种？嵌套族的类型参数只能对应主族的类型参数，会自动处理。")
    if not kind:
        return
    host = {}
    for q in fm.Parameters:
        host[q.Definition.Name] = (type_key(q.Definition), q.IsInstance, not q.IsReadOnly and thl_eid(q.Id) > 0)
    plan = plan_links([(k, k[1], type_key(items[k][0].Definition), k[2]) for k in keys], host, prefix.strip(), kind == kinds[1])
    acts = {"new": "新建并关联", "use": "关联", "share": "关联", "skip": "跳过"}
    rows = []
    for k, n, a, why in plan:
        if a != "skip" and len(set("%s" % (p.AsValueString() or p.AsString()) for p in items[k])) > 1:
            why += "；这几个嵌套实例现在的值不同，关联后会变成一样"
        rows.append([k[0], k[1], n, acts[a], why])
    todo = [x for x in plan if x[2] != "skip"]
    if not todo:
        forms.alert("没有能关联的参数：\n" + "\n".join("%s：%s" % (r[1], r[4]) for r in rows[:15]), title=TITLE)
        return
    if not ui_preview(TITLE, "将关联 %d 项参数。新建的参数先取嵌套族现在的值；关联到主族已有参数的，会改用主族参数的值，尺寸可能变化。" % len(todo),
                      [("嵌套族", 220), ("嵌套族参数", 140), ("主族参数", 160), ("动作", 90), ("说明", 220)], rows, ok_text="执行"):
        return
    done, bad = 0, []
    with revit.Transaction(TITLE, doc=doc):
        if fm.CurrentType is None:
            fm.CurrentType = fm.NewType("默认")
        made = {}
        for k, n, a, _ in plan:
            if a == "skip":
                continue
            ps = items[k]
            st = DB.SubTransaction(doc)
            st.Start()
            try:
                fp = made.get(n)
                fresh = False
                if fp is None:
                    if a == "new" or a == "share":
                        d = ps[0].Definition
                        fp = fm.AddParameter(n, def_group(d), def_type(d), bool(k[2] and kind == kinds[1]))
                        fresh = True
                        set_all_types(fm, fp, ps[0])
                    else:
                        fp = [q for q in fm.Parameters if q.Definition.Name == n][0]
                for p in ps:
                    fm.AssociateElementParameterToFamilyParameter(p, fp)
                st.Commit()
                if fresh:
                    made[n] = fp
                done += 1
            except Exception as ex:
                st.RollBack()
                bad.append("%s：%s" % (k[1], err_text(ex)))
    msg = "已关联 %d 项参数。" % done
    if bad:
        msg += "\n没成功 %d 项：\n%s" % (len(bad), "\n".join(bad[:15]))
    forms.alert(msg + "\n\n保存或载入项目前，建议在「族类型」里改一两个数值试试。", title=TITLE)


if __name__ == "__main__":
    main()
